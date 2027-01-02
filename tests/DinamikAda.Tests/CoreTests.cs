using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.Tests;

public class SpringTests
{
    [Theory]
    [InlineData(1.0 / 30)]
    [InlineData(1.0 / 60)]
    [InlineData(1.0 / 240)]
    public void Reaches_target_at_any_frame_rate(double dt)
    {
        var spring = new Spring(34) { Target = 216, Response = 0.42, Damping = 0.74 };
        var time = 0.0;
        while (spring.Step(dt) && time < 5) time += dt;
        Assert.True(spring.IsSettled);
        Assert.Equal(216, spring.Value);
        Assert.InRange(time, 0.1, 1.5);
    }

    [Fact]
    public void Critically_damped_spring_does_not_overshoot()
    {
        var spring = new Spring(0) { Target = 100, Damping = 1 };
        var max = 0.0;
        while (spring.Step(1.0 / 60)) max = Math.Max(max, spring.Value);
        Assert.InRange(max, 0, 100.1);
    }

    [Fact]
    public void Long_pause_does_not_explode()
    {
        var spring = new Spring(0) { Target = 100 };
        spring.Step(3600);
        Assert.InRange(spring.Value, -50, 250);
    }
}

public class HudQueueTests
{
    private static readonly DateTime T0 = new(2027, 1, 1, 12, 0, 0);
    private static Hud Make(HudKind kind, string key) => new(kind, key, key) { Duration = TimeSpan.FromSeconds(2) };

    [Fact]
    public void Same_key_replaces_and_extends()
    {
        var q = new HudQueue();
        q.Push(Make(HudKind.Level, "volume"), T0);
        q.Push(Make(HudKind.Level, "volume") with { Level = 0.5 }, T0.AddSeconds(1.5));
        Assert.False(q.Tick(T0.AddSeconds(3)));
        Assert.Equal(0.5, q.Current!.Level);
        Assert.True(q.Tick(T0.AddSeconds(3.6)));
        Assert.Null(q.Current);
    }

    [Fact]
    public void Interrupted_notification_returns()
    {
        var q = new HudQueue();
        q.Push(Make(HudKind.Notification, "n1"), T0);
        q.Push(Make(HudKind.Level, "volume"), T0.AddSeconds(0.5));
        Assert.Equal("volume", q.Current!.Key);
        q.Tick(T0.AddSeconds(2.6));
        Assert.Equal("n1", q.Current!.Key);
    }

    [Fact]
    public void Notifications_wait_their_turn_and_stay_bounded()
    {
        var q = new HudQueue();
        for (var i = 0; i < 50; i++) q.Push(Make(HudKind.Notification, "n" + i), T0);
        Assert.Equal("n0", q.Current!.Key);
        Assert.Equal(5, q.PendingCount);
        q.Dismiss(T0);
        Assert.Equal("n45", q.Current!.Key);
    }

    [Fact]
    public void Track_info_never_interrupts_or_queues()
    {
        var q = new HudQueue();
        q.Push(Make(HudKind.Notification, "n"), T0);
        q.Push(Make(HudKind.Track, "t"), T0);
        Assert.Equal("n", q.Current!.Key);
        Assert.Equal(0, q.PendingCount);
    }
}

public class ActivityTests
{
    [Fact]
    public void Playing_media_leads_and_timer_moves_to_bubble()
    {
        Assert.Equal((ActivityKind.Media, ActivityKind.Timer), Activities.Resolve(true, true, TimeSpan.Zero, true));
        Assert.Equal((ActivityKind.Timer, ActivityKind.Media), Activities.Resolve(true, false, TimeSpan.FromSeconds(5), true));
    }

    [Fact]
    public void Paused_media_leaves_after_a_while()
    {
        Assert.Equal(ActivityKind.Media, Activities.Resolve(true, false, TimeSpan.FromSeconds(29), false).Primary);
        Assert.Equal(ActivityKind.None, Activities.Resolve(true, false, TimeSpan.FromSeconds(31), false).Primary);
    }
}

public class TimerEngineTests
{
    private DateTime _now = new(2027, 1, 1, 12, 0, 0);
    private TimerEngine Create() => new(() => _now);

    [Fact]
    public void Countdown_pauses_resumes_and_finishes_once()
    {
        var t = Create();
        var finished = 0;
        t.Finished += (_, _) => finished++;
        t.StartCountdown(TimeSpan.FromMinutes(1));
        _now = _now.AddSeconds(20);
        t.TogglePause();
        _now = _now.AddHours(1);
        Assert.Equal(TimeSpan.FromSeconds(40), t.Remaining);
        t.TogglePause();
        _now = _now.AddSeconds(39);
        t.Tick();
        Assert.Equal("0:01", t.Display);
        _now = _now.AddSeconds(1);
        t.Tick();
        t.Tick();
        Assert.Equal(1, finished);
        Assert.False(t.IsActive);
    }

