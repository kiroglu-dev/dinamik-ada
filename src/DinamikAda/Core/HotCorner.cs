using System.Windows.Threading;

namespace DinamikAda.Core;

/// <summary>Fare ekranın sağ alt köşesinde kısa bir süre durunca bir kez tetiklenir. Yeniden tetiklenmesi için köşeden uzaklaşması gerekir.</summary>
public sealed class CornerDetector
{
    /// <summary>Köşeden geçip giden fare bir şey açmasın.</summary>
    public const int DwellMs = 200;
    private const int Near = 3, Far = 40;
    private long? _since;
    private bool _fired;

    /// <param name="now">Milisaniye.</param>
    public bool Update(int x, int y, MonitorInfo? monitor, bool pressed, long now)
    {
        if (monitor is null) return false;
        var distance = Math.Max(monitor.X + monitor.Width - 1 - x, monitor.Y + monitor.Height - 1 - y);
        if (distance > Far) _fired = false;
        // Düğme basılıyken köşeye gelmek sürüklemedir.
        if (distance > Near || pressed || _fired)
        {
            _since = null;
            return false;
        }

        _since ??= now;
        if (now - _since < DwellMs) return false;
        (_fired, _since) = (true, null);
        return true;
    }
}

/// <summary>Sıcak köşe. Yalnızca ayarı açıkken fareye bakar.</summary>
internal sealed class HotCorner : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private readonly CornerDetector _detector = new();
    private (int X, int Y)? _fake;

    public HotCorner() => _timer.Tick += (_, _) => Safe.Run("Sıcak köşe", Check);

    public event Action<MonitorInfo>? Entered;

    public void Set(bool on)
    {
        if (on != _timer.IsEnabled) _timer.IsEnabled = on;
    }

    /// <summary>Deneme için: kullanıcının faresini oynatmadan köşeye gelmiş gibi yapar.</summary>
    internal void Inject((int X, int Y)? at) => _fake = at;

    public void Dispose() => _timer.Stop();

    private void Check()
    {
        int x, y;
        if (_fake is { } fake) (x, y) = fake;
        else if (Native.GetCursorPos(out var p)) (x, y) = (p.X, p.Y);
        else return;
        var monitor = Native.Monitors().FirstOrDefault(m => x >= m.X && x < m.X + m.Width && y >= m.Y && y < m.Y + m.Height);
        if (_detector.Update(x, y, monitor, _fake is null && Native.IsMouseDown(), Environment.TickCount64)) Entered?.Invoke(monitor!);
    }
}
