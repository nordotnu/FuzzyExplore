using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using FuzzyExplore.Interop;
using FuzzyExplore.Shell;

namespace FuzzyExplore.UI;

/// <summary>First-run / "How to use" window: the hotkey, the main keys and the start-with-Windows switch.</summary>
internal partial class WelcomeWindow : Window
{
    public WelcomeWindow(Theme theme, string hotkey)
    {
        InitializeComponent();
        theme.ApplyTo(Resources);
        SourceInitialized += (_, _) =>
        {
            int dark = theme.IsDark ? 1 : 0;
            Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4);
        };

        var frames = BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/app.ico"),
            BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
        Logo.Source = frames.FirstOrDefault(f => f.PixelWidth == 64) ?? frames[^1];
        Icon = frames.FirstOrDefault(f => f.PixelWidth == 32) ?? frames[0];
        Subtitle.Text = $"Fuzzy finder for File Explorer  ·  version {AppInfo.Version}";

        foreach (var key in hotkey.Split('+'))
        {
            HotkeyKeys.Children.Add(new Border
            {
                Style = (Style)Resources["KeyCap"],
                Child = new TextBlock { Text = key, Style = (Style)Resources["KeyText"] },
            });
        }

        StartupBox.IsChecked = Autostart.IsEnabled;
        StartupBox.Click += (_, _) =>
        {
            string? message = null;
            try { message = Autostart.Set(StartupBox.IsChecked == true); }
            catch (Exception ex) { message = ex.Message; }
            StartupBox.IsChecked = Autostart.IsEnabled;
            StatusText.Text = message ?? "";
            StatusText.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
        };

        SettingsLink.Click += (_, _) => AppInfo.OpenSettingsFile();
        NoticesLink.Click += (_, _) => AppInfo.OpenThirdPartyNotices();
        GotItButton.Click += (_, _) => Close();
        OpenExplorerButton.Click += (_, _) =>
        {
            // A real folder (not Home) so the hotkey has something to search right away.
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{home}\"") { UseShellExecute = true }); }
            catch { /* ignore */ }
            Close();
        };
    }

    /// <summary>Shows the window in front, even when called from the background (tray, second launch).</summary>
    public void ShowInFront()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Native.ForceForeground(new WindowInteropHelper(this).Handle);
    }
}
