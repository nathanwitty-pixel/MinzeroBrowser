using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Minzero;

/// Site icons, kept on disk by host so a restored tab has its icon before
/// it has loaded, without asking anyone else for it.
public static class Favicons
{
    static readonly Dictionary<string, ImageSource?> Memory = new();

    static string FileFor(string host) => Path.Combine(Paths.Favicons, string.Concat(host.Split(Path.GetInvalidFileNameChars())) + ".png");

    public static ImageSource? Load(string host)
    {
        if (string.IsNullOrEmpty(host)) return null;
        if (Memory.TryGetValue(host, out var cached)) return cached;
        ImageSource? img = null;
        var f = FileFor(host);
        if (File.Exists(f))
        {
            try { img = FromBytes(File.ReadAllBytes(f)); } catch { }
        }
        Memory[host] = img;
        return img;
    }

    public static ImageSource? Save(string host, byte[] png)
    {
        var img = FromBytes(png);
        if (img == null || string.IsNullOrEmpty(host)) return img;
        Memory[host] = img;
        try { File.WriteAllBytes(FileFor(host), png); } catch { }
        return img;
    }

    public static ImageSource? FromBytes(byte[] png)
    {
        if (png.Length == 0) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(png);
            bmp.DecodePixelWidth = 32;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    public static ImageSource? FromFile(string? path)
    {
        if (path == null || !File.Exists(path)) return null;
        try { return FromBytes(File.ReadAllBytes(path)); } catch { return null; }
    }
}
