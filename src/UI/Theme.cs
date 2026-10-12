using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace FuzzyExplore.UI;

/// <summary>Colors derived from the Windows light/dark setting and the user's accent color.</summary>
internal sealed class Theme
{
    public required bool IsDark { get; init; }
    public required bool Acrylic { get; init; }
    public required SolidColorBrush Surface { get; init; }
    public required SolidColorBrush TextPrimary { get; init; }
    public required SolidColorBrush TextSecondary { get; init; }
    public required SolidColorBrush TextTertiary { get; init; }
    public required SolidColorBrush Divider { get; init; }
    public required SolidColorBrush Hover { get; init; }
    public required SolidColorBrush Selected { get; init; }
    public required SolidColorBrush Accent { get; init; }       // pill, progress, text selection
    public required SolidColorBrush AccentText { get; init; }   // match highlights
    public required SolidColorBrush KeyBackground { get; init; }
    public required SolidColorBrush KeyBorder { get; init; }
    public required SolidColorBrush ChipSelected { get; init; }
    public required SolidColorBrush Card { get; init; }        // opaque panels (welcome window)
    public required SolidColorBrush Stroke { get; init; }
    public required SolidColorBrush OnAccent { get; init; }    // text on an accent fill

    public string Signature => $"{IsDark}|{Acrylic}|{Accent.Color}";

    public static Theme Create(string preference, bool acrylic)
    {
        bool dark = preference switch
        {
            "dark" => true,
            "light" => false,
            _ => SystemUsesDarkTheme(),
        };
        acrylic &= Environment.OSVersion.Version.Build >= 22621; // system backdrops need Windows 11 22H2+

        var (accent, accentText) = ReadAccent(dark);

        if (dark)
        {
            return new Theme
            {
                IsDark = true,
                Acrylic = acrylic,
                Surface = Brush(acrylic ? Color.FromArgb(0xC8, 0x1F, 0x1F, 0x1F) : Color.FromRgb(0x20, 0x20, 0x20)),
                TextPrimary = Brush(Color.FromRgb(0xF2, 0xF2, 0xF2)),
                TextSecondary = Brush(Color.FromArgb(0xC2, 0xFF, 0xFF, 0xFF)),
                TextTertiary = Brush(Color.FromArgb(0x8A, 0xFF, 0xFF, 0xFF)),
                Divider = Brush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)),
                Hover = Brush(Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF)),
                Selected = Brush(Color.FromArgb(0x17, 0xFF, 0xFF, 0xFF)),
                Accent = Brush(accent),
                AccentText = Brush(accentText),
                KeyBackground = Brush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
                KeyBorder = Brush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)),
                ChipSelected = Brush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)),
                Card = Brush(Color.FromRgb(0x2B, 0x2B, 0x2B)),
                Stroke = Brush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),
                OnAccent = Brush(Colors.Black),
            };
        }

        return new Theme
        {
            IsDark = false,
            Acrylic = acrylic,
            Surface = Brush(acrylic ? Color.FromArgb(0xD9, 0xF7, 0xF7, 0xF7) : Color.FromRgb(0xF9, 0xF9, 0xF9)),
            TextPrimary = Brush(Color.FromRgb(0x1A, 0x1A, 0x1A)),
            TextSecondary = Brush(Color.FromArgb(0xB0, 0x00, 0x00, 0x00)),
            TextTertiary = Brush(Color.FromArgb(0x80, 0x00, 0x00, 0x00)),
            Divider = Brush(Color.FromArgb(0x14, 0x00, 0x00, 0x00)),
            Hover = Brush(Color.FromArgb(0x08, 0x00, 0x00, 0x00)),
            Selected = Brush(Color.FromArgb(0x0F, 0x00, 0x00, 0x00)),
            Accent = Brush(accent),
            AccentText = Brush(accentText),
            KeyBackground = Brush(Color.FromArgb(0x0A, 0x00, 0x00, 0x00)),
            KeyBorder = Brush(Color.FromArgb(0x17, 0x00, 0x00, 0x00)),
            ChipSelected = Brush(Color.FromArgb(0x10, 0x00, 0x00, 0x00)),
            Card = Brush(Colors.White),
            Stroke = Brush(Color.FromArgb(0x14, 0x00, 0x00, 0x00)),
            OnAccent = Brush(Colors.White),
        };
    }

    public void ApplyTo(ResourceDictionary resources)
    {
        resources["SurfaceBrush"] = Surface;
        resources["TextPrimaryBrush"] = TextPrimary;
        resources["TextSecondaryBrush"] = TextSecondary;
        resources["TextTertiaryBrush"] = TextTertiary;
        resources["DividerBrush"] = Divider;
        resources["AccentBrush"] = Accent;
        resources["AccentTextBrush"] = AccentText;
        resources["KeyBackgroundBrush"] = KeyBackground;
        resources["KeyBorderBrush"] = KeyBorder;
        resources["ChipSelectedBrush"] = ChipSelected;
        resources["CardBrush"] = Card;
        resources["StrokeBrush"] = Stroke;
        resources["OnAccentBrush"] = OnAccent;
    }

    private static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    /// <summary>Screenshots: ignore the user's accent and use Windows' default blue.</summary>
    public static bool UseDefaultAccent { get; set; }

    /// <summary>Reads the accent palette (8 RGBA swatches: Light3, Light2, Light1, Base, Dark1, Dark2, Dark3, -).</summary>
    private static (Color Accent, Color Text) ReadAccent(bool dark)
    {
        if (!UseDefaultAccent)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
                if (key?.GetValue("AccentPalette") is byte[] p && p.Length >= 28)
                {
                    Color At(int i) => Color.FromRgb(p[i * 4], p[i * 4 + 1], p[i * 4 + 2]);
                    return dark ? (At(1), At(0)) : (At(4), At(5));
                }
            }
            catch { /* fall back to Windows' default blue */ }
        }
        return dark
            ? (Color.FromRgb(0x60, 0xCD, 0xFF), Color.FromRgb(0x99, 0xEB, 0xFF))
            : (Color.FromRgb(0x00, 0x5F, 0xB8), Color.FromRgb(0x00, 0x3E, 0x92));
    }
}
