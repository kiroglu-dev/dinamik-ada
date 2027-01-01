using System.Windows.Media;

namespace DinamikAda.Core;

public enum HudKind { Track, Notification, Device, Power, Level, Alarm, Clip }

/// <summary>Adada kısa süre görünen bilgi: ses düzeyi, şarj, bildirim gibi.</summary>
public sealed record Hud(HudKind Kind, string Key, string Title)
{
    public string? Subtitle { get; init; }
    public string? Trailing { get; init; }
    public string Glyph { get; init; } = "";
    public ImageSource? Image { get; init; }
    public double? Level { get; init; }
    public Color? Tint { get; init; }
    public TimeSpan Duration { get; init; } = TimeSpan.FromSeconds(2.5);
    public Action? Click { get; init; }

    /// <summary>Büyük olan öne geçer.</summary>
    public int Priority => Kind switch
    {
        HudKind.Alarm => 3,
        HudKind.Level => 2,
        HudKind.Power or HudKind.Device or HudKind.Notification => 1,
        _ => 0,
    };
}

/// <summary>
/// Hangi kısa bilginin ne zaman görüneceğine karar verir. Saat dışarıdan verildiği için test edilebilir.
/// </summary>
public sealed class HudQueue
{
    private const int MaxPending = 5;
    private readonly List<Hud> _pending = [];

    public Hud? Current { get; private set; }
    public DateTime Until { get; private set; }
    public int PendingCount => _pending.Count;

    public void Push(Hud hud, DateTime now)
    {
        Tick(now);

        if (Current is null || Current.Key == hud.Key)
        {
            Show(hud, now);
            return;
        }

        if (hud.Priority > Current.Priority)
        {
            // Yarıda kesilen bildirim kaybolmasın, sonra tekrar gösterilsin.
            if (Current.Kind is HudKind.Notification or HudKind.Alarm) _pending.Insert(0, Current);
            Show(hud, now);
            Trim();
            return;
        }

        // Parça bilgisi ve düzey göstergesi beklemeye değmez, anlıktır.
        if (hud.Kind is HudKind.Track or HudKind.Level or HudKind.Clip) return;

        _pending.RemoveAll(p => p.Key == hud.Key);
        _pending.Add(hud);
        Trim();
    }

    /// <summary>Süresi dolanı kaldırır, sıradakini getirir. Görünen değiştiyse true döner.</summary>
    public bool Tick(DateTime now)
    {
        if (Current is null || now < Until) return false;
        Next(now);
        return true;
    }

    public void Dismiss(DateTime now)
    {
        if (Current is not null) Next(now);
    }

    /// <summary>Fare üzerindeyken okunan bilgi kaybolmasın diye süreyi uzatır.</summary>
    public void Hold(DateTime now, double seconds = 1)
    {
        if (Current is not null && Until < now.AddSeconds(seconds)) Until = now.AddSeconds(seconds);
    }

    public void Clear()
    {
        Current = null;
        _pending.Clear();
    }

    private void Next(DateTime now)
    {
        Current = null;
        if (_pending.Count == 0) return;
        var next = _pending[0];
        _pending.RemoveAt(0);
        Show(next, now);
    }

    private void Show(Hud hud, DateTime now)
    {
        Current = hud;
        Until = now + hud.Duration;
    }

    private void Trim()
    {
        while (_pending.Count > MaxPending) _pending.RemoveAt(0);
    }
}

public enum ActivityKind { None, Media, Timer, Agent }

public static class Activities
{
    /// <summary>Duraklatılan müzik bu süre boyunca adada kalır.</summary>
    public static readonly TimeSpan PausedMediaLinger = TimeSpan.FromSeconds(30);

    /// <summary>Küçük adada hangi etkinliğin ana, hangisinin yan baloncukta duracağını seçer.</summary>
    public static (ActivityKind Primary, ActivityKind Secondary) Resolve(
        bool hasMedia, bool playing, TimeSpan sincePaused, bool timerActive, bool agentActive = false)
    {
        // Öncelik sırası; yalnızca ilk ikisine yer vardır.
        var order = new List<ActivityKind>(4);
        if (hasMedia && playing) order.Add(ActivityKind.Media);
        if (agentActive) order.Add(ActivityKind.Agent);
        if (timerActive) order.Add(ActivityKind.Timer);
        if (hasMedia && !playing && sincePaused < PausedMediaLinger) order.Add(ActivityKind.Media);
        return (order.ElementAtOrDefault(0), order.ElementAtOrDefault(1));
    }
}
