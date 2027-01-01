namespace DinamikAda.Core;

/// <summary>Yay fiziğiyle hedefe giden tek bir değer. Kare hızından bağımsızdır.</summary>
public sealed class Spring(double value, double epsilon = 0.05)
{
    private const double SubStep = 1.0 / 480;

    public double Value { get; private set; } = value;
    public double Velocity { get; private set; }
    public double Target { get; set; } = value;

    /// <summary>Saniye cinsinden yaklaşık tepki süresi. Küçüldükçe hızlanır.</summary>
    public double Response { get; set; } = 0.38;

    /// <summary>1 değeri taşmasız, küçük değerler daha zıplak.</summary>
    public double Damping { get; set; } = 0.78;

    public bool IsSettled => Value == Target && Velocity == 0;

    public void Snap(double value)
    {
        Value = Target = value;
        Velocity = 0;
    }

    /// <summary>Hareket sürüyorsa true döner.</summary>
    public bool Step(double seconds)
    {
        if (IsSettled) return false;
        // Uyku sonrası gibi uzun aralar tek karede patlamaya yol açmasın.
        var remaining = Math.Clamp(seconds, 0, 0.05);
        var omega = 2 * Math.PI / Math.Max(Response, 0.05);
        while (remaining > 0)
        {
            var dt = Math.Min(SubStep, remaining);
            var acceleration = omega * omega * (Target - Value) - 2 * Damping * omega * Velocity;
            Velocity += acceleration * dt;
            Value += Velocity * dt;
            remaining -= dt;
        }

        if (Math.Abs(Target - Value) < epsilon && Math.Abs(Velocity) < epsilon * 20)
        {
            Snap(Target);
            return false;
        }

        return true;
    }
}
