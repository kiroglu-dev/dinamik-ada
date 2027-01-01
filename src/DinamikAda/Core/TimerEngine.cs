namespace DinamikAda.Core;

public enum TimerMode { None, Countdown, Stopwatch, Pomodoro }
public enum PomodoroPhase { Work, Break, LongBreak }

/// <summary>Geri sayım, kronometre ve pomodoro. Bilgisayar uyusa da gerçek saate göre doğru kalır.</summary>
public sealed class TimerEngine(Func<DateTime> clock)
{
    private DateTime _startedAt;
    private TimeSpan _accumulated;

    public TimerMode Mode { get; private set; }
    public PomodoroPhase Phase { get; private set; }
    public int CompletedWork { get; private set; }
    public bool IsRunning { get; private set; }
    public bool IsActive => Mode != TimerMode.None;
    public TimeSpan Duration { get; private set; }

    public Func<PomodoroPhase, TimeSpan> PomodoroLength { get; set; } = p => TimeSpan.FromMinutes(
        p switch { PomodoroPhase.Work => 25, PomodoroPhase.Break => 5, _ => 15 });

    public event Action? Changed;

    /// <summary>Biten mod ve pomodoroda biten aşama.</summary>
    public event Action<TimerMode, PomodoroPhase>? Finished;

    public TimeSpan Elapsed => _accumulated + (IsRunning ? Positive(clock() - _startedAt) : TimeSpan.Zero);
    public TimeSpan Remaining => Positive(Duration - Elapsed);

    /// <summary>Halka göstergesi için 0..1 arası kalan oran.</summary>
    public double Fraction => Mode switch
    {
        TimerMode.Stopwatch => Elapsed.TotalSeconds % 60 / 60,
        TimerMode.None => 0,
        _ => Duration > TimeSpan.Zero ? Remaining / Duration : 0,
    };

    public string Display => Format(Mode == TimerMode.Stopwatch ? Elapsed : Remaining, Mode != TimerMode.Stopwatch);

    public void StartCountdown(TimeSpan duration) => Begin(TimerMode.Countdown, duration);

    public void StartStopwatch() => Begin(TimerMode.Stopwatch, TimeSpan.Zero);

    public void StartPomodoro()
    {
        CompletedWork = 0;
        Phase = PomodoroPhase.Work;
        Begin(TimerMode.Pomodoro, PomodoroLength(Phase));
    }

    public void TogglePause()
    {
        if (!IsActive) return;
        if (IsRunning)
        {
            _accumulated = Elapsed;
            IsRunning = false;
        }
        else
        {
            _startedAt = clock();
            IsRunning = true;
        }

        Changed?.Invoke();
    }

    public void AddTime(TimeSpan extra)
    {
        if (Mode is not (TimerMode.Countdown or TimerMode.Pomodoro)) return;
        Duration += extra;
        if (Duration < Elapsed) Duration = Elapsed;
        Changed?.Invoke();
    }

    /// <summary>Pomodoroda sıradaki aşamaya geçer.</summary>
    public void Skip()
    {
        if (Mode == TimerMode.Pomodoro) Advance();
    }

    public void Stop()
    {
        Mode = TimerMode.None;
        IsRunning = false;
        _accumulated = Duration = TimeSpan.Zero;
        Changed?.Invoke();
    }

    /// <summary>Düzenli aralıklarla çağrılır, süre dolduysa bitişi işler.</summary>
    public void Tick()
    {
        if (!IsRunning || Mode is TimerMode.Stopwatch or TimerMode.None || Remaining > TimeSpan.Zero) return;
        var (mode, phase) = (Mode, Phase);
        if (mode == TimerMode.Pomodoro) Advance();
        else Stop();
        Finished?.Invoke(mode, phase);
    }

    public static string Format(TimeSpan t, bool roundUp)
    {
        // Geri sayımda son saniye bitmeden 0:00 görünmesin.
        var seconds = (long)(roundUp ? Math.Ceiling(t.TotalSeconds - 0.001) : Math.Floor(t.TotalSeconds));
        seconds = Math.Max(0, seconds);
        return seconds >= 3600
            ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
            : $"{seconds / 60}:{seconds % 60:00}";
    }

    private void Advance()
    {
        if (Phase == PomodoroPhase.Work)
        {
            CompletedWork++;
            Phase = CompletedWork % 4 == 0 ? PomodoroPhase.LongBreak : PomodoroPhase.Break;
        }
        else
        {
            Phase = PomodoroPhase.Work;
        }

        Begin(TimerMode.Pomodoro, PomodoroLength(Phase));
    }

    private void Begin(TimerMode mode, TimeSpan duration)
    {
        Mode = mode;
        Duration = duration;
        _accumulated = TimeSpan.Zero;
        _startedAt = clock();
        IsRunning = true;
        Changed?.Invoke();
    }

    private static TimeSpan Positive(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;
}
