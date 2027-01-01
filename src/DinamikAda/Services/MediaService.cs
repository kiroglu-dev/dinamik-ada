using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DinamikAda.Core;
using Windows.Media;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Playback = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace DinamikAda.Services;

public sealed record MediaState(string Title, string Artist, string AppId, bool Playing)
{
    public bool CanNext { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanSeek { get; init; }
    public bool? Shuffle { get; init; }
    public bool? Repeat { get; init; }
    public TimeSpan Position { get; init; }
    public TimeSpan Duration { get; init; }
    public DateTime At { get; init; }
    public ImageSource? Cover { get; init; }
    public Color? Dominant { get; init; }

    public string TrackKey => $"{Title}\n{Artist}";

    /// <summary>Uygulamalar konumu birkaç saniyede bir bildirir, aradaki süre burada hesaplanır.</summary>
    public TimeSpan PositionAt(DateTime utcNow)
    {
        var p = Playing ? Position + (utcNow - At) : Position;
        if (p < TimeSpan.Zero) p = TimeSpan.Zero;
        return Duration > TimeSpan.Zero && p > Duration ? Duration : p;
    }

    public string AppName
    {
        get
        {
            var name = AppId.Split('!')[0];
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(name);
            var package = name.IndexOf('_');
            if (package > 0) name = name[..package].Split('.')[^1];
            return name.Length == 0 ? "" : char.ToUpperInvariant(name[0]) + name[1..];
        }
    }
}

/// <summary>Windows'un medya oturumlarını izler: Spotify, tarayıcılar, VLC ve benzeri.</summary>
public sealed class MediaService : IDisposable
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(4);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<Session> _subscribed = [];
    private SessionManager? _manager;
    private Session? _session;
    private string _coverKey = "";
    private ImageSource? _cover;
    private Color? _dominant;
    private int _pending;
    private int _coverDirty;
    private volatile bool _running;

    public MediaState? State { get; private set; }
    public DateTime PausedAt { get; private set; } = DateTime.MinValue;

    public event Action? Changed;
    public event Action<MediaState>? TrackChanged;

    public void Start()
    {
        if (_running) return;
        _running = true;
        Safe.Forget("Medya oturumu başlatma", async () =>
        {
            _manager = await SessionManager.RequestAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
            _manager.SessionsChanged += OnSessionsChanged;
            _manager.CurrentSessionChanged += OnCurrentChanged;
            Subscribe();
            Request();
        });
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        Safe.Run("Medya oturumu durdurma", () =>
        {
            if (_manager is not null)
            {
                _manager.SessionsChanged -= OnSessionsChanged;
                _manager.CurrentSessionChanged -= OnCurrentChanged;
            }

            Unsubscribe();
        });
        _manager = null;
        _session = null;
        State = null;
        Changed?.Invoke();
    }

    /// <summary>Bazı uygulamalar olay göndermeyi atlar, arada bir elle bakmak için.</summary>
    public void Request()
    {
        if (!_running || Interlocked.Exchange(ref _pending, 1) == 1) return;
        Safe.Forget("Medya bilgisi okuma", () => Task.Run(async () =>
        {
            await _gate.WaitAsync();
            try
            {
                Interlocked.Exchange(ref _pending, 0);
                await RefreshAsync();
            }
            finally
            {
                _gate.Release();
            }
        }));
    }

    public void PlayPause() => Command("oynat/duraklat", s => s.TryTogglePlayPauseAsync().AsTask());
    public void Next() => Command("sonraki", s => s.TrySkipNextAsync().AsTask());
    public void Previous() => Command("önceki", s => s.TrySkipPreviousAsync().AsTask());
    public void Seek(TimeSpan to) => Command("sarma", s => s.TryChangePlaybackPositionAsync(to.Ticks).AsTask());

    public void ToggleShuffle() => Command("karıştırma", s =>
        s.TryChangeShuffleActiveAsync(!(State?.Shuffle ?? false)).AsTask());

    public void ToggleRepeat() => Command("tekrar", s => s.TryChangeAutoRepeatModeAsync(
        State?.Repeat == true ? MediaPlaybackAutoRepeatMode.None : MediaPlaybackAutoRepeatMode.List).AsTask());