    [Fact]
    public void Pomodoro_takes_a_long_break_after_four_rounds()
    {
        var t = Create();
        t.StartPomodoro();
        var phases = new List<PomodoroPhase>();
        for (var i = 0; i < 8; i++)
        {
            _now = _now.AddHours(1);
            t.Tick();
            phases.Add(t.Phase);
        }

        Assert.Equal(PomodoroPhase.LongBreak, phases[6]);
        Assert.Equal(1, phases.Count(p => p == PomodoroPhase.LongBreak));
        Assert.Equal(PomodoroPhase.Work, phases[7]);
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(59.2, "1:00")]
    [InlineData(3600, "1:00:00")]
    public void Formats_countdown(double seconds, string expected) =>
        Assert.Equal(expected, TimerEngine.Format(TimeSpan.FromSeconds(seconds), true));

    [Fact]
    public void Clock_moving_backwards_is_harmless()
    {
        var t = Create();
        t.StartCountdown(TimeSpan.FromMinutes(1));
        _now = _now.AddHours(-2);
        t.Tick();
        Assert.Equal(TimeSpan.FromMinutes(1), t.Remaining);
    }
}

public class SettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ada-test-" + Guid.NewGuid().ToString("N"));
    private string File1 => Path.Combine(_folder, "settings.json");

    public SettingsTests() => AppPaths.Root = _folder;

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void Round_trips_and_encrypts_calendar_link()
    {
        var store = new SettingsStore(File1);
        store.Update(s => { s.Mode = IslandMode.Notch; s.CalendarSource = "https://example.com/gizli.ics"; });
        Assert.DoesNotContain("gizli", File.ReadAllText(File1));
        var again = new SettingsStore(File1);
        again.Load();
        Assert.Equal(IslandMode.Notch, again.Current.Mode);
        Assert.Equal("https://example.com/gizli.ics", again.Current.CalendarSource);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ bozuk")]
    [InlineData("null")]
    [InlineData("{\"Mode\":\"YokBöyle\"}")]
    public void Broken_file_falls_back_to_defaults(string content)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(File1, content);
        var store = new SettingsStore(File1);
        store.Load();
        Assert.Equal(IslandMode.Island, store.Current.Mode);
    }

    [Fact]
    public void Out_of_range_values_are_clamped()
    {
        var s = new Settings { Scale = 99, IdleWidth = double.NaN, HoverDelayMs = -5, Theme = (IslandTheme)42, CalendarSecret = "çöp" }.Normalize();
        Assert.Equal(1.4, s.Scale);
        Assert.Equal(124, s.IdleWidth);
        Assert.Equal(0, s.HoverDelayMs);
        Assert.Equal(IslandTheme.Black, s.Theme);
        Assert.Equal("", s.CalendarSource);
    }
}

public class GeometryTests
{
    [Fact]
    public void Every_mode_and_state_stays_in_bounds()
    {
        foreach (var mode in Enum.GetValues<IslandMode>())
            foreach (var state in Enum.GetValues<IslandState>())
                foreach (var (w, h) in new[] { (1.0, 1.0), (124, 34), (250, 34), (520, 316) })
                {
                    var m = IslandGeometry.Metrics(mode, state, w, h, 8, 1.6, 1.5);
                    var b = IslandGeometry.Build(360, m).Bounds;
                    Assert.True(double.IsFinite(b.Width) && b.Width > 0, $"{mode} {state} {w}x{h}");
                    Assert.InRange(b.Width, m.Width - 0.1, m.Width + 2 * m.Flare + 0.1);
                    Assert.InRange(b.Bottom, 0, m.Top + m.Height + 0.1);
                }
    }

    [Fact]
    public void Attached_modes_touch_the_edge()
    {
        Assert.Equal(0, IslandGeometry.Metrics(IslandMode.Notch, IslandState.Idle, 124, 34, 8, 1).Top);
        Assert.Equal(8, IslandGeometry.Metrics(IslandMode.Island, IslandState.Idle, 124, 34, 8, 1).Top);
    }
}

public class ServiceLogicTests
{
    [Fact]
    public void Low_battery_warns_once_per_threshold()
    {
        var power = new PowerService();
        var warnings = new List<int>();
        var plugs = new List<bool>();
        power.LowBattery += warnings.Add;
        power.PlugChanged += plugs.Add;
        foreach (var p in new[] { 22, 21, 20, 19, 18, 10, 9 }) power.Apply(true, false, p);
        power.Apply(true, true, 9);
        Assert.Equal([20, 10], warnings);
        Assert.Equal([true], plugs);
    }

