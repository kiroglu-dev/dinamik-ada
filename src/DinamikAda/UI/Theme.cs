using System.Windows;
using System.Windows.Media;
using DinamikAda.Core;
using Windows.UI.ViewManagement;

namespace DinamikAda.UI;

public static class Theme
{
    private static readonly UISettings System = new();

    /// <summary>Kaynaklardaki renkleri günceller, adanın dolgusunu ve kenarlığını döner.</summary>
    public static (Brush Fill, Pen? Outline) Apply(ResourceDictionary resources, Settings s, Color? album)
    {
        var accent = SystemAccent();
        var light = s.Theme == IslandTheme.Light;
        Set(resources, "Fg", light ? Color.FromRgb(0x14, 0x14, 0x18) : Colors.White);
        Set(resources, "FgDim", light ? Color.FromRgb(0x62, 0x62, 0x6B) : Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF));
        Set(resources, "Surface", light ? Color.FromArgb(0x12, 0, 0, 0) : Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
        Set(resources, "SurfaceHover", light ? Color.FromArgb(0x24, 0, 0, 0) : Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
        Set(resources, "Accent", light ? Mix(accent, Colors.Black, 0.15) : accent);
        var tint = album ?? (light ? Color.FromRgb(0x14, 0x14, 0x18) : Colors.White);
        Set(resources, "MediaTint", light ? Mix(tint, Colors.Black, 0.35) : tint);

        var fill = Fill(s, album);
        Pen? outline = null;
        // Menü çubuğundaki çentik, MacBook'taki gibi çizgisiz olmalı.
        if (s.Border && !(s.MacMenuBar && s.Mode == IslandMode.Notch))
        {
            var alpha = (byte)(s.Theme == IslandTheme.Glass ? 0x52 : 0x26);
            var brush = new SolidColorBrush(light ? Color.FromArgb(0x20, 0, 0, 0) : Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF));
            outline = new Pen(brush, 1);
            outline.Freeze();
        }

        return (fill, outline);
    }

    /// <summary>Adanın zemini. Üst bar "Ada rengi" seçiliyken aynısını kullanır.</summary>
    public static Brush Fill(Settings s, Color? album)
    {
        var accent = SystemAccent();
        Brush fill = s.Theme switch
        {
            IslandTheme.Graphite => Gradient(Color.FromRgb(0x30, 0x30, 0x35), Color.FromRgb(0x1B, 0x1B, 0x1F)),
            IslandTheme.Light => Gradient(Color.FromRgb(0xFD, 0xFD, 0xFF), Color.FromRgb(0xF0, 0xF0, 0xF4)),
            IslandTheme.Glass => Gradient(Color.FromArgb(0xC4, 0x3A, 0x3F, 0x4C), Color.FromArgb(0xB0, 0x14, 0x17, 0x1E)),
            IslandTheme.Accent => Gradient(Mix(accent, Colors.Black, 0.52), Mix(accent, Colors.Black, 0.74)),
            IslandTheme.Album when album is { } a => Gradient(Mix(a, Colors.Black, 0.62), Mix(a, Colors.Black, 0.82)),
            _ => new SolidColorBrush(Colors.Black),
        };
        fill.Opacity = s.Opacity;
        fill.Freeze();
        return fill;
    }

    public static Color SystemAccent()
    {
        try
        {
            var c = System.GetColorValue(UIColorType.AccentLight1);
            return Color.FromRgb(c.R, c.G, c.B);
        }
        catch (Exception)
        {
            return IslandController.Blue;
        }
    }

    public static SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static Color Mix(Color a, Color b, double amount) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * amount), (byte)(a.G + (b.G - a.G) * amount), (byte)(a.B + (b.B - a.B) * amount));

    private static void Set(ResourceDictionary resources, string key, Color color)
    {
        if (resources[key] is SolidColorBrush old && old.Color == color) return;
        resources[key] = Brush(color);
    }

    private static LinearGradientBrush Gradient(Color top, Color bottom) => new(top, bottom, 90);
}
