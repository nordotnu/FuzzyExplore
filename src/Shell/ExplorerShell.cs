using System.Diagnostics;
using System.Runtime.InteropServices;
using FuzzyExplore.Interop;

namespace FuzzyExplore.Shell;

#region COM interfaces

[ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IShellWindows
{
    int Count { get; }
    [return: MarshalAs(UnmanagedType.IDispatch)]
    object? Item([In, MarshalAs(UnmanagedType.Struct)] object index);
}

[ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IComServiceProvider
{
    [PreserveSig] int QueryService(ref Guid service, ref Guid riid, out IntPtr ppv);
}

[ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellBrowser
{
    [PreserveSig] int GetWindow(out IntPtr hwnd);
    [PreserveSig] int ContextSensitiveHelp(int enterMode);
    [PreserveSig] int InsertMenusSB(IntPtr hmenuShared, IntPtr menuWidths);
    [PreserveSig] int SetMenuSB(IntPtr hmenuShared, IntPtr holemenuRes, IntPtr hwndActiveObject);
    [PreserveSig] int RemoveMenusSB(IntPtr hmenuShared);
    [PreserveSig] int SetStatusTextSB(IntPtr statusText);
    [PreserveSig] int EnableModelessSB(int enable);
    [PreserveSig] int TranslateAcceleratorSB(IntPtr msg, ushort id);
    [PreserveSig] int BrowseObject(IntPtr pidl, uint flags);
    [PreserveSig] int GetViewStateStream(uint mode, out IntPtr stream);
    [PreserveSig] int GetControlWindow(uint id, out IntPtr hwnd);
    [PreserveSig] int SendControlMsg(uint id, uint msg, IntPtr wParam, IntPtr lParam, out IntPtr ret);
    [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.Interface)] out IShellView view);
    [PreserveSig] int OnViewWindowActive(IntPtr view);
    [PreserveSig] int SetToolbarItems(IntPtr buttons, uint count, uint flags);
}

[ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellView
{
    [PreserveSig] int GetWindow(out IntPtr hwnd);
    [PreserveSig] int ContextSensitiveHelp(int enterMode);
    [PreserveSig] int TranslateAccelerator(IntPtr msg);
    [PreserveSig] int EnableModeless(int enable);
    [PreserveSig] int UIActivate(uint state);
    [PreserveSig] int Refresh();
    [PreserveSig] int CreateViewWindow(IntPtr previous, IntPtr folderSettings, IntPtr browser, IntPtr rect, out IntPtr hwnd);
    [PreserveSig] int DestroyViewWindow();
    [PreserveSig] int GetCurrentInfo(IntPtr folderSettings);
    [PreserveSig] int AddPropertySheetPages(uint reserved, IntPtr fn, IntPtr lparam);
    [PreserveSig] int SaveViewState();
    [PreserveSig] int SelectItem(IntPtr pidlItem, uint flags);
    [PreserveSig] int GetItemObject(uint item, ref Guid riid, out IntPtr ppv);
}

[ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFolderView
{
    [PreserveSig] int GetCurrentViewMode(out uint mode);
    [PreserveSig] int SetCurrentViewMode(uint mode);
    [PreserveSig] int GetFolder(ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object folder);
}

[ComImport, Guid("1AC3D9F0-175C-11D1-95BE-00609797EA4F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPersistFolder2
{
    [PreserveSig] int GetClassID(out Guid clsid);
    [PreserveSig] int Initialize(IntPtr pidl);
    [PreserveSig] int GetCurFolder(out IntPtr pidl);
}

#endregion

/// <summary>A specific File Explorer tab that can be queried and navigated in place.</summary>
internal sealed class ExplorerTab
{
    private const uint SBSP_SAMEBROWSER = 0x0001, SBSP_ABSOLUTE = 0x0000;
    private const uint SVSI_SELECT = 0x1, SVSI_DESELECTOTHERS = 0x4, SVSI_ENSUREVISIBLE = 0x8, SVSI_FOCUSED = 0x10;

    private readonly IShellBrowser _browser;

    public IntPtr TopWindow { get; }

    /// <summary>File system path of the folder shown in the tab, or null for virtual folders (Home, This PC, ...).</summary>
    public string? FolderPath { get; }

    public string FolderName { get; }

    internal ExplorerTab(IntPtr top, IShellBrowser browser, string? path, string name)
    {
        TopWindow = top;
        _browser = browser;
        FolderPath = path;
        FolderName = name;
    }

    /// <summary>Navigates this tab to <paramref name="folder"/> (same tab, like typing in the address bar).</summary>
    public bool Navigate(string folder)
    {
        if (Native.SHParseDisplayName(folder, IntPtr.Zero, out var pidl, 0, out _) != 0 || pidl == IntPtr.Zero)
            return false;
        try { return _browser.BrowseObject(pidl, SBSP_SAMEBROWSER | SBSP_ABSOLUTE) >= 0; }
        finally { Marshal.FreeCoTaskMem(pidl); }
    }

    /// <summary>
    /// Navigates to <paramref name="folder"/> (if needed) and selects <paramref name="itemPath"/> in it.
    /// Returns false only if the tab could not be navigated; selecting the item is best effort.
    /// </summary>
    public async Task<bool> NavigateAndSelectAsync(string folder, string itemPath)
    {
        if (!PathEquals(CurrentFolder(), folder) && !Navigate(folder)) return false;

        if (Native.SHParseDisplayName(itemPath, IntPtr.Zero, out var full, 0, out _) != 0 || full == IntPtr.Zero)
            return true;
        try
        {
            IntPtr child = Native.ILFindLastID(full);
            var sw = Stopwatch.StartNew();
            bool selectedOnce = false;
            while (sw.ElapsedMilliseconds < 4000)
            {
                if (PathEquals(CurrentFolder(), folder) &&
                    _browser.QueryActiveShellView(out var view) >= 0 && view != null &&
                    view.SelectItem(child, SVSI_SELECT | SVSI_DESELECTOTHERS | SVSI_ENSUREVISIBLE | SVSI_FOCUSED) >= 0)
                {
                    if (selectedOnce) break;
                    selectedOnce = true;
                    // The view may still be populating; select once more shortly after so it sticks.
                    await Task.Delay(180);
                    continue;
                }
                await Task.Delay(25);
            }
        }
        catch
        {
            // selection is cosmetic; navigation already happened
        }
        finally { Marshal.FreeCoTaskMem(full); }
        return true;
    }

    private string? CurrentFolder()
    {
        try { return ExplorerShell.GetFolder(_browser, out _); }
        catch { return null; }
    }

    private static bool PathEquals(string? a, string? b) =>
        a != null && b != null &&
        string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}

internal static class ExplorerShell
{
    private static readonly Guid CLSID_ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    private static Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static Guid IID_IShellBrowser = new("000214E2-0000-0000-C000-000000000046");
    private static Guid IID_IPersistFolder2 = new("1AC3D9F0-175C-11D1-95BE-00609797EA4F");

    private static IShellWindows? s_windows; // live collection owned by explorer.exe; reused between hotkey presses

    private static IShellWindows? ShellWindows(bool refresh)
    {
        if (s_windows == null || refresh)
        {
            var type = Type.GetTypeFromCLSID(CLSID_ShellWindows);
            s_windows = type != null ? Activator.CreateInstance(type) as IShellWindows : null;
        }
        return s_windows;
    }

    /// <summary>Loads the shell COM servers so the first hotkey press doesn't pay for it.</summary>
    public static void Warmup() => _ = ShellWindows(refresh: false)?.Count;

    /// <summary>Finds the active tab of the given Explorer window.</summary>
    public static ExplorerTab? FromWindow(IntPtr topHwnd)
    {
        try { return FromWindow(topHwnd, ShellWindows(refresh: false)); }
        catch (COMException) { return FromWindow(topHwnd, ShellWindows(refresh: true)); } // Explorer restarted
    }

    private static ExplorerTab? FromWindow(IntPtr topHwnd, IShellWindows? windows)
    {
        if (windows == null) return null;

        // On Windows 11 every tab is its own shell browser; the active one is the first ShellTabWindowClass child.
        IntPtr activeTab = Native.FindWindowExW(topHwnd, IntPtr.Zero, "ShellTabWindowClass", null);

        IShellBrowser? fallback = null;
        int count = windows.Count;
        for (int i = 0; i < count; i++)
        {
            object? item;
            try { item = windows.Item(i); }
            catch { continue; }
            if (item is not IComServiceProvider sp) continue;

            var service = SID_STopLevelBrowser;
            var iid = IID_IShellBrowser;
            if (sp.QueryService(ref service, ref iid, out var ptr) < 0 || ptr == IntPtr.Zero) continue;

            IShellBrowser browser;
            try { browser = (IShellBrowser)Marshal.GetObjectForIUnknown(ptr); }
            finally { Marshal.Release(ptr); }

            if (browser.GetWindow(out var hwnd) < 0) continue;

            if (hwnd == activeTab || hwnd == topHwnd)
                return Create(topHwnd, browser);

            if (fallback == null && Native.GetAncestor(hwnd, Native.GA_ROOT) == topHwnd)
                fallback = browser;
        }
        return fallback != null ? Create(topHwnd, fallback) : null;
    }

    private static ExplorerTab Create(IntPtr top, IShellBrowser browser)
    {
        string? path = null;
        string name = "";
        try { path = GetFolder(browser, out name); }
        catch { /* virtual or inaccessible */ }
        return new ExplorerTab(top, browser, path, name);
    }

    /// <summary>File system path of the folder in a shell browser (null if virtual).</summary>
    internal static string? GetFolder(IShellBrowser browser, out string displayName)
    {
        displayName = "";
        if (browser.QueryActiveShellView(out var view) < 0 || view is not IFolderView folderView) return null;
        var iid = IID_IPersistFolder2;
        if (folderView.GetFolder(ref iid, out var folder) < 0 || folder is not IPersistFolder2 pf) return null;
        if (pf.GetCurFolder(out var pidl) < 0 || pidl == IntPtr.Zero) return null;
        try
        {
            if (Native.SHGetNameFromIDList(pidl, Native.SIGDN_NORMALDISPLAY, out var display) >= 0)
                displayName = display;
            return Native.SHGetNameFromIDList(pidl, Native.SIGDN_FILESYSPATH, out var path) >= 0 ? path : null;
        }
        finally { Marshal.FreeCoTaskMem(pidl); }
    }

    /// <summary>Opens a new Explorer window, optionally selecting an item.</summary>
    public static void OpenNewWindow(string folder, string? select = null)
    {
        var args = select != null ? $"/select,\"{select}\"" : $"\"{folder}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }

    /// <summary>Opens a file with its default application (Windows shows "Open with" when there is none).</summary>
    public static void OpenWithDefaultApp(string path)
    {
        Process.Start(new ProcessStartInfo(path)
        {
            UseShellExecute = true,
            ErrorDialog = true,
            WorkingDirectory = Path.GetDirectoryName(path) ?? "",
        });
    }

    /// <summary>All open Explorer windows with their active tab path (diagnostics).</summary>
    public static unsafe List<(IntPtr Hwnd, string? Path, string Name)> Probe()
    {
        var list = new List<(IntPtr, string?, string)>();
        s_probeWindows = [];
        Native.EnumWindows(&EnumProc, IntPtr.Zero);
        foreach (var hwnd in s_probeWindows)
        {
            var tab = FromWindow(hwnd);
            list.Add((hwnd, tab?.FolderPath, tab?.FolderName ?? "<no tab found>"));
        }
        return list;
    }

    private static List<IntPtr> s_probeWindows = [];

    [UnmanagedCallersOnly]
    private static int EnumProc(IntPtr hwnd, IntPtr _)
    {
        if (Native.IsWindowVisible(hwnd) && Native.IsExplorerWindow(hwnd)) s_probeWindows.Add(hwnd);
        return 1;
    }
}