    /// <summary>Çalan uygulamanın penceresini öne getirir.</summary>
    public void OpenSource()
    {
        if (State?.AppId is not { Length: > 0 } id) return;
        Safe.Run("Medya uygulamasını açma", () =>
        {
            var name = Path.GetFileNameWithoutExtension(id.Split('!')[0]);
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    if (process.MainWindowHandle == 0) continue;
                    if (Native.IsIconic(process.MainWindowHandle)) Native.ShowWindow(process.MainWindowHandle, 9);
                    Native.SetForegroundWindow(process.MainWindowHandle);
                    return;
                }
            }

            Shell.OpenApp(id);
        });
    }

    public void Dispose() => Stop();

    /// <summary>Geliştirici araçları için örnek veri.</summary>
    internal void Inject(MediaState? state)
    {
        State = state;
        Changed?.Invoke();
    }

    private void Command(string name, Func<Session, Task<bool>> action)
    {
        var session = _session;
        if (session is null) return;
        Safe.Forget("Medya komutu: " + name, async () =>
        {
            await action(session).WaitAsync(CallTimeout);
            Request();
        });
    }

    private void OnSessionsChanged(SessionManager sender, SessionsChangedEventArgs args)
    {
        Safe.Run("Medya oturumlarını yenileme", Subscribe);
        Request();
    }

    private void OnCurrentChanged(SessionManager sender, CurrentSessionChangedEventArgs args) => Request();
    private void OnPlayback(Session sender, PlaybackInfoChangedEventArgs args) => Request();
    private void OnTimeline(Session sender, TimelinePropertiesChangedEventArgs args) => Request();

    private void OnProperties(Session sender, MediaPropertiesChangedEventArgs args)
    {
        // Kapak resmi çoğu zaman şarkı adından biraz sonra gelir.
        Interlocked.Exchange(ref _coverDirty, 1);
        Request();
    }

    private void Subscribe()
    {
        lock (_subscribed)
        {
            Unsubscribe();
            if (_manager is null || !_running) return;
            foreach (var s in _manager.GetSessions())
            {
                s.PlaybackInfoChanged += OnPlayback;
                s.TimelinePropertiesChanged += OnTimeline;
                s.MediaPropertiesChanged += OnProperties;
                _subscribed.Add(s);
            }
        }
    }

    private void Unsubscribe()
    {
        lock (_subscribed)
        {
            foreach (var s in _subscribed)
            {
                try
                {
                    s.PlaybackInfoChanged -= OnPlayback;
                    s.TimelinePropertiesChanged -= OnTimeline;
                    s.MediaPropertiesChanged -= OnProperties;
                }
                catch
                {
                    // Kapanan uygulamanın oturumu artık geçersiz olabilir.
                }
            }

            _subscribed.Clear();
        }
    }

    private Session? Pick()
    {
        var manager = _manager;
        if (manager is null) return null;
        var current = manager.GetCurrentSession();
        if (current is not null && IsPlaying(current)) return current;
        return manager.GetSessions().FirstOrDefault(IsPlaying) ?? current;
    }

    private static bool IsPlaying(Session s)
    {
        try { return s.GetPlaybackInfo()?.PlaybackStatus == Playback.Playing; }
        catch { return false; }
    }

    private async Task RefreshAsync()
    {
        var session = Pick();
        _session = session;
        MediaState? next = null;
        if (session is not null)
        {
            try
            {
                next = await ReadAsync(session);
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or TimeoutException or FileNotFoundException)
            {
                // Uygulama tam o sırada kapandı ya da yanıt vermedi; bir sonraki olayda yeniden denenir.
                return;
            }
        }

        if (!_running) return;
        Ui.Post(() =>
        {
            if (!_running) return;
            var previous = State;
            if (previous?.Playing == true && next is not { Playing: true }) PausedAt = DateTime.UtcNow;
            State = next;
            Changed?.Invoke();
            if (next is { Playing: true } && previous?.TrackKey != next.TrackKey) TrackChanged?.Invoke(next);
        });
    }

    private async Task<MediaState?> ReadAsync(Session session)
    {
        var info = session.GetPlaybackInfo();
        if (info is null || info.PlaybackStatus is Playback.Closed or Playback.Stopped) return null;
        var properties = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(CallTimeout);
        if (properties is null || string.IsNullOrWhiteSpace(properties.Title)) return null;

        var key = $"{session.SourceAppUserModelId}\n{properties.Title}\n{properties.Artist}";
        if (Interlocked.Exchange(ref _coverDirty, 0) == 1 || key != _coverKey)
        {
            var (cover, dominant) = await CoverAsync(properties);
            if (cover is not null || key != _coverKey) (_cover, _dominant) = (cover, dominant);
            _coverKey = key;
        }

        var timeline = session.GetTimelineProperties();
        var controls = info.Controls;
        var updated = timeline.LastUpdatedTime.UtcDateTime;
        // Bazı tarayıcılar geçersiz (1601) tarih verir.
        if (updated.Year < 2000) updated = DateTime.UtcNow;
        return new MediaState(properties.Title.Trim(), (properties.Artist ?? "").Trim(),
            session.SourceAppUserModelId ?? "", info.PlaybackStatus == Playback.Playing)
        {
            CanNext = controls.IsNextEnabled,
            CanPrevious = controls.IsPreviousEnabled,
            CanSeek = controls.IsPlaybackPositionEnabled && timeline.EndTime > timeline.StartTime,
            Shuffle = controls.IsShuffleEnabled ? info.IsShuffleActive ?? false : null,
            Repeat = controls.IsRepeatEnabled ? info.AutoRepeatMode is not (null or MediaPlaybackAutoRepeatMode.None) : null,
            Position = timeline.Position - timeline.StartTime,
            Duration = timeline.EndTime - timeline.StartTime,
            At = updated,
            Cover = _cover,
            Dominant = _dominant,
        };
    }

    private static async Task<(ImageSource?, Color?)> CoverAsync(GlobalSystemMediaTransportControlsSessionMediaProperties properties)
    {
        if (properties.Thumbnail is null) return (null, null);
        try
        {
            using var stream = await properties.Thumbnail.OpenReadAsync().AsTask().WaitAsync(CallTimeout);
            if (stream.Size is 0 or > 20_000_000) return (null, null);
            using var memory = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(memory).WaitAsync(CallTimeout);
            var image = Images.Decode(memory, 320);
            return (image, image is null ? null : Images.Dominant(image));
        }
        catch (Exception)
        {
            return (null, null); // Kapaksız devam etmek hatadan iyidir.
        }
    }
}

