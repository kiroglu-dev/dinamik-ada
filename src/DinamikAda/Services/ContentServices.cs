using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net.Http;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DinamikAda.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace DinamikAda.Services;

public sealed class ShelfItem(string path) : INotifyPropertyChanged
{
    public string Path { get; } = path;
    public string Name { get; } = System.IO.Path.GetFileName(path.TrimEnd('\\'));
    public bool IsFolder { get; } = Directory.Exists(path);
    public bool Exists => File.Exists(Path) || Directory.Exists(Path);
    public ImageSource? Image { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void LoadImage() => Safe.Forget("Küçük resim", async () =>
    {
        try
        {
            using var thumbnail = IsFolder
                ? await (await StorageFolder.GetFolderFromPathAsync(Path)).GetThumbnailAsync(ThumbnailMode.SingleItem, 96)
                : await (await StorageFile.GetFileFromPathAsync(Path)).GetThumbnailAsync(ThumbnailMode.SingleItem, 96);
            if (thumbnail is null) return;
            using var memory = new MemoryStream();
            await thumbnail.AsStreamForRead().CopyToAsync(memory);
            Image = Images.Decode(memory, 96);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Image)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                      or System.Runtime.InteropServices.COMException)
        {
            // Küçük resmi olmayan dosyada genel simge kalır.
        }
    });
}

/// <summary>Dosyaların geçici durağı. Dosyaları kopyalamaz, yalnızca yerlerini hatırlar.</summary>
public sealed class ShelfService
{
    public const int Limit = 50;

    public ObservableCollection<ShelfItem> Items { get; } = [];

    public event Action? Changed;

    public void Load() => Safe.Run("Raf yükleme", () =>
    {
        if (!File.Exists(AppPaths.Shelf)) return;
        string[] paths;
        try { paths = JsonSerializer.Deserialize<string[]>(File.ReadAllText(AppPaths.Shelf)) ?? []; }
        catch (JsonException) { return; }
        foreach (var path in paths.Where(p => File.Exists(p) || Directory.Exists(p)).Take(Limit)) Append(path);
        Changed?.Invoke();
    });

    public int Add(IEnumerable<string> paths)
    {
        var added = 0;
        foreach (var path in paths)
        {
            if (Items.Count >= Limit) break;
            if (Items.Any(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) continue;
            if (!File.Exists(path) && !Directory.Exists(path)) continue;
            Append(path);
            added++;
        }

        if (added > 0) Commit();
        return added;
    }

    /// <summary>Sürüklenen metni bir .txt dosyası olarak rafa koyar.</summary>
    public int AddText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        Directory.CreateDirectory(AppPaths.ShelfText);
        var file = Path.Combine(AppPaths.ShelfText, $"{Loc.T("Metin", "Text")} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.txt");
        File.WriteAllText(file, text);
        return Add([file]);
    }

    /// <summary>Sürüklenen veriyi kabul eder. Kaç öğe eklendiğini döner.</summary>
    public int Accept(IDataObject data)
    {
        if (data.GetData(DataFormats.FileDrop) is string[] files) return Add(files);
        return data.GetData(DataFormats.UnicodeText) is string text ? AddText(text) : 0;
    }

    public static bool CanAccept(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(DataFormats.UnicodeText);

    public void Remove(ShelfItem item)
    {
        if (!Items.Remove(item)) return;
        DeleteOwnText(item);
        Commit();
    }

    public void Clear()
    {
        foreach (var item in Items) DeleteOwnText(item);
        Items.Clear();
        Commit();
    }

    /// <summary>Yalnızca rafın kendi oluşturduğu metin dosyalarını siler, kullanıcının dosyasına dokunmaz.</summary>
    private static void DeleteOwnText(ShelfItem item)
    {
        if (!string.Equals(Path.GetDirectoryName(item.Path), AppPaths.ShelfText, StringComparison.OrdinalIgnoreCase)) return;
        Safe.Run("Raf metni silme", () => File.Delete(item.Path));
    }

    private void Append(string path)
    {
        var item = new ShelfItem(path);
        Items.Add(item);
        item.LoadImage();
    }

    private void Commit()
    {
        Safe.Run("Raf kaydetme", () =>
        {
            Directory.CreateDirectory(AppPaths.Root);
            File.WriteAllText(AppPaths.Shelf, JsonSerializer.Serialize(Items.Select(i => i.Path)));
        });
        Changed?.Invoke();
    }
}

/// <summary>Takvim bağlantısını (.ics) düzenli aralıklarla okur, MCP sunucularından gelen etkinliklerle birleştirir.</summary>
public sealed class CalendarService : IDisposable
{
    private const long MaxBytes = 20 * 1024 * 1024;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = MaxBytes };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string _source = "";
    private DateTime _nextFetch;
    private IReadOnlyList<CalendarEvent> _own = [];
    private IReadOnlyList<CalendarEvent>? _linked;
    private string? _ownError, _linkedError;

