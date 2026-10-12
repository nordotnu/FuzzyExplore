using System.Runtime.InteropServices;
using FuzzyExplore.Interop;

namespace FuzzyExplore.Shell;

internal sealed record TrayMenuItem(string Text, Action? OnClick = null, bool Checked = false, bool Enabled = true)
{
    public static readonly TrayMenuItem Separator = new("-");
}

/// <summary>Minimal Shell_NotifyIcon wrapper with a native context menu (no WinForms dependency).</summary>
internal sealed class TrayIcon : IDisposable
{
    private const int CallbackMessage = Native.WM_APP + 1;
    private const int IconId = 1;

    private readonly MessageWindow _window;
    private readonly uint _taskbarCreated;
    private readonly IntPtr _icon;
    private readonly string _tooltip;

    public Func<IReadOnlyList<TrayMenuItem>>? MenuProvider { get; set; }
    public event Action? Clicked;

    public TrayIcon(MessageWindow window, string tooltip)
    {
        _window = window;
        _tooltip = tooltip;
        _taskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");
        _icon = LoadIcon();
        _window.AddHook(WndProc);
        Add();
    }

    private static IntPtr LoadIcon()
    {
        int size = Native.GetSystemMetrics(49); // SM_CXSMICON
        var exe = Environment.ProcessPath;
        if (exe != null && Native.SHDefExtractIconW(exe, 0, 0, out var large, out var small, (uint)((size << 16) | 32)) == 0)
        {
            if (large != IntPtr.Zero) Native.DestroyIcon(large);
            return small;
        }
        return IntPtr.Zero;
    }

    private Native.NOTIFYICONDATAW Data(int flags) => new()
    {
        cbSize = Marshal.SizeOf<Native.NOTIFYICONDATAW>(),
        hWnd = _window.Handle,
        uID = IconId,
        uFlags = flags,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = _tooltip,
        szInfo = "",
        szInfoTitle = "",
    };

    private void Add()
    {
        var data = Data(Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP | Native.NIF_SHOWTIP);
        Native.Shell_NotifyIconW(Native.NIM_ADD, ref data);
        data.uVersion = Native.NOTIFYICON_VERSION_4;
        Native.Shell_NotifyIconW(Native.NIM_SETVERSION, ref data);
    }

    public void ShowBalloon(string title, string text, bool warning = false)
    {
        var data = Data(Native.NIF_INFO);
        data.szInfoTitle = title;
        data.szInfo = text;
        data.dwInfoFlags = warning ? Native.NIIF_WARNING : Native.NIIF_INFO;
        Native.Shell_NotifyIconW(Native.NIM_MODIFY, ref data);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == CallbackMessage)
        {
            int ev = (int)(l.ToInt64() & 0xFFFF);
            int x = (short)(w.ToInt64() & 0xFFFF), y = (short)((w.ToInt64() >> 16) & 0xFFFF);
            switch (ev)
            {
                case Native.WM_CONTEXTMENU:
                    ShowMenu(x, y);
                    break;
                case Native.NIN_SELECT:
                case Native.NIN_KEYSELECT:
                    Clicked?.Invoke();
                    break;
            }
            handled = true;
        }
        else if (msg == (int)_taskbarCreated)
        {
            Add(); // Explorer restarted
        }
        return IntPtr.Zero;
    }

    private void ShowMenu(int x, int y)
    {
        var items = MenuProvider?.Invoke();
        if (items == null || items.Count == 0) return;

        IntPtr menu = Native.CreatePopupMenu();
        try
        {
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == TrayMenuItem.Separator)
                {
                    Native.AppendMenuW(menu, 0x800 /*MF_SEPARATOR*/, 0, null);
                    continue;
                }
                uint flags = (item.Checked ? 0x8u : 0) | (item.Enabled ? 0 : 0x1u); // MF_CHECKED / MF_GRAYED
                Native.AppendMenuW(menu, flags, (nuint)(i + 1), item.Text);
            }

            Native.SetForegroundWindow(_window.Handle);
            int cmd = Native.TrackPopupMenuEx(menu, 0x100 /*TPM_RETURNCMD*/ | 0x2 /*TPM_RIGHTBUTTON*/ | 0x80 /*TPM_NONOTIFY*/,
                x, y, _window.Handle, IntPtr.Zero);
            Native.PostMessageW(_window.Handle, Native.WM_NULL, IntPtr.Zero, IntPtr.Zero);
            if (cmd > 0 && cmd <= items.Count) items[cmd - 1].OnClick?.Invoke();
        }
        finally
        {
            Native.DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        var data = Data(0);
        Native.Shell_NotifyIconW(Native.NIM_DELETE, ref data);
        if (_icon != IntPtr.Zero) Native.DestroyIcon(_icon);
    }
}
