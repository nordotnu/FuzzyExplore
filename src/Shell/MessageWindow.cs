using System.Windows.Interop;

namespace FuzzyExplore.Shell;

/// <summary>Hidden top-level window that receives hotkey, tray and broadcast messages.</summary>
internal sealed class MessageWindow : IDisposable
{
    private readonly HwndSource _source;
    private readonly List<HwndSourceHook> _hooks = [];

    public IntPtr Handle => _source.Handle;

    public MessageWindow()
    {
        var p = new HwndSourceParameters("FuzzyExplore")
        {
            Width = 0,
            Height = 0,
            PositionX = -32000,
            PositionY = -32000,
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, never shown
            ExtendedWindowStyle = 0x00000080,         // WS_EX_TOOLWINDOW
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    public void AddHook(HwndSourceHook hook) => _hooks.Add(hook);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        foreach (var hook in _hooks)
        {
            var r = hook(hwnd, msg, w, l, ref handled);
            if (handled) return r;
        }
        return IntPtr.Zero;
    }

    public void Dispose() => _source.Dispose();
}
