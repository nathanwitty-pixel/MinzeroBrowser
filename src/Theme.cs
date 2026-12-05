using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Minzero;

/// Every colour is a light/dark pair here; nothing else knows which mode it is in.
public static class Theme
{
    public static bool Dark { get; private set; }

    public static bool SystemDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    public static Color Parse(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return Color.FromRgb(0x7c, 0x5c, 0xff); }
    }

    public static Brush BrushOf(string hex)
    {
        var b = new SolidColorBrush(Parse(hex));
        b.Freeze();
        return b;
    }

    static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// Sets a colour; one already on screen glides to the new value.
    static void Put(string key, Color c)
    {
        if (Application.Current.Resources[key] is SolidColorBrush { IsFrozen: false } live)
        {
            Motion.Glide(live, c);
            return;
        }
        Application.Current.Resources[key] = new SolidColorBrush(c);
    }

    /// Sets the frame's colours for the mode and the current space's tint.
    public static void Apply(string mode, string spaceColor)
    {
        Dark = mode == "Dark" || (mode == "System" && SystemDark());
        var tint = Parse(spaceColor);
        if (Dark)
        {
            var baseC = Color.FromRgb(0x18, 0x18, 0x1c);
            Put("Side", Mix(baseC, tint, 0.16));
            Put("Bg", Mix(baseC, tint, 0.10));
            Put("Text", Color.FromRgb(0xec, 0xec, 0xf1));
            Put("Muted", Color.FromRgb(0x9a, 0x9a, 0xa8));
            Put("Hover", Color.FromArgb(0x16, 0xff, 0xff, 0xff));
            Put("Selected", Color.FromArgb(0x26, 0xff, 0xff, 0xff));
            Put("Border", Color.FromArgb(0x22, 0xff, 0xff, 0xff));
            Put("Field", Color.FromArgb(0x14, 0xff, 0xff, 0xff));
            Put("Popup", Color.FromRgb(0x24, 0x24, 0x2a));
            Put("PopupBorder", Color.FromRgb(0x3a, 0x3a, 0x44));
        }
        else
        {
            var baseC = Color.FromRgb(0xf2, 0xf2, 0xf5);
            Put("Side", Mix(baseC, tint, 0.12));
            Put("Bg", Mix(baseC, tint, 0.07));
            Put("Text", Color.FromRgb(0x1d, 0x1d, 0x22));
            Put("Muted", Color.FromRgb(0x6b, 0x6b, 0x78));
            Put("Hover", Color.FromArgb(0x10, 0x00, 0x00, 0x00));
            Put("Selected", Color.FromArgb(0xd0, 0xff, 0xff, 0xff));
            Put("Border", Color.FromArgb(0x18, 0x00, 0x00, 0x00));
            Put("Field", Color.FromArgb(0x0c, 0x00, 0x00, 0x00));
            Put("Popup", Color.FromRgb(0xfb, 0xfb, 0xfc));
            Put("PopupBorder", Color.FromRgb(0xd8, 0xd8, 0xe0));
        }
        Put("Accent", tint);
    }
}
