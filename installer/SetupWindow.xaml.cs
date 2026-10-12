using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FuzzyExplore.Shell;
using Microsoft.Win32;

namespace FuzzyExplore.Setup;

internal partial class SetupWindow : Window
{
    private bool _done;

    public SetupWindow()
    {
        InitializeComponent();
        bool dark = ApplyTheme();
        SourceInitialized += (_, _) =>
        {
            int v = dark ? 1 : 0; // dark title bar to match
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref v, sizeof(int));
        };

        var icon = new Uri("pack://application:,,,/app.ico");
        var frames = BitmapDecoder.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
        Logo.Source = frames.FirstOrDefault(f => f.PixelWidth == 64) ?? frames[^1];
        Icon = frames.FirstOrDefault(f => f.PixelWidth == 32) ?? frames[0];

        var v = Setup.Version;
        Subtitle.Text = $"Fuzzy finder for File Explorer  ·  version {v.Major}.{v.Minor}.{v.Build}";

        string? installed = Installation.InstalledVersion;
        if (installed != null)
        {
            InstallButton.Content = "Update";
            LocationText.Text = $"Version {installed} is installed in {Installation.InstallDir}. It will be updated; your settings are kept.";
        }
        else
        {
            LocationText.Text = $"Installs to {Installation.InstallDir}. No administrator rights needed.";
        }

        InstallButton.Click += async (_, _) => await InstallAsync();
        CancelButton.Click += (_, _) => Close(); // Enter = Install (IsDefault), Esc = Cancel (IsCancel)
    }

    private async Task InstallAsync()
    {
        if (_done)
        {
            Close();
            return;
        }

        bool startup = StartupBox.IsChecked == true;
        bool launch = LaunchBox.IsChecked == true;
        string idleText = (string)InstallButton.Content;

        InstallButton.IsEnabled = CancelButton.IsEnabled = StartupBox.IsEnabled = LaunchBox.IsEnabled = false;
        InstallButton.Content = "Installing…";
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            await Task.Run(() => Setup.Run(startup, launch));
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"Setup couldn't finish: {ex.Message}";
            ErrorText.Visibility = Visibility.Visible;
            InstallButton.Content = idleText == "Install" ? "Try again" : idleText;
            InstallButton.IsEnabled = CancelButton.IsEnabled = StartupBox.IsEnabled = LaunchBox.IsEnabled = true;
            return;
        }

        _done = true;
        OptionsPanel.Visibility = Visibility.Collapsed;
        DonePanel.Visibility = Visibility.Visible;
        DoneText.Text = (launch
                ? "It's running in the system tray. Open any File Explorer window and press Ctrl+P."
                : "Start it from the Start menu, then press Ctrl+P in any File Explorer window.")
            + (startup ? " It will also start automatically when you sign in." : "")
            + "\nUninstall any time from Settings → Apps → Installed apps.";
        CancelButton.Visibility = Visibility.Collapsed;
        InstallButton.Content = "Close";
        InstallButton.IsEnabled = true;
    }

    // ---- theme ---------------------------------------------------------------------------------

    private bool ApplyTheme()
    {
        bool dark = false;
        Color accent = Color.FromRgb(0x00, 0x5F, 0xB8), accentDark = Color.FromRgb(0x60, 0xCD, 0xFF);
        try
        {
            using var personalize = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            dark = personalize?.GetValue("AppsUseLightTheme") is int light && light == 0;
            using var accentKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
            if (accentKey?.GetValue("AccentPalette") is byte[] p && p.Length >= 28)
            {
                accentDark = Color.FromRgb(p[4], p[5], p[6]);     // Light2: readable on dark
                accent = Color.FromRgb(p[16], p[17], p[18]);      // Dark1: readable on light
            }
        }
        catch { /* defaults */ }

        void Set(string key, Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            Resources[key] = b;
        }

        if (dark)
        {
            Set("BgBrush", Color.FromRgb(0x20, 0x20, 0x20));
            Set("CardBrush", Color.FromRgb(0x2B, 0x2B, 0x2B));
            Set("StrokeBrush", Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
            Set("FgBrush", Color.FromRgb(0xF2, 0xF2, 0xF2));
            Set("FgSecondaryBrush", Color.FromArgb(0xC2, 0xFF, 0xFF, 0xFF));
            Set("FgTertiaryBrush", Color.FromArgb(0x8A, 0xFF, 0xFF, 0xFF));
            Set("AccentBrush", accentDark);
            Set("OnAccentBrush", Colors.Black);
            Set("ErrorBrush", Color.FromRgb(0xFF, 0x99, 0xA4));
        }
        else
        {
            Set("BgBrush", Color.FromRgb(0xF3, 0xF3, 0xF3));
            Set("CardBrush", Colors.White);
            Set("StrokeBrush", Color.FromArgb(0x14, 0x00, 0x00, 0x00));
            Set("FgBrush", Color.FromRgb(0x1A, 0x1A, 0x1A));
            Set("FgSecondaryBrush", Color.FromArgb(0xB0, 0x00, 0x00, 0x00));
            Set("FgTertiaryBrush", Color.FromArgb(0x80, 0x00, 0x00, 0x00));
            Set("AccentBrush", accent);
            Set("OnAccentBrush", Colors.White);
            Set("ErrorBrush", Color.FromRgb(0xC4, 0x2B, 0x1C));
        }
        return dark;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
