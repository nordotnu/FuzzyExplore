using System.Diagnostics;
using System.Runtime;
using System.Windows;
using System.Windows.Threading;
using FuzzyExplore.Fzf;
using FuzzyExplore.Indexing;
using FuzzyExplore.Shell;
using FuzzyExplore.UI;

namespace FuzzyExplore;

/// <summary>Owns the long-lived pieces: tray icon, Explorer hotkey, search window, settings watcher.</summary>
internal sealed class AppHost : IDisposable
{
    private Settings _settings;
    private readonly SearchWindow _window;
    private readonly MessageWindow _messages;
    private readonly ExplorerHotkey _hotkey;
    private readonly TrayIcon _tray;
    private readonly DispatcherTimer _trimTimer;
    private readonly DispatcherTimer _reloadTimer;
    private FileSystemWatcher? _watcher;
    private WelcomeWindow? _welcome;
    private bool _warnedHotkey;

    public AppHost(string[] args)
    {
        _settings = Settings.Load(out bool firstRun, out string? loadError);

        // WPF's GPU path makes the graphics driver reserve ~150 MB; this small window renders just as fast in software.
        if (!_settings.GpuRendering)
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        _window = new SearchWindow(_settings);
        _window.Prewarm();

        _messages = new MessageWindow();
        _tray = new TrayIcon(_messages, "FuzzyExplore") { MenuProvider = BuildMenu };
        _tray.Clicked += () => _window.Open(IntPtr.Zero, null);

        _hotkey = new ExplorerHotkey(_messages);
        _hotkey.Pressed += OnHotkey;
        _hotkey.RegistrationFailed += message =>
        {
            if (_warnedHotkey) return;
            _warnedHotkey = true;
            _tray.ShowBalloon("Hotkey unavailable", message, warning: true);
        };
        ApplyHotkey();

        bool devLaunch = args.Contains("--show") || args.Contains("--preview") || args.Contains("--welcome");
        if (loadError != null)
            _tray.ShowBalloon("Settings file has an error", $"Using defaults. {loadError}", warning: true);
        else if (firstRun && !devLaunch)
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, ShowWelcome);
        else if (!devLaunch && !Autostart.LaunchedAtSignIn(args))
            _tray.ShowBalloon("FuzzyExplore is running", $"Press {_hotkey.DisplayText} in any File Explorer window. Right-click the tray icon for options.");

        _reloadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _reloadTimer.Tick += (_, _) => { _reloadTimer.Stop(); ReloadSettings(); };
        WatchSettings();

