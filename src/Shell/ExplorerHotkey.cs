using System.Windows.Input;
using FuzzyExplore.Interop;

namespace FuzzyExplore.Shell;

/// <summary>
/// A hotkey that only exists while File Explorer is the foreground window.
/// The key is registered when Explorer gains focus and released when anything else does,
/// so other applications keep their own shortcut (e.g. Ctrl+P still prints in Word).
/// </summary>
internal sealed class ExplorerHotkey : IDisposable
{
    private const int HotkeyId = 0x4658; // "FX"

    private readonly MessageWindow _window;
    private readonly Native.WinEventDelegate _proc; // keep alive for the native hook
    private readonly IntPtr _hook;
    private uint _mods, _vk;
    private bool _registered;
    private bool _enabled = true;

    public event Action<IntPtr>? Pressed;
    public event Action<string>? RegistrationFailed;

    public string DisplayText { get; private set; } = "";

    public ExplorerHotkey(MessageWindow window)
    {
        _window = window;
        _window.AddHook(WndProc);
        _proc = OnWinEvent;
        _hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
    }

    public bool TrySet(string spec, out string? error)
    {
        if (!TryParse(spec, out uint mods, out uint vk, out string display))
        {
            error = $"Unrecognized hotkey \"{spec}\". Examples: Ctrl+P, Alt+Space, F1, Ctrl+Shift+F.";
            return false;
        }
        Unregister();
        _mods = mods;
        _vk = vk;
        DisplayText = display;
        error = null;
        Sync(Native.GetForegroundWindow());
        return true;
    }

    /// <summary>Temporarily stop listening (e.g. while our own window is showing).</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            Sync(Native.GetForegroundWindow());
        }
    }

    private void OnWinEvent(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject == 0) Sync(hwnd);
    }

    private void Sync(IntPtr foreground)
    {
        bool want = _enabled && _vk != 0 && Native.IsExplorerWindow(foreground);
        if (want && !_registered) Register();
        else if (!want && _registered) Unregister();
    }

    private void Register()
    {
        _registered = Native.RegisterHotKey(_window.Handle, HotkeyId, _mods | Native.MOD_NOREPEAT, _vk);
        if (!_registered)
            RegistrationFailed?.Invoke($"{DisplayText} is already used by another application. Pick a different hotkey in settings.");
    }

    private void Unregister()
    {
        if (!_registered) return;
        Native.UnregisterHotKey(_window.Handle, HotkeyId);
        _registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && w.ToInt32() == HotkeyId)
        {
            handled = true;
            var fg = Native.GetForegroundWindow();
            if (Native.IsExplorerWindow(fg)) Pressed?.Invoke(fg);
            else Unregister();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        if (_hook != IntPtr.Zero) Native.UnhookWinEvent(_hook);
    }

    // ---- parsing -------------------------------------------------------------------------------

    public static bool TryParse(string spec, out uint mods, out uint vk, out string display)
    {
        mods = 0;
        vk = 0;
        display = "";
        var parts = spec.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;

        var shown = new List<string>();
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= Native.MOD_CONTROL; break;
                case "alt": mods |= Native.MOD_ALT; break;
                case "shift": mods |= Native.MOD_SHIFT; break;
                case "win" or "windows" or "meta": mods |= Native.MOD_WIN; break;
                default: return false;
            }
        }
        if ((mods & Native.MOD_CONTROL) != 0) shown.Add("Ctrl");
        if ((mods & Native.MOD_ALT) != 0) shown.Add("Alt");
        if ((mods & Native.MOD_SHIFT) != 0) shown.Add("Shift");
        if ((mods & Native.MOD_WIN) != 0) shown.Add("Win");

        string key = parts[^1];
        string k = key.ToLowerInvariant();
        string keyName = key.Length == 1 ? key.ToUpperInvariant() : char.ToUpperInvariant(key[0]) + key[1..];

        if (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0])) vk = char.ToUpperInvariant(key[0]);
        else if (k.Length >= 2 && k[0] == 'f' && int.TryParse(k[1..], out int fn) && fn is >= 1 and <= 24) vk = (uint)(0x70 + fn - 1);
        else
        {
            vk = k switch
            {
                "space" => 0x20,
                "enter" or "return" => 0x0D,
                "tab" => 0x09,
                "`" or "backtick" or "tilde" or "oem3" => 0xC0,
                "," or "comma" => 0xBC,
                "." or "period" => 0xBE,
                "/" or "slash" => 0xBF,
                ";" or "semicolon" => 0xBA,
                "'" or "quote" => 0xDE,
                "[" => 0xDB,
                "]" => 0xDD,
                "\\" or "backslash" => 0xDC,
                "-" or "minus" => 0xBD,
                "=" or "equals" => 0xBB,
                "insert" => 0x2D,
                "home" => 0x24,
                "end" => 0x23,
                "pageup" => 0x21,
                "pagedown" => 0x22,
                _ => 0,
            };
            if (vk == 0 && Enum.TryParse<Key>(key, ignoreCase: true, out var wpfKey))
                vk = (uint)KeyInterop.VirtualKeyFromKey(wpfKey);
        }
        if (vk == 0) return false;

        shown.Add(keyName);
        display = string.Join('+', shown);
        return true;
    }
}
