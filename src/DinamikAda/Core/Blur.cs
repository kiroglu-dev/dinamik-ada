namespace DinamikAda.Core;

/// <summary>Buzlu cam görüntüsü için bulanıklık. Pikseller BGRA sırasındadır.</summary>
public static class Blur
{
    /// <summary>Üç kez kutu bulanıklığı, gözle Gauss bulanıklığından ayırt edilmez. Kenarlar son pikselle uzatılır.</summary>
    public static byte[] Apply(byte[] pixels, int width, int height, int radius, double saturation = 1)
    {
        if (width <= 0 || height <= 0 || pixels.Length < width * height * 4) throw new ArgumentException("Piksel sayısı boyutla uyuşmuyor");
        var from = (byte[])pixels.Clone();
        if (radius > 0)
        {
            var to = new byte[from.Length];
            for (var pass = 0; pass < 3; pass++)
            {
                Line(from, to, width, height, radius, 4, width * 4);
                Line(to, from, height, width, radius, width * 4, 4);
            }
        }

        for (var i = 0; i < width * height * 4; i += 4)
        {
            if (saturation != 1)
            {
                var gray = 0.114 * from[i] + 0.587 * from[i + 1] + 0.299 * from[i + 2];
                for (var c = 0; c < 3; c++) from[i + c] = (byte)Math.Clamp(gray + (from[i + c] - gray) * saturation, 0, 255);
            }

            from[i + 3] = 255;
        }

        return from;
    }

    /// <summary>Verilen alanın 0..1 arası ortalama parlaklığı. Üstüne koyu mu açık mı yazılacağını belirler.</summary>
    public static double Luminance(byte[] pixels, int width, int height, int x, int y, int w, int h)
    {
        var (left, top) = (Math.Clamp(x, 0, width - 1), Math.Clamp(y, 0, height - 1));
        var (right, bottom) = (Math.Clamp(x + w, left + 1, width), Math.Clamp(y + h, top + 1, height));
        double sum = 0;
        for (var row = top; row < bottom; row++)
        {
            for (var column = left; column < right; column++)
            {
                var i = (row * width + column) * 4;
                sum += 0.0722 * pixels[i] + 0.7152 * pixels[i + 1] + 0.2126 * pixels[i + 2];
            }
        }

        return sum / ((right - left) * (bottom - top)) / 255;
    }

    private static void Line(byte[] from, byte[] to, int length, int lines, int radius, int step, int stride)
    {
        var size = radius * 2 + 1;
        for (var line = 0; line < lines; line++)
        {
            var start = line * stride;
            var last = start + (length - 1) * step;
            for (var c = 0; c < 3; c++)
            {
                var sum = from[start + c] * (radius + 1);
                for (var i = 1; i <= radius; i++) sum += from[Math.Min(start + i * step, last) + c];
                for (var i = 0; i < length; i++)
                {
                    to[start + i * step + c] = (byte)(sum / size);
                    sum += from[Math.Min(start + (i + radius + 1) * step, last) + c] - from[Math.Max(start + (i - radius) * step, start) + c];
                }
            }
        }
    }
}