    [Fact]
    public void Media_position_advances_only_while_playing_and_stops_at_end()
    {
        var at = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var m = new MediaState("a", "b", "Spotify.exe", true) { Position = TimeSpan.FromSeconds(10), Duration = TimeSpan.FromSeconds(60), At = at };
        Assert.Equal(15, m.PositionAt(at.AddSeconds(5)).TotalSeconds);
        Assert.Equal(60, m.PositionAt(at.AddHours(1)).TotalSeconds);
        Assert.Equal(10, (m with { Playing = false }).PositionAt(at.AddSeconds(5)).TotalSeconds);
    }

    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "SpotifyMusic")]
    [InlineData("", "")]
    public void App_names_are_readable(string id, string expected) =>
        Assert.Equal(expected, new MediaState("t", "", id, true).AppName);

    [Fact]
    public void Dominant_color_prefers_vivid_and_stays_readable()
    {
        var pixels = new byte[400];
        for (var i = 0; i < 100; i++)
        {
            var vivid = i < 30;
            (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) = vivid ? ((byte)20, (byte)20, (byte)200, (byte)255) : ((byte)30, (byte)30, (byte)30, (byte)255);
        }

        var c = Images.Dominant(pixels);
        Assert.True(c.R > c.B + 80);
        Assert.True(Images.Dominant(new byte[400]).R >= 180); // Simsiyah kapak
    }

    [Theory]
    [InlineData(100, 0)]
    [InlineData(5000, 5)]
    public void Spectrum_puts_energy_in_the_right_band(double hz, int band)
    {
        var a = new SpectrumAnalyzer(6);
        for (var i = 0; i < 48000; i++) a.Add((float)(0.3 * Math.Sin(2 * Math.PI * hz * i / 48000)), 48000);
        var levels = a.Snapshot();
        Assert.Equal(band, Array.IndexOf(levels, levels.Max()));
        Assert.All(levels, l => Assert.InRange(l, 0, 1));
    }

    [Fact]
    public void Silence_stays_flat()
    {
        var a = new SpectrumAnalyzer(6);
        for (var i = 0; i < 48000; i++) a.Add(0, 48000);
        Assert.All(a.Snapshot(), l => Assert.Equal(0, l));
    }
}

public class IcsTests
{
    private static List<CalendarEvent> Read(string body, string from = "2027-01-01", string to = "2027-03-01") =>
        IcsCalendar.Read($"BEGIN:VCALENDAR\r\n{body.ReplaceLineEndings("\r\n")}\r\nEND:VCALENDAR\r\n", DateTime.Parse(from), DateTime.Parse(to));

    [Fact]
    public void Reads_folded_and_escaped_text_and_ignores_alarms()
    {
        var e = Assert.Single(Read("""
            BEGIN:VEVENT
            UID:1
            DTSTART:20270105T100000
            DTEND:20270105T113000
            SUMMARY:Ekip\, pla
             nlama
            LOCATION:Ofis
            BEGIN:VALARM
            SUMMARY:yanlış
            END:VALARM
            END:VEVENT
            """));
        Assert.Equal("Ekip, planlama", e.Title);
        Assert.Equal(new DateTime(2027, 1, 5, 10, 0, 0), e.Start);
        Assert.Equal(90, (e.End - e.Start).TotalMinutes);
    }

    [Fact]
    public void Converts_utc_and_named_zones()
    {
        var events = Read("""
            BEGIN:VEVENT
            DTSTART:20270105T100000Z
            SUMMARY:utc
            END:VEVENT
            BEGIN:VEVENT
            DTSTART;TZID=America/New_York:20270105T100000
            SUMMARY:ny
            END:VEVENT
            """);
        var utc = new DateTime(2027, 1, 5, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(utc.ToLocalTime(), events.Single(e => e.Title == "utc").Start);
        Assert.Equal(utc.AddHours(5).ToLocalTime(), events.Single(e => e.Title == "ny").Start);
    }

    [Fact]
    public void Weekly_rule_with_days_count_exception_and_moved_instance()
    {
        var events = Read("""
            BEGIN:VEVENT
            UID:w
            DTSTART:20270104T090000
            RRULE:FREQ=WEEKLY;BYDAY=MO,WE;COUNT=5
            EXDATE:20270106T090000
            SUMMARY:spor
            END:VEVENT
            BEGIN:VEVENT
            UID:w
            RECURRENCE-ID:20270111T090000
            DTSTART:20270112T180000
            SUMMARY:spor (taşındı)
            END:VEVENT
            """);
        Assert.Equal(["2027-01-04", "2027-01-12", "2027-01-13", "2027-01-18"], events.Select(e => e.Start.ToString("yyyy-MM-dd")));
    }

    [Fact]
    public void Monthly_rule_skips_short_months_and_until_is_inclusive()
    {
        var events = Read("""
            BEGIN:VEVENT
            DTSTART;VALUE=DATE:20261231
            RRULE:FREQ=MONTHLY;UNTIL=20270331
            SUMMARY:ay sonu
            END:VEVENT
            """, to: "2027-06-01");
        Assert.Equal(["2026-12-31", "2027-01-31", "2027-03-31"], events.Select(e => e.Start.ToString("yyyy-MM-dd")).Prepend("2026-12-31").Distinct());
        Assert.All(events, e => Assert.True(e.AllDay));
    }

    [Fact]
    public void Old_daily_series_is_found_quickly_and_garbage_is_ignored()
    {
        Assert.Equal(31, Read("""
            BEGIN:VEVENT
            DTSTART:19950101T080000
            RRULE:FREQ=DAILY
            SUMMARY:ilaç
            END:VEVENT
            """, to: "2027-02-01").Count);
        Assert.Empty(Read("BEGIN:VEVENT\nDTSTART:bozuk\nRRULE:FREQ=SAÇMA;INTERVAL=-3\nEND:VEVENT\nEND:VEVENT\n:::\n;"));
    }
}