    public IReadOnlyList<CalendarEvent> Events { get; private set; } = [];
    public bool HasSource => _source.Length > 0 || _linked is not null;
    public string? Error => _ownError ?? _linkedError;

    public event Action? Changed;

    public void Configure(string source)
    {
        if (_source == source) return;
        _source = source;
        _nextFetch = default;
        (_own, _ownError) = ([], null);
        Merge();
        Poll();
    }

    /// <summary>MCP sunucularındaki takvimler. Hiçbirinde takvim yoksa null verilir.</summary>
    public void Link(IReadOnlyList<CalendarEvent>? events, string? error)
    {
        if (events is null && _linked is null) return;
        (_linked, _linkedError) = (events, events is null ? null : error);
        Merge();
    }

    public void Poll()
    {
        if (_source.Length == 0 || DateTime.UtcNow < _nextFetch) return;
        _nextFetch = DateTime.UtcNow.AddMinutes(15);
        Safe.Forget("Takvim", FetchAsync);
    }

    public IEnumerable<CalendarEvent> On(DateTime day) =>
        Events.Where(e => e.Start < day.Date.AddDays(1) && (e.End > day.Date || e.Start >= day.Date));

    public CalendarEvent? Next(DateTime now) =>
        Events.FirstOrDefault(e => !e.AllDay && e.End > now && e.Start < now.AddHours(24));

    public void Dispose() => _http.Dispose();

    /// <summary>Geliştirici araçları için örnek veri.</summary>
    internal void Inject(List<CalendarEvent> events)
    {
        Events = events;
        Changed?.Invoke();
    }

