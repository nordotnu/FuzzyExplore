using System.Diagnostics;
using System.Text;
using System.Windows;
using FuzzyExplore.Fzf;
using FuzzyExplore.Indexing;
using FuzzyExplore.Search;
using FuzzyExplore.Shell;

namespace FuzzyExplore;

internal static class Program
{
    private const string ShowEventName = @"Local\FuzzyExplore.Show";

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--uninstall") && !AppPackage.IsPackaged) return Uninstall(quiet: args.Contains("--quiet"));
        if (args.Length > 0 && DevCommands.TryRun(args, out int exitCode)) return exitCode;

        using var mutex = new Mutex(initiallyOwned: true, @"Local\FuzzyExplore.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            // Already running (e.g. started at sign-in, then launched from Start): bring up its welcome window.
            if (EventWaitHandle.TryOpenExisting(ShowEventName, out var show))
            {
                AllowSetForegroundWindow(-1 /*ASFW_ANY*/);
                using (show) show.Set();
            }
            else
            {
                MessageBox.Show("FuzzyExplore is already running.\n\nPress the hotkey (default Ctrl+P) in a File Explorer window, or use the tray icon.",
                    "FuzzyExplore", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            return 0;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            // A background helper should never disappear silently: log and keep running.
            LogError(e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogError(e.ExceptionObject as Exception);
        // The installer / uninstaller signals this event to close the running copy cleanly (removes the tray icon).
        using var exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Installation.ExitEventName);
        ThreadPool.RegisterWaitForSingleObject(exitSignal,
            (_, _) => app.Dispatcher.BeginInvoke(() => app.Shutdown()), null, Timeout.Infinite, executeOnlyOnce: true);

        AppHost? host = null;
        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        ThreadPool.RegisterWaitForSingleObject(showSignal,
            (_, _) => app.Dispatcher.BeginInvoke(() => host?.ShowWelcome()), null, Timeout.Infinite, executeOnlyOnce: false);

        app.Startup += (_, _) => host = new AppHost(args);
        app.Exit += (_, _) => host?.Dispose();
        app.Run();
        GC.KeepAlive(mutex);
        return 0;
    }

    private static int Uninstall(bool quiet)
    {
        try
        {
            Installation.Uninstall();
            if (!quiet)
                MessageBox.Show($"FuzzyExplore has been uninstalled.\n\nYour settings are kept in {Settings.Folder}.",
                    "FuzzyExplore", MessageBoxButton.OK, MessageBoxImage.Information);
            return 0;
        }
        catch (Exception ex)
        {
            LogError(ex);
            if (!quiet) MessageBox.Show($"Uninstall failed: {ex.Message}", "FuzzyExplore", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    private static void LogError(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            File.AppendAllText(Path.Combine(Settings.Folder, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { /* nowhere left to report */ }
    }
}

/// <summary>Headless commands used for diagnostics and benchmarking.</summary>
internal static class DevCommands
{
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        switch (args[0])
        {
            case "--probe" when args.Length >= 2:
                File.WriteAllText(args[1], Probe());
                return true;
            case "--bench" when args.Length >= 3:
                File.WriteAllText(args[2], Bench(args[1], args.Skip(3).ToArray()));
                return true;
            case "--diag" when args.Length >= 2:
                File.WriteAllText(args[1], Diagnostics(args.Length > 2 ? args[2] : null));
                return true;
            case "--navtest" when args.Length >= 3:
                string navOut = Path.Combine(Path.GetTempPath(), "efzf", "nav.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(navOut)!);
                File.WriteAllText(navOut, NavTest(args[1], args[2], args.Length > 3 ? args[3] : null));
                return true;
            case "--micro" when args.Length >= 4:
                File.WriteAllText(args[2], Micro(args[1], args[3]));
                return true;
            case "--rank" when args.Length >= 4:
                File.WriteAllLines(args[3], Rank(File.ReadAllLines(args[1]), args[2]));
                return true;
            default:
                return false;
        }
    }

    private static string Probe()
    {
        var sb = new StringBuilder();
        var sw = Stopwatch.StartNew();
        foreach (var (hwnd, path, name) in ExplorerShell.Probe())
            sb.AppendLine($"0x{hwnd:X}\t{name}\t{path ?? "<virtual>"}");
        sb.AppendLine($"elapsed {sw.Elapsed.TotalMilliseconds:0.0} ms");
        return sb.ToString();
    }

    private static string Bench(string root, string[] queries)
    {
        var sb = new StringBuilder();
        var settings = new Settings();
        if (int.TryParse(Environment.GetEnvironmentVariable("EFZF_THREADS"), out int threads)) settings.WalkerThreads = threads;
        var sw = Stopwatch.StartNew();
        var index = FileIndex.StartNew(root, settings);
        while (!index.IsComplete) Thread.Sleep(1);
        sb.AppendLine($"index: {index.Count:N0} entries ({index.FolderCount:N0} folders) in {sw.Elapsed.TotalMilliseconds:0} ms; error={index.Error}");
        sb.AppendLine($"memory: {GC.GetTotalMemory(true) / 1024 / 1024} MB managed");

        var list = queries.Length > 0 ? queries : ["c", "cs", "prog", "progcs", "srvadm", "'json", ".cs$", "^src"];
        using (var warm = new SearchEngine())
            foreach (var q in list) warm.RunSync(new SearchRequest(index, q, Filter.All, 500)); // let the JIT settle

        using var engine = new SearchEngine();
        foreach (var q in list)
        {
            // simulate typing: each prefix in turn (exercises the incremental path)
            double typed = 0;
            SearchSnapshot? snap = null;
            for (int len = 1; len <= q.Length; len++)
            {
                var t = Stopwatch.StartNew();
                snap = engine.RunSync(new SearchRequest(index, q[..len], Filter.All, 500));
                typed += t.Elapsed.TotalMilliseconds;
            }
            var cold = Stopwatch.StartNew();
            using (var fresh = new SearchEngine())
                fresh.RunSync(new SearchRequest(index, q, Filter.All, 500));
            sb.AppendLine($"query '{q}': {snap!.MatchCount:N0} matches; full scan {cold.Elapsed.TotalMilliseconds:0.0} ms; typed char-by-char {typed:0.0} ms total");
            foreach (var id in snap.Top.Take(5)) sb.AppendLine($"    {index.RelativePath(id)}");
        }
        return sb.ToString();
    }

    /// <summary>Packaging diagnostics: identity, settings location, startup task (optionally switched "on"/"off").</summary>
    private static string Diagnostics(string? startup)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"version          {AppInfo.Version}");
        sb.AppendLine($"packaged         {AppPackage.IsPackaged}  family={AppPackage.FamilyName ?? "-"}");
        sb.AppendLine($"exe              {Environment.ProcessPath}");
        sb.AppendLine($"settings folder  {Settings.Folder}");
        sb.AppendLine($"signed-in launch {Autostart.LaunchedAtSignIn([])}");
        if (AppPackage.IsPackaged) sb.AppendLine($"startup task     {AppPackage.GetStartupState()}");
        sb.AppendLine($"autostart        {Autostart.IsEnabled}");
        if (startup is "on" or "off")
        {
            string? message = Autostart.Set(startup == "on");
            sb.AppendLine($"set {startup,-3}           -> enabled={Autostart.IsEnabled}" +
                          (AppPackage.IsPackaged ? $" state={AppPackage.GetStartupState()}" : "") + (message != null ? $" ({message})" : ""));
        }
        return sb.ToString();
    }

    /// <summary>Navigates (and optionally selects in) a specific Explorer window, then reports what it shows.</summary>
    private static string NavTest(string hwndHex, string folder, string? select)
    {
        var hwnd = new IntPtr(Convert.ToInt64(hwndHex.Replace("0x", ""), 16));
        var sb = new StringBuilder();
        var sw = Stopwatch.StartNew();
        var tab = ExplorerShell.FromWindow(hwnd);
        sb.AppendLine($"tab: {tab?.FolderPath ?? "<null>"} ({sw.Elapsed.TotalMilliseconds:0.0} ms)");
        if (tab == null) return sb.ToString();

        System.Threading.SynchronizationContext.SetSynchronizationContext(
            new System.Windows.Threading.DispatcherSynchronizationContext());
        sw.Restart();
        bool ok;
        if (select == null) ok = tab.Navigate(folder);
        else
        {
            var task = tab.NavigateAndSelectAsync(folder, select);
            var frame = new System.Windows.Threading.DispatcherFrame();
            task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            ok = task.Result;
        }
        sb.AppendLine($"navigate ok={ok} ({sw.Elapsed.TotalMilliseconds:0.0} ms)");
        Thread.Sleep(400);
        var after = ExplorerShell.FromWindow(hwnd);
        sb.AppendLine($"now showing: {after?.FolderPath ?? "<null>"}");
        return sb.ToString();
    }

    private static string Micro(string root, string query)
    {
        var sb = new StringBuilder();
        var index = FileIndex.StartNew(root, new Settings());
        while (!index.IsComplete) Thread.Sleep(1);
        int n = index.Count;
        var pattern = Pattern.Parse(query);
        var s = new MatchScratch();
        var buf = new char[4096];

        for (int round = 0; round < 3; round++)
        {
            var sw = Stopwatch.StartNew();
            long chars = 0;
            for (int i = 0; i < n; i++)
            {
                ref readonly var e = ref index[i];
                var dir = index.DirPath(e.Dir);
                dir.CopyTo(buf);
                index.Name(e).CopyTo(buf.AsSpan(dir.Length));
                chars += dir.Length + e.NameLen;
            }
            double copy = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            int passMask = 0;
            for (int i = 0; i < n; i++)
                if ((index[i].Mask & pattern.RequiredMask) == pattern.RequiredMask) passMask++;
            double mask = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            int matches = 0;
            for (int i = 0; i < n; i++)
            {
                ref readonly var e = ref index[i];
                if ((e.Mask & pattern.RequiredMask) != pattern.RequiredMask) continue;
                var dir = index.DirPath(e.Dir);
                dir.CopyTo(buf);
                index.Name(e).CopyTo(buf.AsSpan(dir.Length));
                if (pattern.Match(buf.AsSpan(0, dir.Length + e.NameLen), s, out _, out _)) matches++;
            }
            double match = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            using (var eng = new SearchEngine()) eng.RunSync(new SearchRequest(index, query, Filter.All, 500));
            double engine = sw.Elapsed.TotalMilliseconds;

            sb.AppendLine($"round {round}: n={n:N0} avgLen={chars / (double)n:0.0} | copy {copy:0.0} ms | mask {mask:0.0} ms (pass {passMask:N0}) | " +
                          $"match 1-thread {match:0.0} ms ({matches:N0}) | engine {engine:0.0} ms");
        }
        return sb.ToString();
    }

    /// <summary>Ranks lines exactly like the engine does (used to compare against `fzf --filter --scheme=path`).</summary>
    private static IEnumerable<string> Rank(string[] lines, string query)
    {
        var pattern = Pattern.Parse(query);
        var s = new MatchScratch();
        var ranked = new List<(int Score, int Tie, int Len, int Idx, string Line)>();
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (!pattern.Match(line, s, out int score, out int begin)) continue;
            int lastDelim = Math.Max(line.LastIndexOf('\\'), line.LastIndexOf('/'));
            int tie = begin > lastDelim ? begin - lastDelim : 0xFFF;
            ranked.Add((score, tie, line.Length, i, line));
        }
        return ranked.OrderByDescending(r => r.Score).ThenBy(r => r.Tie).ThenBy(r => r.Len).ThenBy(r => r.Idx)
            .Select(r => $"{r.Score}\t{r.Tie}\t{r.Line}");
    }
}
