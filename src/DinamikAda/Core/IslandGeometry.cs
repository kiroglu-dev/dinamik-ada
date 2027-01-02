using System.Windows;
using System.Windows.Media;

namespace DinamikAda.Core;

/// <param name="Flare">Ekran kenarına yapışık modlarda üst köşelerin dışa kıvrımı.</param>
public readonly record struct ShapeMetrics(
    double Width, double Height, double TopRadius, double BottomRadius, double Flare, double Top);

public enum IslandState { Idle, Compact, Hud, Expanded }

public static class IslandGeometry
{
    /// <summary>Seçilen tasarım moduna göre adanın biçimi.</summary>
    public static ShapeMetrics Metrics(IslandMode mode, IslandState state, double width, double height, double gap, double roundness, double flare = 1)
    {
        var open = state == IslandState.Expanded;
        var half = height / 2;
        switch (mode)
        {
            case IslandMode.Notch:
                return new(width, height, 0, Math.Min(half, (open ? 28 : 12) * roundness), (open ? 12 : 7) * roundness * flare, 0);
            case IslandMode.Drop:
                return new(width, height, 0, Math.Min(half, (open ? 42 : 18) * roundness), (open ? 30 : 18) * roundness * flare, 0);
            case IslandMode.Card:
                var card = Math.Min(half, (open ? 18 : 8) * roundness);
                return new(width, height, card, card, 0, gap);
            case IslandMode.Line when state == IslandState.Idle:
                return new(Math.Max(64, width * 0.75), 5, 2.5, 2.5, 0, Math.Min(gap, 4));
            default:
                var r = open ? Math.Min(half, 36 * Math.Clamp(roundness, 0.6, 1.3)) : half;
                return new(width, height, r, r, 0, gap);
        }
    }

    public static Geometry Build(double centerX, ShapeMetrics m)
    {
        var w = Math.Max(1, m.Width);
        var h = Math.Max(1, m.Height);
        var limit = Math.Min(w, h) / 2;
        var bottom = Math.Clamp(m.BottomRadius, 0, limit);
        var top = Math.Clamp(m.TopRadius, 0, limit);
        var flare = Math.Clamp(m.Flare, 0, Math.Max(0, h - bottom));
        double l = centerX - w / 2, r = centerX + w / 2, t = m.Top, b = m.Top + h;

        var (be, bk) = Smooth(bottom, limit);
        var (te, tk) = Smooth(top, limit);

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            if (flare > 0.01)
            {
                g.BeginFigure(new Point(l - flare, t), true, true);
                g.BezierTo(new Point(l - flare * 0.4, t), new Point(l, t + flare * 0.4), new Point(l, t + flare), true, true);
            }
            else
            {
                g.BeginFigure(new Point(l + te, t), true, true);
                g.BezierTo(new Point(l + te - tk, t), new Point(l, t + te - tk), new Point(l, t + te), true, true);
            }

            g.LineTo(new Point(l, b - be), true, true);
            g.BezierTo(new Point(l, b - be + bk), new Point(l + be - bk, b), new Point(l + be, b), true, true);
            g.LineTo(new Point(r - be, b), true, true);
            g.BezierTo(new Point(r - be + bk, b), new Point(r, b - be + bk), new Point(r, b - be), true, true);

            if (flare > 0.01)
            {
                g.LineTo(new Point(r, t + flare), true, true);
                g.BezierTo(new Point(r, t + flare * 0.4), new Point(r + flare * 0.4, t), new Point(r + flare, t), true, true);
            }
            else
            {
                g.LineTo(new Point(r, t + te), true, true);
                g.BezierTo(new Point(r, t + te - tk), new Point(r - te + tk, t), new Point(r - te, t), true, true);
            }
        }

        geometry.Freeze();
        return geometry;
    }

    /// <summary>
    /// Apple tarzı yumuşak köşe: yer varsa eğri daireden biraz uzun başlar, tam kapsülde daireye döner.
    /// </summary>
    private static (double Extent, double Handle) Smooth(double radius, double limit)
    {
        if (radius <= 0) return (0, 0);
        var extent = Math.Min(radius * 1.28, limit);
        var s = (extent / radius - 1) / 0.28;
        return (extent, extent * (0.5523 + 0.12 * s));
    }
}
