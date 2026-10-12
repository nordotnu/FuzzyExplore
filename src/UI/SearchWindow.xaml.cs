using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FuzzyExplore.Indexing;
using FuzzyExplore.Interop;
using FuzzyExplore.Search;
using FuzzyExplore.Shell;

namespace FuzzyExplore.UI;

internal partial class SearchWindow : Window
{
    private static readonly TimeSpan KeepQueryFor = TimeSpan.FromMinutes(10);

    private Settings _settings;
    private Theme _theme;
    private readonly SearchEngine _engine = new();
    private readonly DispatcherTimer _poll;
    private readonly DispatcherTimer _statusTimer;
    private readonly Stopwatch _rootClock = new();
    private readonly Stack<string> _childRoots = new();
    private readonly Border[] _chips;

    private IntPtr _hwnd;
    private IntPtr _explorerHwnd;
    private ExplorerTab? _tab;
    private IndexSlot? _slot;
    private string _root = "";
    private Filter _filter = Filter.All;
    private bool _isOpen, _acting, _allowClose, _progressVisible, _statusPinned;
    private DateTime _closedAt;
    private string? _reselectPath;

    // what the engine was last asked for (to detect index growth)
    private FileIndex? _submittedIndex;
    private int _submittedCount = -1;
    private bool _submittedComplete;

