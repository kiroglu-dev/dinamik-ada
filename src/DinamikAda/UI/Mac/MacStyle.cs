using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace DinamikAda.UI.Mac;

/// <summary>macOS görünümündeki ortak renkler ve yazı.</summary>
internal static class MacStyle
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>Bilgisayarda Mac yazı tipi veya Inter kuruluysa o, yoksa Windows 11 yazı tipi. Uygulamayla yazı tipi dağıtılmaz.</summary>
    public static readonly FontFamily Font = new("SF Pro Text, SF Pro, Inter, Segoe UI Variable Text, Segoe UI");

    public static readonly Color Blue = Color.FromRgb(0x0A, 0x7A, 0xFF);

    /// <summary>Geliştirici araçları iki görünümü de çizebilsin diye elle verilebilir.</summary>
    internal static bool? ForceDark { get; set; }

    public static bool IsDark
    {
        get
        {
            if (ForceDark is { } forced) return forced;
            using var key = Registry.CurrentUser.OpenSubKey(Personalize);
            return key?.GetValue("AppsUseLightTheme") is 0;
        }
    }

    public static ResourceDictionary Resources(bool dark)
    {
        var resources = new ResourceDictionary();
        resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/DinamikAda;component/UI/Styles.xaml", UriKind.Relative) });
        var ink = dark ? Colors.White : Colors.Black;
        resources["Fg"] = Theme.Brush(WithAlpha(ink, dark ? 0xF2 : 0xDE));
        resources["FgDim"] = Theme.Brush(WithAlpha(ink, dark ? 0x8C : 0x80));
        resources["Surface"] = Theme.Brush(WithAlpha(ink, dark ? 0x1E : 0x12));
        resources["SurfaceHover"] = Theme.Brush(WithAlpha(ink, dark ? 0x30 : 0x1E));
        resources["Line"] = Theme.Brush(WithAlpha(ink, dark ? 0x28 : 0x1C));
        resources["Card"] = Theme.Brush(dark ? Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF));
        resources["Accent"] = Theme.Brush(Blue);
        resources["MediaTint"] = resources["Fg"];
        return resources;
    }

    public static Color WithAlpha(Color color, int alpha) => Color.FromArgb((byte)alpha, color.R, color.G, color.B);

    /// <summary>Buzlu camın üstüne binen renk.</summary>
    public static Brush Tint(bool dark) => Theme.Brush(dark ? Color.FromArgb(0xB4, 0x26, 0x26, 0x29) : Color.FromArgb(0xB4, 0xF6, 0xF6, 0xF8));

    public static Brush OuterLine(bool dark) => Theme.Brush(Color.FromArgb((byte)(dark ? 0x90 : 0x30), 0, 0, 0));

    public static Brush InnerLine(bool dark) => Theme.Brush(Color.FromArgb((byte)(dark ? 0x2C : 0x70), 0xFF, 0xFF, 0xFF));

    public static TextBlock Text(string text, double size = 13, FontWeight? weight = null, string brush = "Fg")
    {
        var block = new TextBlock
        {
            Text = text, FontFamily = Font, FontSize = size, FontWeight = weight ?? FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        TextOptions.SetTextFormattingMode(block, TextFormattingMode.Ideal);
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    /// <summary>Apple simgelerindeki sürekli eğrili kare (süper elips).</summary>
    public static Geometry Squircle(Rect box)
    {
        const double power = 5;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            const int steps = 96;
            var points = new List<Point>(steps);
            for (var i = 0; i < steps; i++)
            {
                var angle = i * 2 * Math.PI / steps;
                var (sin, cos) = Math.SinCos(angle);
                points.Add(new Point(
                    box.X + box.Width / 2 * (1 + Math.Sign(cos) * Math.Pow(Math.Abs(cos), 2 / power)),
                    box.Y + box.Height / 2 * (1 + Math.Sign(sin) * Math.Pow(Math.Abs(sin), 2 / power))));
            }

            g.BeginFigure(points[0], true, true);
            g.PolyLineTo(points.GetRange(1, points.Count - 1), true, true);
        }

        geometry.Freeze();
        return geometry;
    }
}

internal enum StatusGlyph { Logo, Battery, Wifi, Ethernet, NoNetwork, Search, Controls, Tray }

/// <summary>Menü çubuğundaki simgeler. Her ölçekte net kalması için çizgiyle çizilir.</summary>
internal sealed class StatusIcon : FrameworkElement
{
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(Brush),
        typeof(StatusIcon), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    private StatusGlyph _glyph;
    private double _value;
    private bool _flag;

    public StatusIcon(StatusGlyph glyph)
    {
        _glyph = glyph;
        Width = glyph switch { StatusGlyph.Battery => 27, StatusGlyph.Wifi or StatusGlyph.Logo or StatusGlyph.Ethernet => 18, StatusGlyph.Tray => 11, _ => 16 };
        Height = 16;
        VerticalAlignment = VerticalAlignment.Center;
        SetResourceReference(InkProperty, "Fg");
    }

