using System.Diagnostics;
using Microsoft.Win32;

namespace FuzzyExplore.Shell;

/// <summary>
/// "Start with Windows". Packaged (Store) builds use the MSIX startup task, which also shows up in
/// Settings → Apps → Startup; the setup.exe / portable build uses the per-user Run key.
/// </summary>
internal static class Autostart
{
    public const string Argument = Installation.AutostartArgument;

    private static string RunCommand => Installation.RunValue(Environment.ProcessPath!);

    public static bool IsEnabled
    {
        get
        {
            if (AppPackage.IsPackaged)
                return AppPackage.GetStartupState() is AppPackage.StartupState.Enabled or AppPackage.StartupState.EnabledByPolicy;
            using var key = Registry.CurrentUser.OpenSubKey(Installation.RunKey);
            return key?.GetValue(Installation.AppName) is string v && string.Equals(v, RunCommand, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Turns start-at-sign-in on or off. Returns a message for the user when Windows needs them to do it.</summary>
    public static string? Set(bool enabled)
    {
        if (AppPackage.IsPackaged)
        {
            if (!enabled)
            {
                AppPackage.DisableStartup();
                return null;
            }
            var state = AppPackage.EnableStartup();
            if (state is AppPackage.StartupState.Enabled or AppPackage.StartupState.EnabledByPolicy) return null;
            // Turned off by the user (Task Manager / Settings) or by policy: only Windows' own page can turn it back on.
            OpenStartupSettings();
            return "Windows only lets you turn this back on yourself: switch FuzzyExplore on in the Startup apps page that just opened.";
        }

        using var key = Registry.CurrentUser.CreateSubKey(Installation.RunKey);
        if (enabled) key.SetValue(Installation.AppName, RunCommand);
        else key.DeleteValue(Installation.AppName, throwOnMissingValue: false);
        return null;
    }

    /// <summary>True when this process was started automatically at sign-in rather than by the user.</summary>
    public static bool LaunchedAtSignIn(string[] args) =>
        args.Contains(Argument) || AppPackage.LaunchedByStartupTask();

    public static void OpenStartupSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true }); }
        catch { /* settings app unavailable */ }
    }
}
