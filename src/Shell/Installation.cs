using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;

namespace FuzzyExplore.Shell;

/// <summary>
/// Per-user install layout (no admin rights): the exe in %LOCALAPPDATA%\Programs\FuzzyExplore,
/// a Start menu shortcut, an "Installed apps" entry and an optional Run key for startup.
/// Shared by the setup program (install) and the app itself (--uninstall).
/// </summary>
internal static class Installation
{
    public const string AppName = "FuzzyExplore";
    public const string ExeName = "FuzzyExplore.exe";
    public const string Publisher = "Nour Mazoukh";
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ExitEventName = @"Local\FuzzyExplore.Exit";
    public const string AutostartArgument = "--autostart";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FuzzyExplore";

    // Version 1.0 was called ExplorerFzf; the setup removes that install so the two don't fight over the hotkey.
    private const string LegacyName = "ExplorerFzf";

    public static string InstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

    public static string InstalledExe => Path.Combine(InstallDir, ExeName);

    private static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");

    public static string RunValue(string exe) => $"\"{exe}\" {AutostartArgument}";

    public static string? InstalledVersion
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return File.Exists(InstalledExe) ? key?.GetValue("DisplayVersion") as string : null;
        }
    }

    // ---- install -------------------------------------------------------------------------------

    public static void Install(Stream exe, bool startWithWindows)
    {
        RemoveLegacyInstall();
        StopRunningInstances();
        Directory.CreateDirectory(InstallDir);

        string temp = InstalledExe + ".new";
        using (var file = File.Create(temp)) exe.CopyTo(file);
        Retry(() => File.Move(temp, InstalledExe, overwrite: true)); // the old exe can stay locked for a moment after exit

        var info = FileVersionInfo.GetVersionInfo(InstalledExe);
        string version = $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}";

        CreateShortcut(ShortcutPath, InstalledExe, "Fuzzy finder for File Explorer: press Ctrl+P in any Explorer window");
        WriteUninstallEntry(version, new FileInfo(InstalledExe).Length);
        SetStartWithWindows(startWithWindows);
    }

    /// <summary>True if FuzzyExplore (or the ExplorerFzf 1.0 it replaces) is running for this user.</summary>
    public static bool IsRunning()
    {
        foreach (var name in new[] { Path.GetFileNameWithoutExtension(ExeName), LegacyName })
        {
            var processes = SessionProcesses(name);
            bool any = processes.Count > 0;
            foreach (var p in processes) p.Dispose();
            if (any) return true;
        }
        return false;
    }

    /// <summary>
    /// Starts the installed app as the signed-in user. When setup runs elevated (Chocolatey, "Run as administrator"),
    /// starting it directly would make the tray app elevated too, and an elevated app can't drive the non-elevated
    /// File Explorer. Explorer launches it with the user's normal token instead.
    /// </summary>
    public static void Launch()
    {
        if (IsElevated())
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{InstalledExe}\"") { UseShellExecute = false });
        else
            Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = true, WorkingDirectory = InstallDir });
    }

    private static bool IsElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    /// <summary>Processes with this name in the current Windows session, excluding this one (never another user's).</summary>
    private static List<Process> SessionProcesses(string name)
    {
        int self = Environment.ProcessId, session = Process.GetCurrentProcess().SessionId;
        var result = new List<Process>();
        foreach (var p in Process.GetProcessesByName(name))
        {
            if (p.Id != self && p.SessionId == session) result.Add(p);
            else p.Dispose();
        }
        return result;
    }

    public static void SetStartWithWindows(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(AppName, RunValue(InstalledExe));
        else key.DeleteValue(AppName, throwOnMissingValue: false);
    }

    private static void WriteUninstallEntry(string version, long size)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", Publisher);
        key.SetValue("DisplayIcon", $"\"{InstalledExe}\",0");
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{InstalledExe}\" --uninstall --quiet");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)Math.Max(1, size / 1024), RegistryValueKind.DWord);
    }

    // ---- uninstall -----------------------------------------------------------------------------

    /// <summary>Removes everything except the user's settings in %APPDATA%\FuzzyExplore.</summary>
    public static void Uninstall()
    {
        StopRunningInstances();

        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true))
            run?.DeleteValue(AppName, throwOnMissingValue: false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        try { File.Delete(ShortcutPath); } catch { /* already gone */ }

        if (!Directory.Exists(InstallDir)) return;
        bool runningFromInstallDir = Environment.ProcessPath is { } self &&
            self.StartsWith(InstallDir + "\\", StringComparison.OrdinalIgnoreCase);
        if (runningFromInstallDir)
        {
            // An exe can't delete itself: let cmd remove the folder once this process has exited.
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{InstallDir}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Path.GetTempPath(),
            });
        }
        else
        {
            Retry(() => Directory.Delete(InstallDir, recursive: true));
        }
    }

    /// <summary>Stops and removes an ExplorerFzf 1.0 install (process, startup entry, shortcut, uninstall entry, files).</summary>
    private static void RemoveLegacyInstall()
    {
        var running = SessionProcesses(LegacyName);
        if (running.Count > 0)
        {
            if (EventWaitHandle.TryOpenExisting($@"Local\{LegacyName}.Exit", out var exit))
            {
                using (exit) exit.Set();
            }
            foreach (var p in running)
            {
                try { if (!p.WaitForExit(3000)) { p.Kill(); p.WaitForExit(2000); } }
                catch { /* already exited */ }
                finally { p.Dispose(); }
            }
        }

        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true))
            run?.DeleteValue(LegacyName, throwOnMissingValue: false);
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{LegacyName}", throwOnMissingSubKey: false);
        try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), LegacyName + ".lnk")); }
        catch { /* already gone */ }
        string legacyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", LegacyName);
        if (Directory.Exists(legacyDir))
        {
            try { Retry(() => Directory.Delete(legacyDir, recursive: true)); }
            catch { /* leftover files are harmless */ }
        }
    }

    // ---- helpers -------------------------------------------------------------------------------

    /// <summary>Asks a running FuzzyExplore to exit (named event), then force-closes anything left.</summary>
    public static void StopRunningInstances()
    {
        var others = SessionProcesses(Path.GetFileNameWithoutExtension(ExeName));
        if (others.Count == 0) return;

        if (EventWaitHandle.TryOpenExisting(ExitEventName, out var exit))
        {
            using (exit) exit.Set();
        }
        foreach (var p in others)
        {
            try
            {
                if (!p.WaitForExit(3000)) { p.Kill(); p.WaitForExit(2000); }
            }
            catch { /* already exited */ }
            finally { p.Dispose(); }
        }
    }

    private static void Retry(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { action(); return; }
            catch (IOException) when (attempt < 15) { Thread.Sleep(200); }
            catch (UnauthorizedAccessException) when (attempt < 15) { Thread.Sleep(200); }
        }
    }

    private static void CreateShortcut(string path, string target, string description)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(target);
        link.SetWorkingDirectory(Path.GetDirectoryName(target)!);
        link.SetDescription(description);
        link.SetIconLocation(target, 0);
        ((IPersistFile)link).Save(path, true);
        Marshal.FinalReleaseComObject(link);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr findData, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out ushort hotkey);
        void SetHotkey(ushort hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int cch, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
