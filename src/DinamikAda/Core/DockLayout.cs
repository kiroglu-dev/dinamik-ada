namespace DinamikAda.Core;

public readonly record struct DockCell(double Left, double Width, double Scale)
{
    public double Center => Left + Width / 2;
}

/// <summary>Dock'taki öğelerin yatay yeri. Sıfır noktası Dock'un ortasıdır.</summary>
public static class DockLayout
{
    /// <summary>Büyütmenin imleçten iki yana kaç simge boyu etkili olduğu.</summary>
    private const double Reach = 2.6;

    /// <param name="widths">Öğelerin büyütülmemiş genişlikleri.</param>
    /// <param name="grows">Öğe büyütülür mü? Ayraçlar büyümez.</param>
    /// <param name="max">İmlecin tam altındaki ölçek.</param>
    /// <param name="pointer">İmlecin yeri. Yoksa hiçbir şey büyümez.</param>
    public static DockCell[] Arrange(IReadOnlyList<double> widths, IReadOnlyList<bool> grows, double size, double max, double? pointer)
    {
        var cells = new DockCell[widths.Count];
        if (cells.Length == 0) return cells;
        var total = widths.Sum();
        var at = pointer is { } p ? Math.Clamp(p, -total / 2, total / 2) : 0;
        double rest = -total / 2, left = 0, shift = 0;
        for (var i = 0; i < cells.Length; i++)
        {
            var width = widths[i];
            var scale = pointer is null || !grows[i] ? 1 : Scale(Math.Abs(at - (rest + width / 2)), size * Reach, max);
            cells[i] = new DockCell(left, width * scale, scale);
            // İmlecin altındaki nokta yerinde kalır; simgeler onun iki yanına doğru açılır.
            if (width > 0 && at >= rest && at <= rest + width) shift = at - (left + (at - rest) / width * cells[i].Width);
            rest += width;
            left += cells[i].Width;
        }

        if (pointer is null) shift = -total / 2;
        for (var i = 0; i < cells.Length; i++) cells[i] = cells[i] with { Left = cells[i].Left + shift };
        return cells;
    }

    private static double Scale(double distance, double range, double max)
    {
        if (distance >= range) return 1;
        var wave = Math.Cos(Math.PI / 2 * distance / range);
        return 1 + (max - 1) * wave * wave;
    }
}

/// <summary>Dock'ta tutulan uygulama.</summary>
public sealed class DockPin
{
    /// <summary>Açık pencereleri eşlemek için: dosya yolu veya mağaza kimliği.</summary>
    public string Key { get; set; } = "";

    /// <summary>Çalıştırılacak şey. Kısayol silinmişse anahtar kullanılır.</summary>
    public string Target { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Discord gibi uygulamalar Update.exe ile açılır, asıl program alt klasördedir.</summary>
    public bool Matches(string key) =>
        key.Equals(Key, StringComparison.OrdinalIgnoreCase)
        || (Key.EndsWith(@"\Update.exe", StringComparison.OrdinalIgnoreCase) && key.StartsWith(Key[..^"Update.exe".Length], StringComparison.OrdinalIgnoreCase));
}