    private async Task FetchAsync()
    {
        await _gate.WaitAsync();
        var source = _source;
        try
        {
            var text = await LoadAsync(source);
            if (!text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
            var today = DateTime.Today;
            var events = await Task.Run(() => IcsCalendar.Read(text, today.AddDays(-45), today.AddDays(120)));
            Publish(source, events, null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidDataException
                                      or UnauthorizedAccessException or UriFormatException or InvalidOperationException or NotSupportedException)
        {
            // Adres gizli olabilir, günlüğe yazılmaz.
            Log.Info("Takvim okunamadı: " + e.GetType().Name);
            _nextFetch = DateTime.UtcNow.AddMinutes(2);
            Publish(source, null, Loc.T("Takvim okunamadı. Bağlantıyı kontrol et.", "Couldn't read the calendar. Check the link."));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> LoadAsync(string source)
    {
        if (source.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) source = "https://" + source[9..];
        if (source.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || source.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return await _http.GetStringAsync(source);
        if (new FileInfo(source).Length > MaxBytes) throw new InvalidDataException();
        return await File.ReadAllTextAsync(source);
    }

    private void Publish(string source, List<CalendarEvent>? events, string? error) => Ui.Post(() =>
    {
        if (source != _source) return;
        // Bağlantı koptuğunda son bilinen etkinlikler ekranda kalsın.
        if (events is not null) _own = events;
        _ownError = error;
        Merge();
    });

    /// <summary>Aynı takvim iki yoldan da bağlıysa etkinlik bir kez görünür.</summary>
    private void Merge()
    {
        Events = [.. _own.Concat(_linked ?? []).DistinctBy(e => (e.Title, e.Start, e.AllDay)).OrderBy(e => e.Start)];
        Changed?.Invoke();
    }
}

public sealed record ToastInfo(uint Id, string App, string AppId, string Title, string Body, ImageSource? Icon);

/// <summary>Windows bildirimlerini okur. Kullanıcı Windows ayarlarından izin vermelidir.</summary>
public sealed class NotificationService : IDisposable
{
    private readonly HashSet<uint> _seen = [];
    private Timer? _timer;
    private int _busy;
    private int _failures;

    public bool Denied { get; private set; }

    public event Action<ToastInfo>? Received;
    public event Action? AccessChanged;

    public void Start()
    {
        if (_timer is not null) return;
        _seen.Clear();
        _failures = 0;
        var first = true;
        _timer = new Timer(_ => Safe.Forget("Bildirimler", async () =>
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                if (first && !await RequestAccessAsync())
                {
                    Stop();
                    return;
                }

                await PollAsync(first);
                first = false;
                _failures = 0;
            }
            catch (Exception) when (++_failures < 5)
            {
                // Bildirim hizmeti geçici olarak meşgul olabilir.
            }
            catch (Exception)
            {
                Stop();
                throw;
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
        }), null, 500, 1500);
    }

    public void Dismiss(uint id) => Safe.Run("Bildirim kapatma", () => UserNotificationListener.Current.RemoveNotification(id));

    public void Dispose() => Stop();

    private void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private async Task<bool> RequestAccessAsync()
    {
        var status = await UserNotificationListener.Current.RequestAccessAsync();
        Denied = status != UserNotificationListenerAccessStatus.Allowed;
        if (Denied) Log.Info("Bildirim erişimi verilmedi: " + status);
        Ui.Post(() => AccessChanged?.Invoke());
        return !Denied;
    }

    private async Task PollAsync(bool silent)
    {
        var all = await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast);
        var fresh = all.Where(n => _seen.Add(n.Id)).ToList();
        _seen.IntersectWith(all.Select(n => n.Id));
        if (silent) return; // Açılışta bekleyen eski bildirimleri tekrar gösterme.

        foreach (var n in fresh.OrderBy(n => n.CreationTime).TakeLast(3))
        {
            var texts = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements()
                .Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList() ?? [];
            if (texts.Count == 0) continue;
            string app = "", id = "";
            ImageSource? icon = null;
            try
            {
                app = n.AppInfo.DisplayInfo.DisplayName;
                id = n.AppInfo.AppUserModelId;
                using var stream = await n.AppInfo.DisplayInfo.GetLogo(new Windows.Foundation.Size(64, 64)).OpenReadAsync();
                using var memory = new MemoryStream();
                await stream.AsStreamForRead().CopyToAsync(memory);
                icon = Images.Decode(memory, 64);
            }
            catch (Exception)
            {
                // Masaüstü uygulamalarında ad veya simge bulunmayabilir.
            }

            var info = new ToastInfo(n.Id, app, id, texts[0], string.Join(" ", texts.Skip(1)), icon);
            Ui.Post(() => Received?.Invoke(info));
        }
    }
}

/// <summary>Kamera aynası. Kamera yalnızca ayna sekmesi açıkken çalışır, görüntü kaydedilmez.</summary>
public sealed class CameraService : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private MediaCapture? _capture;
    private MediaFrameReader? _reader;
    private byte[] _buffer = [];
    private int _drawing;
    private volatile bool _wanted;

    public WriteableBitmap? Image { get; private set; }

    public event Action? ImageChanged;
    public event Action<string>? Failed;

    public void Start()
    {
        _wanted = true;
        Safe.Forget("Kamera", ApplyAsync);
    }

    public void Stop()
    {
        _wanted = false;
        Safe.Forget("Kamera kapatma", ApplyAsync);
    }

    public void Dispose() => Stop();

    private async Task ApplyAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (!_wanted) await CloseAsync();
            else if (_reader is null) await OpenAsync();
        }
        catch (Exception e)
        {
            Log.Error("Kamera açılamadı", e);
            await CloseAsync();
            var text = e is UnauthorizedAccessException
                ? Loc.T("Kamera izni kapalı. Windows ayarlarından aç.", "Camera access is off. Turn it on in Windows settings.")
                : Loc.T("Kamera açılamadı. Başka bir uygulama kullanıyor olabilir.", "Couldn't open the camera. Another app may be using it.");
            Ui.Post(() => Failed?.Invoke(text));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task OpenAsync()
    {
        var groups = await MediaFrameSourceGroup.FindAllAsync();
        var group = groups.FirstOrDefault(g => g.SourceInfos.Any(i => i.SourceKind == MediaFrameSourceKind.Color));
        if (group is null)
        {
            Ui.Post(() => Failed?.Invoke(Loc.T("Kamera bulunamadı.", "No camera found.")));
            return;
        }

        _capture = await InitializeAsync(group, MediaCaptureSharingMode.ExclusiveControl)
                   ?? await InitializeAsync(group, MediaCaptureSharingMode.SharedReadOnly)
                   ?? throw new InvalidOperationException("Kamera başlatılamadı");
        var source = _capture.FrameSources.Values.First(s => s.Info.SourceKind == MediaFrameSourceKind.Color);

        // Küçük önizleme için düşük çözünürlük yeter, işlemciyi yormaz.
        var format = source.SupportedFormats
            .Where(f => f.VideoFormat.Width is >= 480 and <= 1280 && f.FrameRate.Numerator / Math.Max(1.0, f.FrameRate.Denominator) >= 24)
            .OrderBy(f => f.VideoFormat.Width).FirstOrDefault();
        if (format is not null)
        {
            try { await source.SetFormatAsync(format); }
            catch (Exception) { /* Paylaşımlı modda biçim değiştirilemez, geçerli olan kullanılır. */ }
        }

        _reader = await _capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
        _reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
        _reader.FrameArrived += OnFrame;
        var status = await _reader.StartAsync();
        if (status != MediaFrameReaderStartStatus.Success) throw new InvalidOperationException("Kamera akışı: " + status);
    }

    private static async Task<MediaCapture?> InitializeAsync(MediaFrameSourceGroup group, MediaCaptureSharingMode mode)
    {
        var capture = new MediaCapture();
        try
        {
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                SourceGroup = group,
                SharingMode = mode,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                StreamingCaptureMode = StreamingCaptureMode.Video,
            });
            return capture;
        }
        catch (Exception e) when (e is not UnauthorizedAccessException)
        {
            capture.Dispose();
            return null;
        }
    }

