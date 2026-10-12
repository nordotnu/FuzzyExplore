using Microsoft.Win32;

namespace ExplorerFzf.Shell;

/// <summary>"Start with Windows" via the per-user Run key (the same value the installer writes).</summary>
internal static class Autostart
{
    private static string Command => Installation.RunValue(Environment.ProcessPath!);

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Installation.RunKey);
            return key?.GetValue(Installation.AppName) is string v && string.Equals(v, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Installation.RunKey);
        if (enabled) key.SetValue(Installation.AppName, Command);
        else key.DeleteValue(Installation.AppName, throwOnMissingValue: false);
    }
}
