using System.Globalization;

namespace DinamikAda.Core;

public sealed record CalendarEvent(string Title, DateTime Start, DateTime End, bool AllDay, string Location);

/// <summary>
/// iCalendar (.ics) okuyucu. Google, Outlook ve iCloud'un verdiği bağlantıların yaygın kısmını destekler:
/// tek seferlik ve günlük/haftalık/aylık/yıllık tekrar eden etkinlikler, istisnalar ve taşınan tekrarlar.
/// </summary>
public static class IcsCalendar
{
    private const int MaxSteps = 20_000;

    private sealed class Raw
    {
        public string Uid = "", Title = "", Location = "";
        public DateTime Start;
        public DateTime? End;
        public TimeSpan? Duration;
        public bool AllDay, Cancelled;
        public Dictionary<string, string>? Rule;
        public readonly HashSet<DateTime> Excluded = [];
        public DateTime? RecurrenceId;
        public TimeSpan Length => Duration ?? (End is { } e && e > Start ? e - Start : AllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero);
    }

    public static List<CalendarEvent> Read(string ics, DateTime from, DateTime to)
    {
        var raws = Parse(ics);

        // Taşınan tek bir tekrar, serideki eski yerinden çıkarılmalı.
        foreach (var moved in raws.Where(r => r.RecurrenceId is not null))
            foreach (var series in raws.Where(r => r.Rule is not null && r.Uid == moved.Uid))
                series.Excluded.Add(moved.RecurrenceId!.Value);

        var result = new List<CalendarEvent>();
        foreach (var raw in raws.Where(r => !r.Cancelled))
        {
            foreach (var start in Occurrences(raw, to))
            {
                var end = start + raw.Length;
                if (start < to && (end > from || start >= from))
                    result.Add(new CalendarEvent(raw.Title, start, end, raw.AllDay, raw.Location));
            }
        }

        return [.. result.OrderBy(e => e.Start).ThenByDescending(e => e.AllDay)];
    }