        // Release memory of folders not searched for a while.
        _trimTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _trimTimer.Tick += (_, _) =>
        {
            if (_window.IsVisible) return;
            if (IndexCache.Trim(TimeSpan.FromMinutes(20), keep: null))
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect();
            }
        };
        _trimTimer.Start();

        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, Warmup);
        HandleDevArgs(args);
    }

    private void OnHotkey(IntPtr explorer)
    {
        ExplorerTab? tab = null;
        try { tab = ExplorerShell.FromWindow(explorer); }
        catch { /* fall back to the user folder */ }
        _window.Open(explorer, tab);
    }

    private void ApplyHotkey()
    {
        if (_hotkey.TrySet(_settings.Hotkey, out var error)) return;
        _tray.ShowBalloon("Invalid hotkey", error!, warning: true);
        _hotkey.TrySet("Ctrl+P", out _);
    }

    /// <summary>The first-run / "How to use" window. Also shown when the app is launched while already running.</summary>
    public void ShowWelcome()
    {
        if (_welcome == null)
        {
            _welcome = new WelcomeWindow(Theme.Create(_settings.Theme, acrylic: false), _hotkey.DisplayText);
            _welcome.Closed += (_, _) => _welcome = null;
        }
        _welcome.ShowInFront();
    }

    private IReadOnlyList<TrayMenuItem> BuildMenu() =>
    [
        new TrayMenuItem($"Press {_hotkey.DisplayText} in File Explorer", Enabled: false),
        new TrayMenuItem("Open search", () => _window.Open(IntPtr.Zero, null)),
        new TrayMenuItem("How to use…", ShowWelcome),
        TrayMenuItem.Separator,
        new TrayMenuItem("Start with Windows", ToggleAutostart, Checked: Autostart.IsEnabled),
        new TrayMenuItem("Edit settings…", AppInfo.OpenSettingsFile),
        TrayMenuItem.Separator,
        new TrayMenuItem("Exit", () => Application.Current.Shutdown()),
    ];

    private void ToggleAutostart()
    {
        try
        {
            if (Autostart.Set(!Autostart.IsEnabled) is { } message)
                _tray.ShowBalloon("Start with Windows", message);
        }
        catch (Exception ex) { _tray.ShowBalloon("Couldn't change startup setting", ex.Message, warning: true); }
    }

    private void WatchSettings()
    {
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            _watcher = new FileSystemWatcher(Settings.Folder, "settings.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            FileSystemEventHandler changed = (_, _) => _window.Dispatcher.BeginInvoke(() => { _reloadTimer.Stop(); _reloadTimer.Start(); });
            _watcher.Changed += changed;
            _watcher.Created += changed;
            _watcher.Renamed += (s, e) => changed(s, e);
        }
        catch { /* live reload is a convenience */ }
    }

    private void ReloadSettings()
    {
        var settings = Settings.Load(out _, out var error);
        if (error != null)
        {
            _tray.ShowBalloon("Settings not applied", error, warning: true);
            return;
        }
        _settings = settings;
        _warnedHotkey = false;
        ApplyHotkey();
        _window.ApplySettings(settings); // index settings take effect on the next search (cache is keyed by them)
    }

    private static void Warmup()
    {
        try
        {
            // Load the shell COM servers, the matcher and the icon cache before the first real use.
            ExplorerShell.Warmup();
            var p = Pattern.Parse("ab c");
            p.Match(@"src\abc.cs", new MatchScratch(), out _, out _);
            IconCache.Get("x.txt", false);
            IconCache.Get("x", true);
        }
        catch { /* best effort */ }
    }

    private void HandleDevArgs(string[] args)
    {
        string? Arg(string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        // --show <folder> [--query q]           open the finder on a folder (takes focus, like the hotkey)
        // --preview <folder> [--query q] [--filter Files|Folders] [--down n] [--display-root text]
        //                                       same, but never takes focus (screenshots)
        // --welcome                             show the welcome window without taking focus (screenshots)
        // --theme dark|light, --no-acrylic      override the look for screenshots (not saved)
        string? show = Arg("--show"), preview = Arg("--preview");
        bool welcome = args.Contains("--welcome");
        if (show == null && preview == null && !welcome) return;
        if (Arg("--theme") is { } theme) _settings.Theme = theme;
        if (args.Contains("--no-acrylic")) _settings.Acrylic = false;
        if (Arg("--accent") == "default") Theme.UseDefaultAccent = true;
        _window.ApplySettings(_settings);
        string? query = Arg("--query");
        // --render <png> [--scale n]            with --preview/--welcome: draw that window off-screen to a PNG, then exit
        string? render = Arg("--render");
        double scale = double.TryParse(Arg("--scale"), System.Globalization.CultureInfo.InvariantCulture, out var sc) ? sc : 2;
        _window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (welcome)
            {
                _welcome = new WelcomeWindow(Theme.Create(_settings.Theme, acrylic: false), _hotkey.DisplayText) { ShowActivated = false };
                if (render != null)
                {
                    _welcome.WindowStartupLocation = WindowStartupLocation.Manual;
                    _welcome.Left = _welcome.Top = -30000;
                    _welcome.StartupBox.IsChecked = true; // the Store build starts with Windows by default
                }
                _welcome.Show();
                if (render != null) RenderAndExit(_welcome, render, scale);
                return;
            }
            if (preview != null)
            {
                if (Arg("--display-root") is { } shownRoot) _window.RootDisplayOverride = shownRoot;
                var filter = Enum.TryParse<Search.Filter>(Arg("--filter"), true, out var f) ? f : Search.Filter.All;
                _window.ShowPreview(preview, query, filter, offscreen: render != null);
                if (render != null)
                {
                    RenderAndExit(_window, render, scale);
                    return;
                }
                if (int.TryParse(Arg("--down"), out int down))
                    _window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                        () => _window.Dispatcher.InvokeAsync(async () => { await Task.Delay(800); _window.PreviewMove(down); }));
                return;
            }
            _window.Open(IntPtr.Zero, null, show);
            if (query != null) _window.SetQuery(query);
        });
    }

    /// <summary>Screenshot helper: waits for the window to settle, renders its content at <paramref name="scale"/>x, exits.</summary>
    private static async void RenderAndExit(Window window, string path, double scale)
    {
        await Task.Delay(1500); // index + search + layout
        try
        {
            var root = (FrameworkElement)window.Content;
            var m = root.Margin; // the content's own padding is part of the window
            double w = root.ActualWidth + m.Left + m.Right, h = root.ActualHeight + m.Top + m.Bottom;
            var visual = new System.Windows.Media.DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(window.Background, null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new System.Windows.Media.VisualBrush(root), null,
                    new Rect(m.Left, m.Top, root.ActualWidth, root.ActualHeight));
            }
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), 96 * scale, 96 * scale,
                System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var file = File.Create(path);
            png.Save(file);
        }
        finally
        {
            Application.Current.Shutdown();
        }
    }

    public void Dispose()
    {
        _trimTimer.Stop();
        _watcher?.Dispose();
        _hotkey.Dispose();
        _tray.Dispose();
        _messages.Dispose();
        _window.Shutdown();
        IndexCache.Clear();
    }
}