    public SearchWindow(Settings settings)
    {
        InitializeComponent();
        _settings = settings;
        _chips = [ChipAll, ChipFiles, ChipFolders];
        _theme = Theme.Create(settings.Theme, settings.Acrylic);
        ApplyTheme(_theme);

        _engine.Completed += snap => Dispatcher.BeginInvoke(() => OnSnapshot(snap));

        _poll = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) };
        _poll.Tick += (_, _) => Poll();
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.8) };
        _statusTimer.Tick += (_, _) => { _statusTimer.Stop(); _statusPinned = false; UpdateStatus(); };

        SearchBox.TextChanged += (_, _) =>
        {
            Placeholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Submit();
        };
        PreviewKeyDown += OnPreviewKeyDown;
        Deactivated += (_, _) => { if (_isOpen && !_acting) HideSearch(restoreFocus: false); };
        Closing += (_, e) =>
        {
            if (_allowClose) return;
            e.Cancel = true;
            HideSearch(restoreFocus: true);
        };
        SourceInitialized += (_, _) => OnSourceInitialized();

        Results.ItemActivated += OpenSelected;
        Results.SelectionChanged += UpdateFooter;
        foreach (var chip in _chips)
            chip.MouseLeftButtonUp += (s, _) => SetFilter(Enum.Parse<Filter>((string)((Border)s).Tag));
    }

    // ---- window plumbing -------------------------------------------------------------------------

    private void OnSourceInitialized()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        long style = Native.GetWindowLongPtr(_hwnd, Native.GWL_STYLE).ToInt64();
        style &= ~(Native.WS_SYSMENU | Native.WS_MINIMIZEBOX | Native.WS_MAXIMIZEBOX);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_STYLE, new IntPtr(style));
        long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64() | Native.WS_EX_TOOLWINDOW;
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
        ApplyBackdrop();
    }

    private void ApplyBackdrop()
    {
        if (_hwnd == IntPtr.Zero) return;
        int v = _theme.IsDark ? 1 : 0;
        Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref v, 4);
        v = 2; // round corners
        Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref v, 4);
        v = 1; // appear instantly: no open/close animation
        Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_TRANSITIONS_FORCEDISABLED, ref v, 4);
        v = _theme.Acrylic ? 3 : 1; // 3 = transient (acrylic), 1 = none
        Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref v, 4);
    }

    /// <summary>Creates the window and renders it once off-screen so the first real open is instant.</summary>
    public void Prewarm()
    {
        ShowActivated = false;
        Left = -30000;
        Top = -30000;
        Show();
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (!_isOpen) Hide();
            ShowActivated = true;
        });
    }

    public void ApplySettings(Settings settings)
    {
        _settings = settings;
        RefreshTheme();
    }

    public void Shutdown()
    {
        _engine.Dispose();
        _allowClose = true;
        Close();
    }

    private void RefreshTheme()
    {
        var theme = Theme.Create(_settings.Theme, _settings.Acrylic);
        if (theme.Signature != _theme.Signature) ApplyTheme(theme);
    }

    private void ApplyTheme(Theme theme)
    {
        _theme = theme;
        theme.ApplyTo(Resources);
        Results.SetTheme(theme);
        UpdateChips();
        ApplyBackdrop();
    }

    // ---- open / close ----------------------------------------------------------------------------

    /// <param name="anchor">Explorer window to search from (and to navigate), or zero.</param>
    /// <param name="tab">The Explorer tab, if it could be resolved.</param>
    /// <param name="rootOverride">Folder to search when there is no tab (default: the last searched folder).</param>
    public void Open(IntPtr anchor, ExplorerTab? tab, string? rootOverride = null)
    {
        _explorerHwnd = anchor;
        _tab = tab;
        RefreshTheme();

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string root = tab != null
            ? tab.FolderPath ?? home // virtual folder (Home, This PC, ...): search the user folder
            : rootOverride ?? (_root.Length > 0 ? _root : home);
        string? virtualName = tab is { FolderPath: null } ? tab.FolderName : null;
        bool sameRoot = string.Equals(FileIndex.NormalizeRoot(root), _root, StringComparison.OrdinalIgnoreCase);
        bool keepQuery = sameRoot && DateTime.UtcNow - _closedAt < KeepQueryFor && SearchBox.Text.Length > 0;

        _childRoots.Clear();
        _isOpen = true;
        SetRoot(root, keepQuery, virtualName);
        PositionNear(anchor);

        Show();
        Activate();
        Native.ForceForeground(_hwnd);
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
        if (keepQuery) SearchBox.SelectAll();
        _poll.Start();
    }

    public void SetQuery(string query)
    {
        SearchBox.Text = query;
        SearchBox.CaretIndex = query.Length;
    }

    /// <summary>Dev/screenshot mode: text shown instead of the real folder path.</summary>
    public string? RootDisplayOverride { get; set; }

    /// <summary>Dev/screenshot mode: show without taking focus and stay visible.</summary>
    public void ShowPreview(string root, string? query, Filter filter, bool offscreen = false)
    {
        _explorerHwnd = IntPtr.Zero;
        _tab = null;
        _isOpen = true;
        _acting = true; // never hide on deactivate
        _filter = filter;
        UpdateChips();
        SetRoot(root, keepQuery: false, null);
        if (offscreen) { Left = -30000; Top = -30000; }
        else PositionNear(IntPtr.Zero);
        ShowActivated = false;
        Show();
        if (query != null) SetQuery(query);
        _poll.Start();
    }

    /// <summary>Dev/screenshot mode: move the selection like the arrow keys would.</summary>
    public void PreviewMove(int delta) => Results.Move(delta);

    private void HideSearch(bool restoreFocus)
    {
        if (!_isOpen) return;
        _isOpen = false;
        _poll.Stop();
        _closedAt = DateTime.UtcNow;
        if (restoreFocus && _explorerHwnd != IntPtr.Zero && Native.IsWindow(_explorerHwnd))
            Native.SetForegroundWindow(_explorerHwnd); // hand focus back while we still own the foreground
        Hide();
        SetProgress(false);
    }

    private void PositionNear(IntPtr anchor)
    {
        IntPtr basis = anchor != IntPtr.Zero ? anchor : Native.GetForegroundWindow();
        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfoW(Native.MonitorFromWindow(basis, Native.MONITOR_DEFAULTTONEAREST), ref mi);
        var work = mi.rcWork;

        uint dpi = anchor != IntPtr.Zero ? Native.GetDpiForWindow(anchor) : 0;
        if (dpi == 0) dpi = (uint)Math.Round(96 * System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX);
        double scale = dpi / 96.0;
        int w = (int)Math.Round(Width * scale), h = (int)Math.Round(Height * scale);

        var r = work;
        if (anchor != IntPtr.Zero && Native.GetWindowRect(anchor, out var wr) && wr.Width > 200 && wr.Height > 200)
            r = wr;

        int x = r.Left + (r.Width - w) / 2;
        int y = r.Top + Math.Max((int)(64 * scale), (r.Height - h) / 4);
        int pad = (int)(8 * scale);
        x = Math.Clamp(x, work.Left + pad, Math.Max(work.Left + pad, work.Right - w - pad));
        y = Math.Clamp(y, work.Top + pad, Math.Max(work.Top + pad, work.Bottom - h - pad));
        Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    // ---- root & searching ------------------------------------------------------------------------

    private void SetRoot(string root, bool keepQuery, string? virtualName)
    {
        _root = FileIndex.NormalizeRoot(root);
        _slot = IndexCache.Acquire(_root, _settings);
        _rootClock.Restart();
        _submittedIndex = null;

        string shown = RootDisplayOverride ?? (_root.Length > 3 ? _root.TrimEnd('\\') : _root);
        RootText.Text = virtualName != null ? $"{virtualName}  ·  searching {shown}" : shown;
        RootText.ToolTip = _root;

        Results.Clear();
        CountText.Text = "";
        if (!keepQuery && SearchBox.Text.Length > 0) SearchBox.Text = ""; // submits via TextChanged
        Submit();
        UpdateEmptyState();
        UpdateStatus();
        UpdateProgress();
    }

    private void Submit()
    {
        if (_slot == null || !_isOpen) return;
        var index = _slot.Current;
        _submittedComplete = index.IsComplete;
        _submittedCount = index.Count;
        _submittedIndex = index;
        _engine.Submit(new SearchRequest(index, SearchBox.Text, _filter, _settings.MaxResults));
    }

    private void Poll()
    {
        if (!_isOpen || _slot == null) return;
        if (_slot.TryPromote())
        {
            _reselectPath = SelectedPath();
            Submit();
        }
        else
        {
            var index = _slot.Current;
            bool complete = index.IsComplete;
            if (index != _submittedIndex || index.Count != _submittedCount || complete != _submittedComplete) Submit();
        }
        UpdateProgress();
        UpdateStatus();
        UpdateEmptyState();
    }

    private void OnSnapshot(SearchSnapshot snap)
    {
        if (_slot == null || snap.Index != _slot.Current) return;
        if (snap.Query != SearchBox.Text || snap.Filter != _filter) return; // a newer request is on its way

        var prev = Results.Snapshot;
        bool sameList = prev != null && prev.Index == snap.Index && prev.Query == snap.Query && prev.Filter == snap.Filter;
        Results.SetSnapshot(snap, sameList, _reselectPath);
        _reselectPath = null;

        CountText.Text = snap.MatchCount == snap.Total ? $"{snap.Total:N0}" : $"{snap.MatchCount:N0} / {snap.Total:N0}";
        CountText.ToolTip = $"Search took {snap.ElapsedMs:0.0} ms";
        UpdateEmptyState();
    }

    private void UpdateEmptyState()
    {
        var index = _slot?.Current;
        bool hasQuery = SearchBox.Text.Trim().Length > 0;
        if (index?.Error != null) Results.SetEmptyState("Can't search this folder", index.Error);
        else if (index is { IsComplete: false }) Results.SetEmptyState(hasQuery ? "Searching…" : "Indexing…", null);
        else if (hasQuery) Results.SetEmptyState("No matches", "Alt+↑ searches the parent folder  ·  Tab switches between files and folders");
        else if (_filter != Filter.All) Results.SetEmptyState(_filter == Filter.Files ? "No files here" : "No folders here", null);
        else Results.SetEmptyState(index?.Count == 0 ? "This folder is empty" : null, null);
    }

    private void UpdateFooter()
    {
        int id = Results.SelectedEntry;
        bool isDir = id >= 0 && Results.Snapshot!.Index[id].IsDirectory;
        EnterLabel.Text = isDir ? (_tab != null ? "Go to folder" : "Open folder") : "Open";
    }

    private void UpdateStatus()
    {
        if (_statusPinned) return;
        var index = _slot?.Current;
        if (index == null) StatusText.Text = "";
        else if (!index.IsComplete) StatusText.Text = $"Indexing… {index.Count:N0}";
        else if (index.Truncated) StatusText.Text = "Index limit reached";
        else if (index.Error == null) StatusText.Text = $"Indexed in {FormatDuration(index.ElapsedMs)}";
        else StatusText.Text = "";
    }

    private static string FormatDuration(double ms) => ms < 1000 ? $"{ms:0} ms" : $"{ms / 1000:0.0#} s";

    private void ShowStatus(string message)
    {
        _statusPinned = true;
        StatusText.Text = message;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    private void UpdateProgress()
    {
        // Only for the initial walk, and only once it's slow enough to notice (avoids a flash).
        bool show = _isOpen && _slot is { Current.IsComplete: false } && _rootClock.ElapsedMilliseconds > 120;
        SetProgress(show);
    }

    private void SetProgress(bool show)
    {
        if (show == _progressVisible) return;
        _progressVisible = show;
        if (show)
        {
            ProgressTrack.Visibility = Visibility.Visible;
            double width = Math.Max(ActualWidth, 400);
            var anim = new DoubleAnimation(-ProgressBar.Width, width, TimeSpan.FromMilliseconds(1100))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            ProgressShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, anim);
        }
        else
        {
            ProgressShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
            ProgressTrack.Visibility = Visibility.Collapsed;
        }
    }

    // ---- filter ----------------------------------------------------------------------------------

    private void SetFilter(Filter filter)
    {
        if (_filter == filter) return;
        _filter = filter;
        UpdateChips();
        Submit();
        UpdateEmptyState();
    }

    private void CycleFilter(int direction) => SetFilter((Filter)(((int)_filter + direction + 3) % 3));

    private void UpdateChips()
    {
        if (_chips == null) return;
        for (int i = 0; i < _chips.Length; i++)
        {
            bool on = i == (int)_filter;
            _chips[i].Background = on ? _theme.ChipSelected : System.Windows.Media.Brushes.Transparent;
            ((TextBlock)_chips[i].Child).Foreground = on ? _theme.TextPrimary : _theme.TextTertiary;
        }
    }

    // ---- keyboard --------------------------------------------------------------------------------

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = (mods & ModifierKeys.Control) != 0;
        bool alt = (mods & ModifierKeys.Alt) != 0;
        bool shift = (mods & ModifierKeys.Shift) != 0;

        bool handled = true;
        switch (key)
        {
            case Key.Escape: HideSearch(restoreFocus: true); break;
            case Key.Enter when ctrl: RevealSelected(); break;
            case Key.Enter: OpenSelected(); break;
            case Key.Up when alt: GoToParent(); break;
            case Key.Down when alt: GoBackDown(); break;
            case Key.Up: Results.Move(-1); break;
            case Key.Down: Results.Move(1); break;
            case Key.PageUp: Results.Page(-1); break;
            case Key.PageDown: Results.Page(1); break;
            case Key.Home when ctrl: Results.MoveToEdge(end: false); break;
            case Key.End when ctrl: Results.MoveToEdge(end: true); break;
            case Key.Tab: CycleFilter(shift ? -1 : 1); break;
            case Key.K or Key.P when ctrl: Results.Move(-1); break;   // fzf / readline style
            case Key.J or Key.N when ctrl: Results.Move(1); break;
            case Key.U when ctrl: SearchBox.Clear(); break;
            case Key.C when ctrl && SearchBox.SelectionLength == 0: CopySelectedPath(); break;
            default: handled = false; break;
        }
        e.Handled = handled;
    }

    // ---- actions ---------------------------------------------------------------------------------

    private string? SelectedPath()
    {
        int id = Results.SelectedEntry;
        return id >= 0 ? Results.Snapshot!.Index.FullPath(id) : null;
    }

    private void OpenSelected()
    {
        int id = Results.SelectedEntry;
        if (id < 0) return;
        var index = Results.Snapshot!.Index;
        string path = index.FullPath(id);

        if (index[id].IsDirectory)
        {
            NavigateTo(path);
            return;
        }

        _acting = true;
        try
        {
            ExplorerShell.OpenWithDefaultApp(path); // launch while we're foreground so the app can take focus
            HideSearch(restoreFocus: false);
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message);
        }
        finally
        {
            _acting = false;
        }
    }

    private void NavigateTo(string folder)
    {
        _acting = true;
        try
        {
            HideSearch(restoreFocus: true);
            bool ok = false;
            try { ok = _tab != null && Native.IsWindow(_tab.TopWindow) && _tab.Navigate(folder); }
            catch { /* tab went away */ }
            if (!ok) ExplorerShell.OpenNewWindow(folder);
        }
        catch { /* nothing sensible left to do */ }
        finally { _acting = false; }
    }

    private async void RevealSelected()
    {
        string? path = SelectedPath();
        if (path == null) return;
        string parent = Path.GetDirectoryName(path.TrimEnd('\\')) ?? path;

        _acting = true;
        HideSearch(restoreFocus: true);
        _acting = false;

        bool navigated = false;
        if (_tab != null && Native.IsWindow(_tab.TopWindow))
        {
            try { navigated = await _tab.NavigateAndSelectAsync(parent, path); }
            catch { /* fall back below */ }
        }
        if (!navigated)
        {
            try { ExplorerShell.OpenNewWindow(parent, select: path); }
            catch { /* ignore */ }
        }
    }

    private void CopySelectedPath()
    {
        string? path = SelectedPath();
        if (path == null) return;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetText(path);
                ShowStatus("Copied path to clipboard");
                return;
            }
            catch (COMException)
            {
                Thread.Sleep(25); // clipboard is briefly locked by another app
            }
        }
        ShowStatus("Couldn't access the clipboard");
    }

    private void GoToParent()
    {
        string? parent = Path.GetDirectoryName(_root.TrimEnd('\\'));
        if (string.IsNullOrEmpty(parent))
        {
            ShowStatus("Already at the top");
            return;
        }
        _childRoots.Push(_root);
        SetRoot(parent, keepQuery: true, null);
    }

    private void GoBackDown()
    {
        if (_childRoots.Count == 0) return;
        SetRoot(_childRoots.Pop(), keepQuery: true, null);
    }
}
