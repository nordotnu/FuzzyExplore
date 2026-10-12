using System.Diagnostics;
using System.Reflection;

namespace FuzzyExplore;

/// <summary>Version, settings file and license notices: things the tray menu and the welcome window both open.</summary>
internal static class AppInfo
{
    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    public static void OpenSettingsFile()
    {
        if (!File.Exists(Settings.FilePath)) new Settings().Save();
        Open(Settings.FilePath);
    }

    /// <summary>Writes the embedded THIRD-PARTY-NOTICES.txt (fzf's MIT license) next to the settings and opens it.</summary>
    public static void OpenThirdPartyNotices()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("THIRD-PARTY-NOTICES.txt");
            if (stream == null) return;
            Directory.CreateDirectory(Settings.Folder);
            string path = Path.Combine(Settings.Folder, "THIRD-PARTY-NOTICES.txt");
            using (var file = File.Create(path)) stream.CopyTo(file);
            Open(path);
        }
        catch { /* nothing sensible to do */ }
    }

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true }); }
    }
}
