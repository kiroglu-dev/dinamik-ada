using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DinamikAda.Core;

/// <summary>Bir MCP sunucusunda takvim veren aracı tanır ve sonucunu etkinliklere çevirir.</summary>
public static partial class McpCalendar
{
    public const int PageSize = 200;
    private static readonly string[] KindNames = ["kind", "type", "collection", "resource", "entity", "table"];
    private static readonly string[] EventNames = ["event", "events", "calendar", "etkinlik", "takvim"];
    private static readonly string[] LimitNames = ["limit", "pageSize", "page_size", "maxResults", "max_results"];
    private static readonly string[] ListNames = ["records", "events", "items", "data", "results", "etkinlikler"];
    private static readonly string[] StartNames = ["start", "startsAt", "starts_at", "startAt", "start_at", "startTime", "start_time", "startDate", "start_date", "date", "tarih"];
    private static readonly string[] EndNames = ["end", "endsAt", "ends_at", "endAt", "end_at", "endTime", "end_time", "endDate", "end_date"];
    private static readonly string[] TimeFormats = ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss", "H.mm", "HH.mm"];

    /// <summary>
    /// Araç takvim okuyabiliyorsa onu çağıracak girdiler, yoksa null. Ya türlerinden biri "event" olan genel bir
    /// listeleme aracıdır ya da adı takvimi anlatır. Doldurulamayan zorunlu girdisi varsa kullanılmaz.
    /// </summary>
    public static JsonObject? Arguments(string tool, JsonObject? schema)
    {
        var fields = schema?["properties"] as JsonObject ?? [];
        var input = new JsonObject();
        foreach (var name in KindNames)
        {
            var kind = (fields[name]?["enum"] as JsonArray ?? []).Select(Text).FirstOrDefault(v => EventNames.Contains(v, StringComparer.OrdinalIgnoreCase));
            if (kind is null) continue;
            input[name] = kind;
            break;
        }

        if (input.Count == 0 && !EventTool().IsMatch(tool)) return null;
        if (LimitNames.FirstOrDefault(n => fields[n] is JsonObject) is { } limit)
        {
            input[limit] = fields[limit]!["maximum"] is JsonValue max && max.TryGetValue(out double most) ? (int)Math.Clamp(most, 1, PageSize) : PageSize;
            if (fields["offset"] is JsonObject) input["offset"] = 0;
        }

        return (schema?["required"] as JsonArray ?? []).All(r => Text(r) is { } name && input.ContainsKey(name)) ? input : null;
    }

    /// <summary>Sonraki sayfanın girdileri; gelen kayıt sayısı sayfayı doldurmuyorsa başka sayfa yoktur.</summary>
    public static JsonObject? NextPage(JsonObject input, int rows)
    {
        if (input["offset"] is not JsonValue offset || LimitNames.FirstOrDefault(input.ContainsKey) is not { } limit || rows < (int)input[limit]!) return null;
        var next = (JsonObject)input.DeepClone();
        next["offset"] = (int)offset + rows;
        return next;
    }

    /// <summary>Sonuç takvime benzemiyorsa Events null olur. Rows, süzülmeden önceki kayıt sayısıdır.</summary>
    public static (List<CalendarEvent>? Events, int Rows) Read(string text, DateTime from, DateTime to)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(text); }
        catch (JsonException) { return (null, 0); }

        var list = root as JsonArray ?? (root is JsonObject map
            ? ListNames.Select(n => map[n]).OfType<JsonArray>().FirstOrDefault() ?? map.Select(p => p.Value).OfType<JsonArray>().FirstOrDefault()
            : null);
        if (list is null) return (null, 0);
        var found = new List<CalendarEvent>();
        var known = list.Count == 0;
        foreach (var row in list.OfType<JsonObject>())
        {
            if (Event(row) is not { } e) continue;
            known = true;
            if (!Cancelled(row) && e.Start < to && (e.End > from || e.Start >= from)) found.Add(e);
        }

        return (known ? found : null, list.Count);
    }

    private static CalendarEvent? Event(JsonObject row)
    {
        if (StartNames.Select(n => Moment(row[n])).FirstOrDefault(m => m is not null) is not { } start) return null;
        var title = First(row, "title", "summary", "name", "subject", "baslik");
        var place = First(row, "location", "place", "client");
        if (start.DayOnly && Clock(row, "time", "startTime", "start_time", "start", "saat") is { } clock) start = (start.At + clock, false);

        DateTime end;
        if (EndNames.Select(n => Moment(row[n])).FirstOrDefault(m => m is not null) is { } given)
            end = given.At;
        else if (!start.DayOnly && (Clock(row, "endTime", "end_time", "end") ?? RangeEnd(start.At, title) ?? RangeEnd(start.At, First(row, "notes", "description"))) is { } close)
            end = start.At.Date + close is var sameDay && sameDay > start.At ? sameDay : sameDay.AddDays(1); // Gece yarısını geçen vardiya.
        else
            end = start.At;

        if (start.DayOnly && end <= start.At) end = start.At.AddDays(1);
        return new CalendarEvent(title, start.At, end < start.At ? start.At : end, start.DayOnly, place);
    }

    /// <summary>"2027-01-05", tam tarih-saat veya Google'ın {dateTime, date} biçimi. Saat dilimi varsa yerel saate çevrilir.</summary>
    private static (DateTime At, bool DayOnly)? Moment(JsonNode? node)
    {
        if (node is JsonObject both) node = both["dateTime"] ?? both["date"];
        if (Text(node) is not { Length: >= 10 } text || !IsoDate().IsMatch(text)) return null;
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? (DateTime.SpecifyKind(at, DateTimeKind.Unspecified), text.Length == 10)
            : null;
    }

    private static TimeSpan? Clock(JsonObject row, params string[] names)
    {
        foreach (var name in names)
            if (TimeOnly.TryParseExact(Text(row[name])?.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return time.ToTimeSpan();
        return null;
    }

    /// <summary>Bitişi ayrı alanda olmayan kayıtlarda metindeki "08.00 - 16.00" aralığı; başlangıcı tutmuyorsa sayılmaz.</summary>
    private static TimeSpan? RangeEnd(DateTime start, string text)
    {
        foreach (Match m in Range().Matches(text))
        {
            int Part(int i) => int.Parse(m.Groups[i].ValueSpan, CultureInfo.InvariantCulture);
            if (Part(1) == start.Hour && Part(2) == start.Minute) return new TimeSpan(Part(3) % 24, Part(4), 0);
        }

        return null;
    }

    private static bool Cancelled(JsonObject row)
    {
        var status = First(row, "status", "durum");
        return status.StartsWith("İptal", StringComparison.Ordinal) || status.StartsWith("iptal", StringComparison.OrdinalIgnoreCase)
            || status.StartsWith("cancel", StringComparison.OrdinalIgnoreCase);
    }

    private static string First(JsonObject row, params string[] names) =>
        names.Select(n => Text(row[n])?.ReplaceLineEndings(" ").Trim()).FirstOrDefault(t => !string.IsNullOrEmpty(t)) ?? "";

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    [GeneratedRegex(@"(^|[_\-.])(events?|etkinlik(ler)?|takvim|calendar_events?)$|^(get|read|show)[_\-.]calendar$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EventTool();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}($|[T ])", RegexOptions.CultureInvariant)]
    private static partial Regex IsoDate();

    [GeneratedRegex(@"(?<!\d)([01]?\d|2[0-3])[.:]([0-5]\d)\s*[-–—]\s*([01]?\d|2[0-4])[.:]([0-5]\d)(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex Range();
}
