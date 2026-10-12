using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FuzzyExplore.Interop;

namespace FuzzyExplore.Shell;

/// <summary>Real shell icons, cached per file extension (no disk access needed).</summary>
internal static class IconCache
{
    private static readonly Dictionary<string, ImageSource?> s_cache = new(StringComparer.OrdinalIgnoreCase);
    private const string FolderKey = "<folder>";

    public static ImageSource? Get(ReadOnlySpan<char> name, bool isDirectory)
    {
        string key;
        if (isDirectory) key = FolderKey;
        else
        {
            int dot = name.LastIndexOf('.');
            key = dot > 0 ? name[dot..].ToString() : "";
        }

        if (s_cache.TryGetValue(key, out var icon)) return icon;
        icon = Load(key, isDirectory);
        s_cache[key] = icon;
        return icon;
    }

    private static ImageSource? Load(string ext, bool isDirectory)
    {
        var info = new Native.SHFILEINFOW();
        string probe = isDirectory ? "folder" : "file" + ext;
        uint attrs = isDirectory ? Native.FILE_ATTRIBUTE_DIRECTORY : Native.FILE_ATTRIBUTE_NORMAL;
        Native.SHGetFileInfoW(probe, attrs, ref info, (uint)Marshal.SizeOf<Native.SHFILEINFOW>(),
            Native.SHGFI_ICON | Native.SHGFI_SMALLICON | Native.SHGFI_USEFILEATTRIBUTES);
        if (info.hIcon == IntPtr.Zero) return null;
        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            Native.DestroyIcon(info.hIcon);
        }
    }
}
