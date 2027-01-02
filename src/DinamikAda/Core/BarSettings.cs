using System.Globalization;

namespace DinamikAda.Core;

/// <summary>Üst barın zemini. Island: adanın rengi, bar ile çentik tek parça görünür.</summary>
public enum BarStyle { Clear, Glass, Black, Island }

public enum BarInk { Auto, White, Black }

/// <summary>Saydam ve buzlu cam zemine karışan renk. Auto: koyu duvar kâğıdında siyah, açıkta beyaz.</summary>
public enum BarTone { Auto, Dark, Light, Accent }

public enum ClockHours { Auto, H24, H12 }

/// <summary>Üst barın görünümü ve öğeleri.</summary>
public sealed class BarSettings
{
    public const double GlassTint = 0.22;

    public BarStyle Style { get; set; } = BarStyle.Clear;

    /// <summary>Saydam ve buzlu cam zeminin üstüne binen renk, 0 tamamen saydam.</summary>
    public double Tint { get; set; }
    public BarTone Tone { get; set; } = BarTone.Auto;
    public BarInk Ink { get; set; } = BarInk.Auto;
    public bool InkShadow { get; set; }
    public bool Line { get; set; }

    /// <summary>Öndeki pencere ekranı kaplayınca zemin siyah olsun mu?</summary>
    public bool BlackWhenMaximized { get; set; }
    public double Scale { get; set; } = 1;
    public bool AllDisplays { get; set; } = true;

    // Öğeler
    public bool Menus { get; set; } = true;
    public bool Battery { get; set; } = true;
    public bool Network { get; set; } = true;
    public bool Search { get; set; } = true;
    public bool Controls { get; set; } = true;
    public bool Tray { get; set; } = true;

    // Saat
    public bool Date { get; set; } = true;
    public bool Weekday { get; set; } = true;
    public bool Seconds { get; set; }
    public ClockHours Hours { get; set; } = ClockHours.Auto;

    public void Use(BarStyle style) => (Style, Tint) = (style, style == BarStyle.Glass ? GlassTint : 0);

    public BarStyle StyleFor(bool maximized) => maximized && BlackWhenMaximized ? BarStyle.Black : Style;

    public string Clock(DateTime now, CultureInfo culture, bool turkish)
    {
        var h24 = Hours == ClockHours.Auto ? turkish : Hours == ClockHours.H24;
        var time = (h24 ? "HH:mm" : "h:mm") + (Seconds ? ":ss" : "") + (h24 ? "" : " tt");
        var (date, weekday) = (Date ? turkish ? "d MMM" : "MMM d" : "", Weekday ? "ddd" : "");
        var day = (turkish ? date + " " + weekday : weekday + " " + date).Trim();
        return now.ToString(day.Length > 0 ? day + "  " + time : time, culture);
    }

    /// <summary>Arkadaki parlaklık (0-1) ve karışan rengin parlaklığına göre yazı beyaz mı olmalı?</summary>
    public bool WhiteInk(double wall, double tone) => wall * (1 - Tint) + tone * Tint < 0.62;

    public void Normalize()
    {
        if (!Enum.IsDefined(Style)) Style = BarStyle.Clear;
        if (!Enum.IsDefined(Ink)) Ink = BarInk.Auto;
        if (!Enum.IsDefined(Tone)) Tone = BarTone.Auto;
        if (!Enum.IsDefined(Hours)) Hours = ClockHours.Auto;
        Tint = double.IsFinite(Tint) ? Math.Clamp(Tint, 0, 1) : 0;
        Scale = double.IsFinite(Scale) ? Math.Clamp(Scale, 0.85, 1.25) : 1;
    }
}