    public StatusGlyph Glyph => _glyph;
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }

    /// <param name="value">Pil için 0..1, kablosuz ağ için çekim gücü (0-3).</param>
    /// <param name="flag">Şarj oluyor.</param>
    public void Set(StatusGlyph glyph, double value = 0, bool flag = false)
    {
        if ((_glyph, _value, _flag) == (glyph, value, flag)) return;
        (_glyph, _value, _flag) = (glyph, value, flag);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        switch (_glyph)
        {
            case StatusGlyph.Logo: Logo(dc); break;
            case StatusGlyph.Battery: Battery(dc); break;
            case StatusGlyph.Wifi or StatusGlyph.NoNetwork: Wifi(dc); break;
            case StatusGlyph.Ethernet: Ethernet(dc); break;
            case StatusGlyph.Search:
                dc.DrawEllipse(null, Pen(1.6), new Point(6.8, 6.8), 4.6, 4.6);
                dc.DrawLine(Pen(1.8, true), new Point(10.3, 10.3), new Point(14, 14));
                break;
            case StatusGlyph.Controls: Controls(dc); break;
            case StatusGlyph.Tray:
                dc.DrawLine(Pen(1.6, true), new Point(2, 6), new Point(5.5, 9.5));
                dc.DrawLine(Pen(1.6, true), new Point(5.5, 9.5), new Point(9, 6));
                break;
        }
    }

    /// <summary>Özgün logo: çentikli ekran.</summary>
    private void Logo(DrawingContext dc)
    {
        var screen = new RectangleGeometry(new Rect(1, 1.5, 16, 11.5), 2.8, 2.8);
        var notch = new CombinedGeometry(GeometryCombineMode.Union, new RectangleGeometry(new Rect(6, 3.6, 6, 2.4), 1.2, 1.2), new RectangleGeometry(new Rect(5, 14, 8, 1.5), 0.75, 0.75));
        dc.DrawGeometry(Ink, null, new CombinedGeometry(GeometryCombineMode.Exclude, screen, new RectangleGeometry(new Rect(6, 3.6, 6, 2.4), 1.2, 1.2)));
        dc.DrawGeometry(Ink, null, new CombinedGeometry(GeometryCombineMode.Exclude, notch, screen));
    }

    private void Battery(DrawingContext dc)
    {
        dc.PushOpacity(0.45);
        dc.DrawRoundedRectangle(null, Pen(1), new Rect(1, 2.5, 22, 11), 3.4, 3.4);
        dc.DrawGeometry(Ink, null, Geometry.Parse("M24.4,6 C25.9,6.5 25.9,9.5 24.4,10 Z"));
        dc.Pop();
        var fill = _flag ? Theme.Brush(IslandController.Green) : _value <= 0.2 ? Theme.Brush(IslandController.Red) : Ink;
        dc.DrawRoundedRectangle(fill, null, new Rect(2.8, 4.3, Math.Max(2, 18.4 * Math.Clamp(_value, 0, 1)), 7.4), 1.9, 1.9);
        if (_flag) dc.DrawGeometry(Ink, null, Geometry.Parse("M13.4,3 L8.4,8.7 L11.6,8.7 L10.6,13 L15.6,7.3 L12.4,7.3 Z"));
    }

    private void Wifi(DrawingContext dc)
    {
        var origin = new Point(9, 13.4);
        for (var i = 0; i < 3; i++)
        {
            var on = _glyph == StatusGlyph.Wifi && _value > i;
            dc.PushOpacity(on ? 1 : 0.3);
            if (i == 0) dc.DrawGeometry(Ink, null, Wedge(origin, 0, 3.6));
            else dc.DrawGeometry(Ink, null, Wedge(origin, i * 3.9 + 1.1, i * 3.9 + 3.3));
            dc.Pop();
        }

        if (_glyph == StatusGlyph.NoNetwork) dc.DrawLine(Pen(1.4, true), new Point(3.4, 2.4), new Point(14.6, 13.6));
    }

    private static Geometry Wedge(Point origin, double inner, double outer)
    {
        const double half = Math.PI / 4;
        Point At(double radius, double angle) => new(origin.X + radius * Math.Sin(angle), origin.Y - radius * Math.Cos(angle));
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(At(inner, -half), true, true);
            g.LineTo(At(outer, -half), true, true);
            g.ArcTo(At(outer, half), new Size(outer, outer), 0, false, SweepDirection.Clockwise, true, true);
            g.LineTo(At(inner, half), true, true);
            if (inner > 0) g.ArcTo(At(inner, -half), new Size(inner, inner), 0, false, SweepDirection.Counterclockwise, true, true);
        }

        geometry.Freeze();
        return geometry;
    }

    private void Ethernet(DrawingContext dc)
    {
        var pen = Pen(1.5, true);
        dc.DrawLine(pen, new Point(4.6, 4.6), new Point(1.6, 8));
        dc.DrawLine(pen, new Point(1.6, 8), new Point(4.6, 11.4));
        dc.DrawLine(pen, new Point(13.4, 4.6), new Point(16.4, 8));
        dc.DrawLine(pen, new Point(16.4, 8), new Point(13.4, 11.4));
        foreach (var x in new[] { 6, 9, 12 }) dc.DrawEllipse(Ink, null, new Point(x, 8), 0.95, 0.95);
    }

    private void Controls(DrawingContext dc)
    {
        dc.DrawRoundedRectangle(null, Pen(1.2), new Rect(1.1, 2.1, 13.8, 5), 2.5, 2.5);
        dc.DrawEllipse(Ink, null, new Point(3.8, 4.6), 1.7, 1.7);
        dc.DrawGeometry(Ink, null, new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(0.5, 8.6, 15, 6.2), 3.1, 3.1), new EllipseGeometry(new Point(12.3, 11.7), 1.9, 1.9)));
    }

    private Pen Pen(double thickness, bool round = false)
    {
        var cap = round ? PenLineCap.Round : PenLineCap.Flat;
        return new Pen(Ink, thickness) { StartLineCap = cap, EndLineCap = cap };
    }
}
