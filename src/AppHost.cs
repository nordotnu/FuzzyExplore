using System.Diagnostics;
using System.Runtime;
using System.Windows;
using System.Windows.Threading;
using ExplorerFzf.Fzf;
using ExplorerFzf.Indexing;
using ExplorerFzf.Shell;
using ExplorerFzf.UI;

namespace ExplorerFzf;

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
        _tray = new TrayIcon(_messages, "ExplorerFzf") { MenuProvider = BuildMenu };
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

        if (loadError != null)
            _tray.ShowBalloon("Settings file has an error", $"Using defaults. {loadError}", warning: true);
        else if (firstRun)
            _tray.ShowBalloon("ExplorerFzf is running", $"Press {_hotkey.DisplayText} in any File Explorer window to search it.");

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

    private IReadOnlyList<TrayMenuItem> BuildMenu() =>
    [
        new TrayMenuItem($"Press {_hotkey.DisplayText} in File Explorer", Enabled: false),
        new TrayMenuItem("Open search", () => _window.Open(IntPtr.Zero, null)),
        TrayMenuItem.Separator,
        new TrayMenuItem("Start with Windows", ToggleAutostart, Checked: Autostart.IsEnabled),
        new TrayMenuItem("Edit settings…", OpenSettingsFile),
        TrayMenuItem.Separator,
        new TrayMenuItem("Exit", () => Application.Current.Shutdown()),
    ];

    private void ToggleAutostart()
    {
        try { Autostart.Set(!Autostart.IsEnabled); }
        catch (Exception ex) { _tray.ShowBalloon("Couldn't change startup setting", ex.Message, warning: true); }
    }

    private static void OpenSettingsFile()
    {
        if (!File.Exists(Settings.FilePath)) new Settings().Save();
        try { Process.Start(new ProcessStartInfo(Settings.FilePath) { UseShellExecute = true }); }
        catch { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Settings.FilePath}\"") { UseShellExecute = true }); }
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
        // --preview <folder> [--query q] [--filter Files|Folders] [--down n]   same, but never takes focus
        string? show = Arg("--show"), preview = Arg("--preview");
        if (show == null && preview == null) return;
        string? query = Arg("--query");
        _window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (preview != null)
            {
                var filter = Enum.TryParse<Search.Filter>(Arg("--filter"), true, out var f) ? f : Search.Filter.All;
                _window.ShowPreview(preview, query, filter);
                if (int.TryParse(Arg("--down"), out int down))
                    _window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                        () => _window.Dispatcher.InvokeAsync(async () => { await Task.Delay(800); _window.PreviewMove(down); }));
                return;
            }
            _window.Open(IntPtr.Zero, null, show);
            if (query != null) _window.SetQuery(query);
        });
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