public static class Images
{
    public static BitmapSource? Decode(Stream stream, int width)
    {
        try
        {
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelWidth = width;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or IOException
                                      or System.Runtime.InteropServices.COMException or OverflowException)
        {
            return null;
        }
    }

    public static Color? Dominant(BitmapSource source)
    {
        var small = new TransformedBitmap(source, new ScaleTransform(24.0 / source.PixelWidth, 24.0 / source.PixelHeight));
        var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);
        return Dominant(pixels);
    }

    /// <summary>Canlı renklere ağırlık vererek ortalama alır, siyah zeminde okunacak kadar aydınlatır.</summary>
    public static Color Dominant(ReadOnlySpan<byte> bgra)
    {
        double r = 0, g = 0, b = 0, total = 0;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            double pb = bgra[i], pg = bgra[i + 1], pr = bgra[i + 2];
            var max = Math.Max(pr, Math.Max(pg, pb));
            var min = Math.Min(pr, Math.Min(pg, pb));
            var saturation = max > 0 ? (max - min) / max : 0;
            var weight = 0.02 + saturation * saturation * (max / 255);
            r += pr * weight; g += pg * weight; b += pb * weight;
            total += weight;
        }

        if (total <= 0) return Colors.White;
        (r, g, b) = (r / total, g / total, b / total);
        var peak = Math.Max(r, Math.Max(g, b));
        if (peak < 190)
        {
            var lift = 190 / Math.Max(peak, 1);
            (r, g, b) = peak < 20 ? (190, 190, 190) : (r * lift, g * lift, b * lift);
        }

        return Color.FromRgb((byte)Math.Min(r, 255), (byte)Math.Min(g, 255), (byte)Math.Min(b, 255));
    }
}

public static class Shell
{
    public static void Open(string target) => Safe.Run("Açma: " + Path.GetFileName(target), () =>
    {
        using var _ = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    });

    public static void OpenApp(string appUserModelId) => Safe.Run("Uygulama açma", () =>
    {
        using var _ = Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { @"shell:AppsFolder\" + appUserModelId } });
    });

    public static void Reveal(string path) => Safe.Run("Klasörde gösterme", () =>
    {
        using var _ = Process.Start("explorer.exe", $"/select,\"{path}\"");
    });
}
