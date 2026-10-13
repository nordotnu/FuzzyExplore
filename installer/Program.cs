using System.Windows;
using FuzzyExplore.Shell;

namespace FuzzyExplore.Setup;

internal static class Program
{
    /// <summary>
    /// FuzzyExplore-Setup.exe                 interactive setup
    /// FuzzyExplore-Setup.exe --silent        install with defaults (start with Windows, launch)
    ///                       --no-startup    don't add to startup (with --silent)
    ///                       --no-launch     don't start the app afterwards (with --silent), unless it was
    ///                                       running before: an update restarts it (used by winget)
    /// Exit code 0 = installed, 1 = failed.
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
        // An update closes the running copy; bring it back afterwards so upgrading never leaves the user without it.
        bool wasRunning = Installation.IsRunning();
        Installation.Install(exe, startWithWindows);
        if (launch || wasRunning) Installation.Launch();
    }
}
