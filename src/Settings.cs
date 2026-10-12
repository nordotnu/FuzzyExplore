using System.Text.Json;
using System.Text.Json.Serialization;

namespace FuzzyExplore;

internal sealed class Settings
{
    /// <summary>Hotkey, active only while a File Explorer window is focused. E.g. "Ctrl+P", "Alt+Space", "F1", "Ctrl+Shift+F".</summary>
    public string Hotkey { get; set; } = "Ctrl+P";

    /// <summary>Directory names that are never entered (same idea as fzf's --walker-skip).</summary>
    public List<string> SkipDirectories { get; set; } = [".git", "node_modules", ".vs"];

    /// <summary>Skip entries that are both Hidden and System (e.g. $RECYCLE.BIN, System Volume Information).</summary>
    public bool SkipHiddenSystem { get; set; } = true;

    /// <summary>Descend into symbolic links and junctions.</summary>
    public bool FollowSymlinks { get; set; }

    /// <summary>How many of the best matches are kept for display.</summary>
    public int MaxResults { get; set; } = 500;

    /// <summary>"system", "dark" or "light".</summary>
    public string Theme { get; set; } = "system";

    /// <summary>Translucent (acrylic) window background on Windows 11.</summary>
    public bool Acrylic { get; set; } = true;

    /// <summary>Directory walker threads. 0 = automatic.</summary>
    public int WalkerThreads { get; set; }

    /// <summary>Render with the GPU. Off by default: software rendering is as fast here and uses ~150 MB less memory. Needs a restart.</summary>
    public bool GpuRendering { get; set; }

    private static string RoamingFolder(string app) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), app);

    /// <summary>
    /// %APPDATA%\FuzzyExplore normally. In the Store (MSIX) build, AppData writes are redirected into the package,
    /// where Notepad couldn't find them, so the package's own LocalCache folder is used directly instead.
    /// </summary>
    [JsonIgnore]
    public static string Folder { get; } = Shell.AppPackage.LocalCacheFolder is { } cache
        ? Path.Combine(cache, "Settings")
        : RoamingFolder("FuzzyExplore");

    [JsonIgnore]
    public static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load(out bool firstRun, out string? error)
    {
        firstRun = false;
        error = null;
        try
        {
            if (!File.Exists(FilePath)) MigrateFromOlderLocation();
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var s = JsonSerializer.Deserialize(json, SettingsJson.Default.Settings) ?? new Settings();
                s.Normalize();
                return s;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return new Settings();
        }

        firstRun = true;
        var defaults = new Settings();
        defaults.Save();
        return defaults;
    }

    /// <summary>Keeps the user's settings from the unpackaged build or from version 1.0 (named ExplorerFzf).</summary>
    private static void MigrateFromOlderLocation()
    {
        foreach (var folder in new[] { RoamingFolder("FuzzyExplore"), RoamingFolder("ExplorerFzf") })
        {
            string candidate = Path.Combine(folder, "settings.json");
            if (string.Equals(candidate, FilePath, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate)) continue;
            try
            {
                Directory.CreateDirectory(Folder);
                File.Copy(candidate, FilePath, overwrite: false);
                return;
            }
            catch { /* start with defaults */ }
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, SettingsJson.Default.Settings));
        }
        catch
        {
            // Settings are optional; defaults keep working.
        }
    }

    private void Normalize()
    {
        SkipDirectories ??= [];
        if (MaxResults < 50) MaxResults = 50;
        if (MaxResults > 10_000) MaxResults = 10_000;
        if (WalkerThreads < 0) WalkerThreads = 0;
        Hotkey = string.IsNullOrWhiteSpace(Hotkey) ? "Ctrl+P" : Hotkey.Trim();
        Theme = (Theme ?? "system").Trim().ToLowerInvariant();
    }

    /// <summary>Fingerprint of settings that affect what gets indexed.</summary>
    [JsonIgnore]
    public string IndexKey => string.Join('|', SkipDirectories.Select(s => s.ToLowerInvariant()).Order()) + $"|{SkipHiddenSystem}|{FollowSymlinks}";
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
