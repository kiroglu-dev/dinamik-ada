using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DinamikAda.Core;
using DinamikAda.UI.Mac;

namespace DinamikAda.Services;

/// <summary>Uygulama simgelerini yüksek çözünürlükte okur ve macOS'taki gibi aynı boyda yuvarlak kare karoya çevirir.</summary>
internal static class IconService
{
    private const int Size = 256;
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConditionalWeakTable<BitmapSource, Dictionary<int, BitmapSource>> Small = [];
    private static int _generation;

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP { public int Type, Width, Height, WidthBytes; public short Planes, BitsPixel; public nint Bits; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant, Colors;
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out nint bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? item);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(nint item, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFO info, uint usage);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);

    /// <summary>Simge hazır olunca arayüz iş parçacığında verilir. Bulunamazsa null gelir.</summary>
    /// <param name="target">Dosya yolu, kısayol veya shell:AppsFolder\kimlik.</param>
    /// <param name="tile">Kapalıysa simge olduğu gibi bırakılır (çöp kutusu gibi).</param>
    public static void Load(string target, Action<ImageSource?> ready, bool tile = true)
    {
        var key = (tile ? "T" : "F") + target;
        if (Cache.TryGetValue(key, out var known))
        {
            ready(known);
            return;
        }

        var generation = _generation;
        Safe.Forget("Simge okuma", async () =>
        {
            var raw = await Task.Run(() => Read(target));
            Ui.Post(() =>
            {
                var image = raw is null ? null : tile ? Tile(raw) : raw;
                if (image is not null && generation == _generation) Cache[key] = image;
                ready(image);
            });
        });
    }

    /// <summary>Simgesi değişebilen öğeler (dolu veya boş çöp kutusu) yeniden okunsun.</summary>
    public static void Forget(string target)
    {
        Cache.Remove("T" + target);
        Cache.Remove("F" + target);
    }

    /// <summary>Windows mağaza uygulamalarına açık ve koyu temada ayrı simge verir; tema değişince hepsi yeniden okunur.</summary>
    public static void Reset()
    {
        _generation++;
        Cache.Clear();
    }

    /// <summary>Simgenin tam ekran pikseli boyunda, net hali. Büyük resmi çizerken küçültmek kenarları tırtıklı bırakır.</summary>
    public static BitmapSource Sharp(BitmapSource image, int size)
    {
        if (size <= 0 || (image.PixelWidth == size && image.PixelHeight == size)) return image;
        var sizes = Small.GetOrCreateValue(image);
        if (sizes.TryGetValue(size, out var known)) return known;
        if (sizes.Count > 6) sizes.Clear();
        var (w, h) = (image.PixelWidth, image.PixelHeight);
        var pixels = new byte[w * h * 4];
        (image.Format == PixelFormats.Pbgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0)).CopyPixels(pixels, w * 4, 0);
        var result = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, Resample(pixels, w, h, size, size), size * 4);
        result.Freeze();
        return sizes[size] = result;
    }

    /// <summary>Catmull-Rom süzgeciyle yeniden boyutlandırır. Renkler alfa ile çarpılmış olmalı.</summary>
    internal static byte[] Resample(byte[] source, int width, int height, int newWidth, int newHeight)
    {
        var (columns, rows) = (Weights(width, newWidth), Weights(height, newHeight));
        var middle = new float[newWidth * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < newWidth; x++)
                for (var c = 0; c < 4; c++)
                {
                    var sum = 0f;
                    foreach (var (at, weight) in columns[x]) sum += source[(y * width + at) * 4 + c] * weight;
                    middle[(y * newWidth + x) * 4 + c] = sum;
                }

        var result = new byte[newWidth * newHeight * 4];
        for (var y = 0; y < newHeight; y++)
            for (var x = 0; x < newWidth; x++)
            {
                var to = (y * newWidth + x) * 4;
                byte alpha = 255;
                for (var c = 3; c >= 0; c--)
                {
                    var sum = 0f;
                    foreach (var (at, weight) in rows[y]) sum += middle[(at * newWidth + x) * 4 + c] * weight;
                    result[to + c] = (byte)Math.Clamp((int)MathF.Round(sum), 0, alpha);
                    if (c == 3) alpha = result[to + 3]; // Renk alfadan büyük olursa kenarda parlak nokta çıkar.
                }
            }

        return result;
    }

    private static (int At, float Weight)[][] Weights(int from, int to)
    {
        var ratio = (double)from / to;
        var wide = Math.Max(1, ratio);
        return [.. Enumerable.Range(0, to).Select(i =>
        {
            var center = (i + 0.5) * ratio - 0.5;
            var (first, last) = ((int)Math.Ceiling(center - 2 * wide), (int)Math.Floor(center + 2 * wide));
            var all = Enumerable.Range(first, last - first + 1).Select(k => (At: Math.Clamp(k, 0, from - 1), Weight: Cubic((k - center) / wide))).ToArray();
            var total = all.Sum(w => w.Weight);
            return all.Select(w => (w.At, (float)(w.Weight / total))).ToArray();
        })];

        static double Cubic(double x)
        {
            x = Math.Abs(x);
            return x < 1 ? 1.5 * x * x * x - 2.5 * x * x + 1 : x < 2 ? -0.5 * x * x * x + 2.5 * x * x - 4 * x + 2 : 0;
        }
    }

    private static BitmapSource? Read(string target)
    {
        var created = SHCreateItemFromParsingName(target, 0, typeof(IShellItemImageFactory).GUID, out var item);
        if (created != 0 || item is null)
        {
            Log.Info($"Simge bulunamadı ({created:X8}): {Path.GetFileName(target)}");
            return null;
        }

        try
        {
            var image = Shot(item, Size, target);
            // Büyük simgesi olmayan eski programlarda Windows küçük simgeyi boş bir çerçevenin ortasına koyar; o zaman küçüğü istenir.
            foreach (var small in new[] { 48, 32 })
            {
                if (image is null || !IsFramed(image)) break;
                image = Shot(item, small, target) ?? image;
            }

            return image;
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    private static bool IsFramed(BitmapSource image)
    {
        var (w, h) = (image.PixelWidth, image.PixelHeight);
        var pixels = new byte[w * h * 4];
        image.CopyPixels(pixels, w * 4, 0);
        var (box, coverage) = Measure(pixels, w, h);
        return box.Width > w * 0.85 && box.Height > h * 0.85 && coverage < 0.06;
    }

    private static BitmapSource? Shot(IShellItemImageFactory item, int size, string target)
    {
        nint handle = 0;
        try
        {
            // 4: küçük resim değil simge, 1: daha büyüğü de olur.
            var result = item.GetImage(new SIZE { Width = size, Height = size }, 4 | 1, out handle);
            // E_PENDING: Windows simgeyi ilk kez hazırlıyor, birazdan hazır olur.
            for (var attempt = 0; attempt < 15 && result == unchecked((int)0x8000000A); attempt++)
            {
                Thread.Sleep(200);
                result = item.GetImage(new SIZE { Width = size, Height = size }, 4 | 1, out handle);
            }

            if (result != 0 || handle == 0)
            {
                Log.Info($"Simge okunamadı ({result:X8}): {Path.GetFileName(target)}");
                return null;
            }

            GetObject(handle, Marshal.SizeOf<BITMAP>(), out var bitmap);
            var (w, h) = (bitmap.Width, Math.Abs(bitmap.Height));
            if (w <= 0 || h <= 0) return null;
            var info = new BITMAPINFO { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
            var pixels = new byte[w * h * 4];
            var dc = GetDC(0);
            var lines = GetDIBits(dc, handle, 0, (uint)h, pixels, ref info, 0);
            ReleaseDC(0, dc);
            if (lines == 0) return null;
            var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
            image.Freeze();
            return image;
        }
        finally
        {
            if (handle != 0) Desktop.DeleteObject(handle);
        }
    }

    internal static BitmapSource Tile(BitmapSource icon)
    {
        var (w, h) = (icon.PixelWidth, icon.PixelHeight);
        var pixels = new byte[w * h * 4];
        icon.CopyPixels(pixels, w * 4, 0);
        var (box, coverage) = Measure(pixels, w, h);
        var plate = new Rect(Size * 0.05, Size * 0.04, Size * 0.9, Size * 0.9);
        var shape = MacStyle.Squircle(plate);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            // Karonun hafif gölgesi.
            for (var i = 0; i < 5; i++)
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x0E, 0, 0, 0)), null, MacStyle.Squircle(new Rect(plate.X - i * 0.8, plate.Y + 2 - i * 0.4, plate.Width + i * 1.6, plate.Height + i * 1.6)));
            if (box.Width <= 0)
            {
                dc.DrawGeometry(Brushes.Gray, null, shape);
            }
            else
            {
                // Zaten kare olan simge karoyu doldurur; serbest biçimli olan açık renkli karoya oturur.
                var full = coverage > 0.9 && Math.Abs((double)box.Width / box.Height - 1) < 0.06;
                // Koyu temada Windows bazı uygulamaların beyaz logosunu verir; beyaz karoda kaybolmasın.
                if (!full)
                    dc.DrawGeometry(IsWhite(pixels) ? new LinearGradientBrush(Color.FromRgb(0x3C, 0x3C, 0x41), Color.FromRgb(0x1B, 0x1B, 0x1E), 90)
                        : new LinearGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xE6, 0xE7, 0xEC), 90), null, shape);
                // Köşesi karodan daha yuvarlak olan simgenin köşeleri kendi zemin rengiyle dolar.
                else dc.DrawGeometry(new LinearGradientBrush(Edge(0.05), Edge(0.95), 90), null, shape);
                var crop = new CroppedBitmap(icon, box);
                var room = full ? plate : Rect.Inflate(plate, -plate.Width * 0.13, -plate.Height * 0.13);
                // Köşesi yuvarlatılmış kare simgelerde kenar boşluğu kalmasın diye biraz taşırılır.
                if (full) room.Inflate(plate.Width * 0.03, plate.Height * 0.03);
                var scale = Math.Min(room.Width / box.Width, room.Height / box.Height);
                var size = new Size(box.Width * scale, box.Height * scale);
                if (full) dc.PushClip(shape);
                dc.DrawImage(crop, new Rect(new Point(room.X + (room.Width - size.Width) / 2, room.Y + (room.Height - size.Height) / 2), size));
                if (full) dc.Pop();
            }

            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x22, 0, 0, 0)), 1), shape);
        }

        var result = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;

        Color Edge(double down)
        {
            var at = ((box.Y + (int)(box.Height * down)) * w + box.X + box.Width / 2) * 4;
            return pixels[at + 3] < 250 ? Colors.Transparent : Color.FromRgb(pixels[at + 2], pixels[at + 1], pixels[at]);
        }
    }

    /// <summary>Simgenin görünen kısmı neredeyse tümüyle beyaz mı?</summary>
    internal static bool IsWhite(byte[] pixels)
    {
        var (solid, white) = (0, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 200) continue;
            solid++;
            if (Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2])) > pixels[i + 3] * 0.86) white++;
        }

        return solid > 0 && white > solid * 0.9;
    }

    /// <summary>Saydam kenarları atar; kalan kutunun yüzde kaçının dolu olduğunu döner.</summary>
    internal static (Int32Rect Box, double Coverage) Measure(byte[] pixels, int width, int height)
    {
        int left = width, top = height, right = -1, bottom = -1, solid = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var alpha = pixels[(y * width + x) * 4 + 3];
                if (alpha < 24) continue;
                if (alpha > 200) solid++;
                (left, right) = (Math.Min(left, x), Math.Max(right, x));
                (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
            }
        }

        if (right < 0) return (default, 0);
        var box = new Int32Rect(left, top, right - left + 1, bottom - top + 1);
        return (box, (double)solid / (box.Width * box.Height));
    }
}