    private static IEnumerable<DateTime> Occurrences(Raw raw, DateTime to)
    {
        if (raw.Rule is null)
        {
            yield return raw.Start;
            yield break;
        }

        var frequency = raw.Rule.GetValueOrDefault("FREQ", "");
        var interval = int.TryParse(raw.Rule.GetValueOrDefault("INTERVAL"), out var i) && i > 0 ? i : 1;
        var count = int.TryParse(raw.Rule.GetValueOrDefault("COUNT"), out var c) ? c : int.MaxValue;
        var until = raw.Rule.TryGetValue("UNTIL", out var u) && TryDate(u, null, out var ud, out var dateOnly)
            ? dateOnly ? ud.AddDays(1).AddTicks(-1) : ud
            : DateTime.MaxValue;
        var days = frequency == "WEEKLY" ? WeekDays(raw.Rule.GetValueOrDefault("BYDAY")) : [];

        var produced = 0;
        for (var step = 0; step < MaxSteps; step++)
        {
            foreach (var at in Step(raw.Start, frequency, interval, step, days))
            {
                if (at is not { } start || start < raw.Start) continue;
                if (start > until || start >= to || produced >= count) yield break;
                produced++;
                if (!raw.Excluded.Contains(start)) yield return start;
            }

            if (frequency is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY")) yield break;
        }
    }

    private static IEnumerable<DateTime?> Step(DateTime start, string frequency, int interval, int step, List<DayOfWeek> days)
    {
        long n = (long)step * interval;
        switch (frequency)
        {
            case "DAILY":
                yield return start.AddDays(n);
                break;
            case "WEEKLY" when days.Count > 0:
                var monday = start.Date.AddDays(-(((int)start.DayOfWeek + 6) % 7)).AddDays(7 * n);
                foreach (var day in days.OrderBy(d => ((int)d + 6) % 7))
                    yield return monday.AddDays(((int)day + 6) % 7) + start.TimeOfDay;
                break;
            case "WEEKLY":
                yield return start.AddDays(7 * n);
                break;
            case "MONTHLY":
                // Ayın 31'i gibi olmayan günler atlanır.
                var month = start.AddMonths((int)n);
                yield return month.Day == start.Day ? month : null;
                break;
            case "YEARLY":
                var year = start.AddYears((int)n);
                yield return year.Day == start.Day ? year : null;
                break;
            default:
                yield return start;
                break;
        }
    }

    private static List<DayOfWeek> WeekDays(string? value)
    {
        var result = new List<DayOfWeek>();
        foreach (var part in (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            DayOfWeek? day = part[Math.Max(0, part.Length - 2)..] switch
            {
                "MO" => DayOfWeek.Monday, "TU" => DayOfWeek.Tuesday, "WE" => DayOfWeek.Wednesday,
                "TH" => DayOfWeek.Thursday, "FR" => DayOfWeek.Friday, "SA" => DayOfWeek.Saturday,
                "SU" => DayOfWeek.Sunday, _ => null,
            };
            if (day is { } d) result.Add(d);
        }

        return result;
    }

    private static List<Raw> Parse(string ics)
    {
        var result = new List<Raw>();
        Raw? current = null;
        var nested = 0;
        foreach (var line in Unfold(ics))
        {
            var colon = ValueSeparator(line);
            if (colon < 0) continue;
            var head = line[..colon].Split(';');
            var name = head[0].ToUpperInvariant();
            var value = line[(colon + 1)..];

            if (name == "BEGIN")
            {
                if (value == "VEVENT") (current, nested) = (new Raw(), 0);
                else if (current is not null) nested++;
                continue;
            }

            if (name == "END")
            {
                if (value == "VEVENT")
                {
                    if (current is not null && current.Start != default) result.Add(current);
                    current = null;
                }
                else if (nested > 0) nested--;
                continue;
            }

            if (current is null || nested > 0) continue; // VALARM gibi iç bloklar

            var zone = head.Skip(1).FirstOrDefault(p => p.StartsWith("TZID=", StringComparison.OrdinalIgnoreCase))?[5..].Trim('"');
            switch (name)
            {
                case "UID": current.Uid = value; break;
                case "SUMMARY": current.Title = Unescape(value); break;
                case "LOCATION": current.Location = Unescape(value); break;
                case "STATUS": current.Cancelled = value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
                case "DTSTART" when TryDate(value, zone, out var start, out var allDay):
                    (current.Start, current.AllDay) = (start, allDay);
                    break;
                case "DTEND" when TryDate(value, zone, out var end, out _): current.End = end; break;
                case "DURATION": current.Duration = ParseDuration(value); break;
                case "RECURRENCE-ID" when TryDate(value, zone, out var id, out _): current.RecurrenceId = id; break;
                case "EXDATE":
                    foreach (var part in value.Split(','))
                        if (TryDate(part, zone, out var ex, out _)) current.Excluded.Add(ex);
                    break;
                case "RRULE":
                    current.Rule = value.ToUpperInvariant().Split(';')
                        .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                        .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[1]);
                    break;
            }
        }

        return result;
    }

    private static TimeSpan? ParseDuration(string value)
    {
        try { return System.Xml.XmlConvert.ToTimeSpan(value); }
        catch (FormatException)
        {
            // "P2W" XML biçiminde yok ama takvimlerde geçerli.
            return value.StartsWith('P') && value.EndsWith('W') && int.TryParse(value[1..^1], out var weeks)
                ? TimeSpan.FromDays(7 * weeks) : null;
        }
    }

    private static int ValueSeparator(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted) return i;
        }

        return -1;
    }

    private static IEnumerable<string> Unfold(string ics)
    {
        string? pending = null;
        foreach (var raw in ics.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length > 0 && line[0] is ' ' or '\t')
            {
                pending += line[1..];
                continue;
            }

            if (pending is not null) yield return pending;
            pending = line;
        }

        if (pending is not null) yield return pending;
    }

    private static bool TryDate(string value, string? zone, out DateTime local, out bool dateOnly)
    {
        dateOnly = value.Length == 8;
        if (dateOnly)
            return DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out local);

        var utc = value.EndsWith('Z');
        if (!DateTime.TryParseExact(value.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out local))
            return false;

        if (utc)
        {
            local = DateTime.SpecifyKind(local, DateTimeKind.Utc).ToLocalTime();
        }
        else if (zone is not null && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var tz) && !tz.IsInvalidTime(local))
        {
            local = TimeZoneInfo.ConvertTime(local, tz, TimeZoneInfo.Local);
        }

        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return true;
    }

    private static string Unescape(string value) =>
        value.Replace("\\n", " ").Replace("\\N", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\").Trim();
}
