using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DinamikAda.Core;

namespace DinamikAda.Services;

/// <summary>Panoyu izler. Parola yöneticilerinin gizli işaretlediği içerikler hiç okunmaz.</summary>
public sealed class ClipboardService : IDisposable
{
    private const string OwnFormat = "DinamikAda.Own";
    private const int MaxPng = 30 * 1024 * 1024;
    private const double MaxPixels = 40_000_000;
    private readonly ClipHistory _history = new();
    private HwndSource? _window;
    private bool _loaded;
    private int _reading;

    public IReadOnlyList<ClipEntry> Items => _history.Items;

    public event Action? Changed;

    /// <summary>Kullanıcı başka bir uygulamada bir şey kopyaladı.</summary>
    public event Action<ClipEntry>? Copied;

    public void Start()
    {
        if (_window is not null) return;
        LoadPins();
        _window = new HwndSource(new HwndSourceParameters("DinamikAda.Pano") { ParentWindow = Native.HWND_MESSAGE, WindowStyle = 0 });
        _window.AddHook(Hook);
        if (!Native.AddClipboardFormatListener(_window.Handle)) Log.Info("Pano izlenemiyor: " + Marshal.GetLastWin32Error());
    }

    public void Dispose()
    {
        if (_window is not { } window) return;
        _window = null;
        Native.RemoveClipboardFormatListener(window.Handle);
        window.RemoveHook(Hook);
        window.Dispose();
    }

    /// <summary>Özellik kapatılınca bellekteki geçmiş de silinir. Sabitlenenler diskte kalır.</summary>
    public void Stop()
    {
        Dispose();
        if (_history.Count == 0) return;
        foreach (var item in _history.Items) _history.Remove(item);
        _loaded = false;
        Changed?.Invoke();
    }

    public void AddText(string text)
    {
        if (ClipHistory.FromText(text) is { } entry) Store(entry, false);
    }

    /// <summary>Listedeki bir öğeyi yeniden panoya koyar.</summary>
    public bool Copy(ClipEntry entry)
    {
        var data = new DataObject();
        data.SetData(OwnFormat, "1");
        switch (entry.Kind)
        {
            case ClipKind.Files:
                var files = new StringCollection();
                files.AddRange([.. entry.Files.Where(f => File.Exists(f) || Directory.Exists(f))]);
                if (files.Count == 0) return false;
                data.SetFileDropList(files);
                break;
            case ClipKind.Image:
                if (entry.Png is not { } png || BitmapFrom(png) is not { } image) return false;
                data.SetImage(image);
                data.SetData("PNG", new MemoryStream(png));
                break;
            default:
                data.SetText(entry.Text);
                break;
        }

        try
        {
            Clipboard.SetDataObject(data, true);
        }
        catch (COMException e)
        {
            Log.Info($"Pano meşgul: 0x{e.HResult:X8}");
            return false;
        }

        _history.Add(entry, DateTime.Now);
        Changed?.Invoke();
        return true;
    }

    public void TogglePin(ClipEntry entry)
    {
        entry.Pinned = !entry.Pinned;
        SavePins();
        Changed?.Invoke();
    }

    public void Remove(ClipEntry entry)
    {
        _history.Remove(entry);
        if (entry.Pinned) SavePins();
        Changed?.Invoke();
    }

    public void Clear()
    {
        _history.Clear();
        Changed?.Invoke();
    }

    /// <summary>Geliştirici araçları ve testler için.</summary>
    internal void Inject(ClipEntry entry, DateTime at)
    {
        _history.Add(entry, at);
        Changed?.Invoke();
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == Native.WM_CLIPBOARDUPDATE)
        {
            handled = true;
            Safe.Forget("Pano okuma", ReadAsync);
        }