    private async Task CloseAsync()
    {
        if (_reader is { } reader)
        {
            _reader = null;
            reader.FrameArrived -= OnFrame;
            try { await reader.StopAsync(); }
            finally { reader.Dispose(); }
        }

        _capture?.Dispose();
        _capture = null;
        Ui.Post(() =>
        {
            if (_wanted) return;
            Image = null;
            ImageChanged?.Invoke();
        });
    }

    private void OnFrame(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        // Arayüz önceki kareyi çizmeden yenisini gönderme.
        if (Interlocked.Exchange(ref _drawing, 1) == 1) return;
        var posted = false;
        try
        {
            using var frame = sender.TryAcquireLatestFrame();
            if (frame?.VideoMediaFrame?.SoftwareBitmap is not { } original) return;
            using (original)
            {
                using var bitmap = SoftwareBitmap.Convert(original, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                int w = bitmap.PixelWidth, h = bitmap.PixelHeight, size = w * h * 4;
                if (_buffer.Length != size) _buffer = new byte[size];
                bitmap.CopyToBuffer(_buffer.AsBuffer());
                posted = true;
                Ui.Post(() =>
                {
                    try { Draw(w, h); }
                    finally { Interlocked.Exchange(ref _drawing, 0); }
                });
            }
        }
        catch (Exception e)
        {
            Log.Error("Kamera karesi", e);
        }
        finally
        {
            if (!posted) Interlocked.Exchange(ref _drawing, 0);
        }
    }

    private void Draw(int w, int h)
    {
        if (!_wanted || _buffer.Length != w * h * 4) return;
        var created = Image is null || Image.PixelWidth != w || Image.PixelHeight != h;
        if (created) Image = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
        Image!.WritePixels(new Int32Rect(0, 0, w, h), _buffer, w * 4, 0);
        if (created) ImageChanged?.Invoke();
    }
}
