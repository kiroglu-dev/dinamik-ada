using System.Globalization;
using System.Text.Json;
using System.Windows;

namespace DinamikAda.Core;

public enum WidgetKind { Clock, Month, Agenda, Weather, Battery, Media, System, Photo }

public enum WidgetSize { Small, Medium, Large }

/// <summary>Masaüstündeki bir widget. Sütun sağdan sayılır: Windows'un masaüstü simgeleri solda durur.</summary>
public sealed class DesktopWidget
{
    public WidgetKind Kind { get; set; }
    public WidgetSize Size { get; set; }
    public int Column { get; set; }
    public int Row { get; set; }

    /// <summary>Yalnızca fotoğraf widget'ında: resmin yolu.</summary>
    public string Photo { get; set; } = "";

    public static (int Width, int Height) Cells(WidgetSize size) => size switch { WidgetSize.Small => (1, 1), WidgetSize.Medium => (2, 1), _ => (2, 2) };

    public static WidgetSize[] Sizes(WidgetKind kind) => kind switch
    {
        WidgetKind.Month => [WidgetSize.Small, WidgetSize.Large],
        WidgetKind.Agenda => [WidgetSize.Medium, WidgetSize.Large],
        WidgetKind.Weather => [WidgetSize.Small, WidgetSize.Medium],
        WidgetKind.Media or WidgetKind.System => [WidgetSize.Medium],
        WidgetKind.Photo => [WidgetSize.Small, WidgetSize.Medium, WidgetSize.Large],
        _ => [WidgetSize.Small],
    };

    public static List<DesktopWidget> Defaults() =>
    [
        new() { Kind = WidgetKind.Clock },
        new() { Kind = WidgetKind.Month, Column = 1 },
        new() { Kind = WidgetKind.Media, Size = WidgetSize.Medium, Row = 1 },
        new() { Kind = WidgetKind.System, Size = WidgetSize.Medium, Row = 2 },
    ];
}

/// <summary>Widget'ların oturduğu görünmez ızgara. Menü çubuğu, Dock ve görev çubuğu dışında kalan alanı böler.</summary>
public sealed class WidgetGrid(double width, double height)
{
    public const double Unit = 158, Gap = 14, Margin = 16;
    private const double Step = Unit + Gap;

    public readonly record struct Spot(int Column, int Row, int Width, int Height)
    {
        public bool Overlaps(Spot other) => Column < other.Column + other.Width && other.Column < Column + Width && Row < other.Row + other.Height && other.Row < Row + Height;
    }

    public int Columns { get; } = Math.Max(0, (int)((width - Margin * 2 + Gap) / Step));
    public int Rows { get; } = Math.Max(0, (int)((height - Margin * 2 + Gap) / Step));

    public static Size SizeOf(int columns, int rows) => new(columns * Step - Gap, rows * Step - Gap);

    public Rect Bounds(Spot spot)
    {
        var size = SizeOf(spot.Width, spot.Height);
        return new Rect(new Point(width - Margin - spot.Column * Step - size.Width, Margin + spot.Row * Step), size);
    }

    public static Spot Of(DesktopWidget widget)
    {
        var (w, h) = DesktopWidget.Cells(widget.Size);
        return new Spot(widget.Column, widget.Row, w, h);
    }

    private bool IsFree(Spot spot, IReadOnlyCollection<Spot> taken) =>
        spot.Column >= 0 && spot.Row >= 0 && spot.Column + spot.Width <= Columns && spot.Row + spot.Height <= Rows && !taken.Any(spot.Overlaps);

    private IEnumerable<Spot> Free(int w, int h, IReadOnlyCollection<Spot> taken) =>
        from column in Enumerable.Range(0, Columns)
        from row in Enumerable.Range(0, Rows)
        let spot = new Spot(column, row, w, h)
        where IsFree(spot, taken)
        select spot;

    /// <summary>Sağ üstten başlayarak ilk boş yer. Yer yoksa null.</summary>
    public Spot? First(int w, int h, IReadOnlyCollection<Spot> taken) => Free(w, h, taken).Select(s => (Spot?)s).FirstOrDefault();

    /// <summary>Bırakılan yere en yakın boş yer.</summary>
    public Spot? Nearest(Point corner, int w, int h, IReadOnlyCollection<Spot> taken) =>
        Free(w, h, taken).Select(s => (Spot?)s).MinBy(s => (Bounds(s!.Value).TopLeft - corner).LengthSquared);