        return 0;
    }

    private async Task ReadAsync()
    {
        // Uygulamalar tek kopyalamada panoyu birkaç kez yazabilir; kısa bekleyip yalnızca sonuncusu okunur.
        var turn = ++_reading;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            await Task.Delay(attempt == 0 ? 60 : 90);
            if (turn != _reading || _window is null) return;
            try
            {
                if (Clipboard.GetDataObject() is not { } data) return;
                if (await EntryAsync(data) is { } entry && turn == _reading && _window is not null) Store(entry, true);
                return;
            }
            catch (COMException)
            {
                // Pano o an başka bir uygulamada açık, yeniden dene.
            }
        }
    }

    private void Store(ClipEntry entry, bool announce)
    {
        var latest = _history.Items.OrderByDescending(i => i.At).FirstOrDefault();
        _history.Add(entry, DateTime.Now);
        Changed?.Invoke();
        // Aynı şeyi üst üste yazan uygulamalar tekrar tekrar bilgi çıkarmasın.
        if (announce && latest?.Key != entry.Key) Copied?.Invoke(entry);
    }

    /// <summary>Windows'un ve parola yöneticilerinin kullandığı "bunu kaydetme" işaretleri.</summary>
    internal static bool IsPrivate(IDataObject data)
    {
        if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore")) return true;
        if (!data.GetDataPresent("CanIncludeInClipboardHistory")) return false;
        return data.GetData("CanIncludeInClipboardHistory") is not MemoryStream { Length: >= 4 } flag || BitConverter.ToInt32(flag.ToArray()) == 0;
    }

    private static async Task<ClipEntry?> EntryAsync(IDataObject data)
    {
        if (data.GetDataPresent(OwnFormat) || IsPrivate(data)) return null;
        if (data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) return new ClipEntry(ClipKind.Files, string.Join('\n', files));
        if (data.GetDataPresent(DataFormats.UnicodeText) && ClipHistory.FromText(data.GetData(DataFormats.UnicodeText) as string) is { } text) return text;

        byte[]? png = null;
        if (data.GetData("PNG") is MemoryStream { Length: > 8 and < MaxPng } stream)
        {
            png = stream.ToArray();
        }
        else if (data.GetDataPresent(DataFormats.Bitmap) && Clipboard.GetImage() is { } image && (double)image.PixelWidth * image.PixelHeight <= MaxPixels)
        {
            // Panodaki resimlerin saydamlık kanalı çoğu zaman boştur; atılmazsa resim görünmez olur.
            var solid = new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
            solid.Freeze();
            png = await Task.Run(() => Encode(solid));
        }

        if (png is null || png.Length > MaxPng) return null;
        return await Task.Run(() => ImageEntry(png));
    }

    internal static ClipEntry? ImageEntry(byte[] png)
    {
        using var memory = new MemoryStream(png);
        if (Images.Decode(memory, 160) is not { } thumbnail) return null;
        memory.Position = 0;
        var frame = BitmapDecoder.Create(memory, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        return new ClipEntry(ClipKind.Image, $"{frame.PixelWidth} × {frame.PixelHeight}")
        {
            Png = png, Thumbnail = thumbnail, Key = "Image:" + Convert.ToHexString(SHA256.HashData(png)),
        };
    }

    internal static byte[] Encode(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        using var memory = new MemoryStream();
        encoder.Save(memory);
        return memory.ToArray();
    }

    private static BitmapSource? BitmapFrom(byte[] png)
    {
        using var memory = new MemoryStream(png);
        var frame = BitmapFrame.Create(memory, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    private void LoadPins()
    {
        if (_loaded) return;
        _loaded = true;
        Safe.Run("Sabitlenenleri okuma", () =>
        {
            if (File.Exists(AppPaths.Pins)) _history.LoadPinned(File.ReadAllText(AppPaths.Pins), DateTime.Now);
        });
    }

    private void SavePins() => Safe.Run("Sabitlenenleri kaydetme", () =>
    {
        Directory.CreateDirectory(AppPaths.Root);
        File.WriteAllText(AppPaths.Pins, _history.SavePinned());
    });
}
