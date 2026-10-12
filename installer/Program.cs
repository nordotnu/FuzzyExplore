using System.Windows;
using ExplorerFzf.Shell;

namespace ExplorerFzf.Setup;

internal static class Program
{
    /// <summary>
    /// ExplorerFzf-Setup.exe                 interactive setup
    /// ExplorerFzf-Setup.exe --silent        install with defaults (start with Windows, launch)
    ///                       --no-startup    don't add to startup (with --silent)
    ///                       --no-launch     don't start the app afterwards (with --silent)
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--silent"))
        {
            try
            {
                Setup.Run(startWithWindows: !args.Contains("--no-startup"), launch: !args.Contains("--no-launch"));
                return 0;
            }
            catch
            {
                return 1;
            }
        }

        var app = new Application();
        var window = new SetupWindow();
        if (args.Contains("--noactivate")) window.ShowActivated = false;
        return app.Run(window);
    }
}

internal static class Setup
{
    public static Version Version => typeof(Setup).Assembly.GetName().Version ?? new Version(1, 0, 0);

    public static void Run(bool startWithWindows, bool launch)
    {
        using var exe = typeof(Setup).Assembly.GetManifestResourceStream(Installation.ExeName)
                        ?? throw new InvalidOperationException("This setup file is damaged (the app is missing). Download or build it again.");
        Installation.Install(exe, startWithWindows);
        if (launch) Installation.Launch();
    }
}