    /// <summary>Her widget'a yer verir. Ekran küçüldüyse taşanlar boş yere kayar, hiç yer yoksa null olur. Kayıtlı yerler değişmez.</summary>
    public Spot?[] Arrange(IReadOnlyList<DesktopWidget> widgets)
    {
        var spots = new Spot?[widgets.Count];
        var taken = new List<Spot>();
        // Önce yerinde kalabilenler otursun ki taşınanlar onları itmesin.
        for (var i = 0; i < widgets.Count; i++)
        {
            if (Of(widgets[i]) is var spot && !IsFree(spot, taken)) continue;
            spots[i] = spot;
            taken.Add(spot);
        }

        for (var i = 0; i < widgets.Count; i++)
        {
            if (spots[i] is not null) continue;
            var (w, h) = DesktopWidget.Cells(widgets[i].Size);
            if (First(w, h, taken) is not { } spot) continue;
            spots[i] = spot;
            taken.Add(spot);
        }

        return spots;
    }
}

public enum Sky { Clear, Partly, Cloudy, Fog, Rain, Snow, Storm }

public sealed record WeatherHour(DateTime Time, double Temperature, Sky Sky, bool Day);

/// <summary>Open-Meteo yanıtından gereken kısım. Saatler şehrin kendi saatidir.</summary>
public sealed record WeatherReport(double Temperature, Sky Sky, bool Day, double High, double Low, IReadOnlyList<WeatherHour> Hours)
{
    public static WeatherReport Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var (current, hourly, daily) = (root.GetProperty("current"), root.GetProperty("hourly"), root.GetProperty("daily"));
        var now = Time(current.GetProperty("time"));
        var (times, temperatures, codes, days) = (hourly.GetProperty("time"), hourly.GetProperty("temperature_2m"), hourly.GetProperty("weather_code"), hourly.GetProperty("is_day"));
        var hours = new List<WeatherHour>();
        for (var i = 0; i < times.GetArrayLength() && hours.Count < 6; i++)
        {
            var time = Time(times[i]);
            if (time <= now || temperatures[i].ValueKind != JsonValueKind.Number || codes[i].ValueKind != JsonValueKind.Number) continue;
            hours.Add(new WeatherHour(time, temperatures[i].GetDouble(), SkyOf(codes[i].GetInt32()), days[i].GetInt32() == 1));
        }

        return new WeatherReport(current.GetProperty("temperature_2m").GetDouble(), SkyOf(current.GetProperty("weather_code").GetInt32()), current.GetProperty("is_day").GetInt32() == 1,
            daily.GetProperty("temperature_2m_max")[0].GetDouble(), daily.GetProperty("temperature_2m_min")[0].GetDouble(), hours);

        static DateTime Time(JsonElement e) => DateTime.Parse(e.GetString()!, CultureInfo.InvariantCulture);
    }

    /// <summary>Dünya Meteoroloji Örgütü'nün hava kodları.</summary>
    public static Sky SkyOf(int code) => code switch
    {
        0 or 1 => Sky.Clear,
        2 => Sky.Partly,
        3 => Sky.Cloudy,
        45 or 48 => Sky.Fog,
        >= 71 and <= 77 or 85 or 86 => Sky.Snow,
        >= 95 => Sky.Storm,
        >= 51 => Sky.Rain,
        _ => Sky.Cloudy,
    };

    public static string Name(Sky sky, bool day) => sky switch
    {
        Sky.Clear => day ? Loc.T("Güneşli", "Sunny") : Loc.T("Açık", "Clear"),
        Sky.Partly => Loc.T("Parçalı Bulutlu", "Partly Cloudy"),
        Sky.Cloudy => Loc.T("Bulutlu", "Cloudy"),
        Sky.Fog => Loc.T("Sisli", "Foggy"),
        Sky.Rain => Loc.T("Yağmurlu", "Rain"),
        Sky.Snow => Loc.T("Karlı", "Snow"),
        _ => Loc.T("Fırtınalı", "Storms"),
    };

    /// <summary>Derece simgesiyle. Sayılar santigrat gelir.</summary>
    public static string Degrees(double celsius, bool metric) => Math.Round(metric ? celsius : celsius * 9 / 5 + 32).ToString("0", CultureInfo.InvariantCulture).Replace("-0", "0") + "°";
}
