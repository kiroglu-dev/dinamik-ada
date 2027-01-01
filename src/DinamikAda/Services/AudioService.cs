using DinamikAda.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Dsp;
using NAudio.Wave;

namespace DinamikAda.Services;

/// <summary>
/// Ana ses ve mikrofon düzeyi. Core Audio nesneleri arayüz iş parçacığında kullanılamadığı için
/// bütün çağrılar arka planda, sırayla yapılır.
/// </summary>
public sealed class AudioService : IMMNotificationClient, IDisposable
{
    private readonly Lock _gate = new();
    private readonly Guid _own = Guid.NewGuid();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _output, _input;
    private bool _running;
    private int _reattach;

    public double Volume { get; private set; }
    public bool Muted { get; private set; }
    public bool MicMuted { get; private set; }
    public bool HasOutput { get; private set; }
    public bool HasMic { get; private set; }
    public string OutputName { get; private set; } = "";

    /// <summary>Herhangi bir değer değişti.</summary>
    public event Action? Changed;

    /// <summary>Ses düzeyi bu uygulamanın dışından değişti (klavye tuşu gibi).</summary>
    public event Action? VolumeChangedExternally;
    public event Action? MicMuteChanged;
    public event Action? OutputDeviceChanged;

    public void Start() => Background("Ses başlatma", () =>
    {
        if (_running) return;
        _running = true;
        _enumerator = new MMDeviceEnumerator();
        _enumerator.RegisterEndpointNotificationCallback(this);
        Attach();
    });

    public void Dispose()
    {
        lock (_gate)
        {
            if (!_running) return;
            _running = false;
            Safe.Run("Ses kapatma", () =>
            {
                Detach();
                _enumerator?.UnregisterEndpointNotificationCallback(this);
                _enumerator?.Dispose();
                _enumerator = null;
            });
        }
    }

    /// <summary>Geliştirici araçları için örnek veri.</summary>
    internal void Inject(double volume) => (Volume, HasOutput, HasMic) = (volume, true, true);

    public void SetVolume(double value)
    {
        value = Math.Clamp(value, 0, 1);
        Volume = value; // Arayüz beklemeden güncel değeri göstersin.
        Background("Ses ayarlama", () =>
        {
            if (_output?.AudioEndpointVolume is not { } v) return;
            v.MasterVolumeLevelScalar = (float)value;
            if (v.Mute && value > 0) v.Mute = false;
        });
    }

    public void ToggleMute() => Background("Sessize alma", () =>
    {
        if (_output?.AudioEndpointVolume is { } v) v.Mute = !v.Mute;
    });

    public void ToggleMic() => Background("Mikrofonu kapatma", () =>
    {
        if (_input?.AudioEndpointVolume is { } v) v.Mute = !v.Mute;
    });

    private void Background(string what, Action action) => Task.Run(() =>
    {
        lock (_gate) Safe.Run(what, action);
    });

    private void Attach()
    {
        Detach();
        if (!_running || _enumerator is null) return;
        _output = Default(DataFlow.Render);
        _input = Default(DataFlow.Capture);

        if (_output is not null)
        {
            var v = _output.AudioEndpointVolume;
            v.NotificationGuid = _own;
            v.OnVolumeNotification += OnOutput;
            (Volume, Muted) = (v.MasterVolumeLevelScalar, v.Mute);
            OutputName = Name(_output);
        }

        if (_input is not null)
        {
            var v = _input.AudioEndpointVolume;
            v.OnVolumeNotification += OnInput;
            MicMuted = v.Mute;
        }

        (HasOutput, HasMic) = (_output is not null, _input is not null);
        Ui.Post(() => Changed?.Invoke());
    }

    private void Detach()
    {
        foreach (var (device, handler) in new[] { (_output, (AudioEndpointVolumeNotificationDelegate)OnOutput), (_input, OnInput) })
        {
            if (device is null) continue;
            try
            {
                device.AudioEndpointVolume.OnVolumeNotification -= handler;
                device.Dispose();
            }
            catch (Exception)
            {
                // Çıkarılmış aygıtın kapatılması hata verebilir, zararsızdır.
            }
        }

        _output = _input = null;
    }

    private MMDevice? Default(DataFlow flow)
    {
        try
        {
            return _enumerator!.HasDefaultAudioEndpoint(flow, Role.Multimedia)
                ? _enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia) : null;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    private static string Name(MMDevice device)
    {
        try { return device.FriendlyName; }
        catch (Exception) { return ""; }
    }

    private void OnOutput(AudioVolumeNotificationData data)
    {
        var external = data.EventContext != _own;
        Ui.Post(() =>
        {
            var changed = Math.Abs(Volume - data.MasterVolume) > 0.001 || Muted != data.Muted;
            (Volume, Muted) = (data.MasterVolume, data.Muted);
            Changed?.Invoke();
            // Ses sonuna dayanınca da tuşa basıldığı görülsün diye değişmese bile göster.
            if (external && (changed || data.MasterVolume is <= 0.001f or >= 0.999f)) VolumeChangedExternally?.Invoke();
        });
    }

    private void OnInput(AudioVolumeNotificationData data) => Ui.Post(() =>
    {
        if (MicMuted == data.Muted) return;
        MicMuted = data.Muted;
        Changed?.Invoke();
        MicMuteChanged?.Invoke();
    });

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (role == Role.Multimedia) Reattach();
    }

    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState) => Reattach();
    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId) { }
    void IMMNotificationClient.OnDeviceRemoved(string deviceId) { }
    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    /// <summary>Kulaklık takılınca art arda gelen olayları tek yeniden bağlanmaya indirger.</summary>
    private void Reattach()
    {
        if (Interlocked.Exchange(ref _reattach, 1) == 1) return;
        Safe.Forget("Ses aygıtı değişimi", async () =>
        {
            await Task.Delay(400);
            Interlocked.Exchange(ref _reattach, 0);
            var before = OutputName;
            await Task.Run(() =>
            {
                lock (_gate) Safe.Run("Ses aygıtına bağlanma", Attach);
            });
            if (before != OutputName) Ui.Post(() => OutputDeviceChanged?.Invoke());
        });
    }
}

/// <summary>Ses örneklerini birkaç frekans bandının 0..1 arası yüksekliğine çevirir.</summary>
public sealed class SpectrumAnalyzer(int bands)
{
    private const int Log2 = 10;
    private const int Size = 1 << Log2;
    private readonly Complex[] _fft = new Complex[Size];
    private readonly float[] _samples = new float[Size];
    private readonly double[] _levels = new double[bands];
    private double _peak = 0.02;
    private int _filled;

    public double[] Snapshot()
    {
        lock (_levels) return [.. _levels];
    }

    public void Clear()
    {
        lock (_levels) Array.Clear(_levels);
        _filled = 0;
    }

    public void Add(float sample, int sampleRate)
    {
        _samples[_filled++] = sample;
        if (_filled < Size) return;
        _filled = 0;
        Compute(sampleRate);
    }

    private void Compute(int rate)
    {
        for (var i = 0; i < Size; i++)
        {
            _fft[i].X = (float)(_samples[i] * FastFourierTransform.HannWindow(i, Size));
            _fft[i].Y = 0;
        }

        FastFourierTransform.FFT(true, Log2, _fft);

        const double low = 60, high = 9000;
        var raw = new double[bands];
        var next = 1;
        for (var band = 0; band < bands; band++)
        {
            var to = low * Math.Pow(high / low, (double)(band + 1) / bands);
            var first = next; // Bantlar çakışmasın ki bir ses tek çubukta görünsün.
            var last = Math.Clamp((int)(to * Size / rate), first, Size / 2 - 1);
            next = Math.Min(last + 1, Size / 2 - 1);
            double sum = 0;
            for (var i = first; i <= last; i++) sum += Math.Sqrt(_fft[i].X * _fft[i].X + _fft[i].Y * _fft[i].Y);
            // Tiz seslerin enerjisi düşüktür, göze dengeli gelmesi için güçlendirilir.
            raw[band] = sum / Math.Sqrt(last - first + 1) * (1 + band * 0.55);
        }

        // Kısık seste de hareket görünsün diye son tepe değerine göre ölçekle.
        _peak = Math.Max(Math.Max(raw.Max(), _peak * 0.985), 0.004);
        lock (_levels)
        {
            for (var i = 0; i < bands; i++)
            {
                var level = Math.Clamp(Math.Sqrt(raw[i] / _peak), 0, 1);
                if (!double.IsFinite(level)) level = 0;
                _levels[i] += (level - _levels[i]) * (level > _levels[i] ? 0.65 : 0.28);
            }
        }
    }
}

/// <summary>
/// Hoparlöre giden sesi dinleyip ses dalgasını besler. Yalnızca müzik çalarken çalışır,
/// hiçbir ses kaydedilmez.
/// </summary>
public sealed class VisualizerService : IDisposable
{
    public const int Bands = 6;
    private readonly Lock _gate = new();
    private readonly SpectrumAnalyzer _analyzer = new(Bands);
    private WasapiLoopbackCapture? _capture;
    private bool _wanted;
    private DateTime _retryAfter;

    public double[] Levels => _analyzer.Snapshot();

    public void Want(bool wanted)
    {
        if (_wanted == wanted && (!wanted || _capture is not null || DateTime.UtcNow < _retryAfter)) return;
        _wanted = wanted;
        Task.Run(() =>
        {
            lock (_gate) Safe.Run("Ses dalgası", Apply);
        });
    }

    /// <summary>Çıkış aygıtı değiştiğinde yeni aygıtı dinlemeye geçer.</summary>
    public void Restart() => Task.Run(() =>
    {
        lock (_gate)
        {
            Safe.Run("Ses dalgası yenileme", () =>
            {
                Close();
                Apply();
            });
        }
    });

    public void Dispose()
    {
        _wanted = false;
        lock (_gate) Safe.Run("Ses dalgası kapatma", Close);
    }

    private void Apply()
    {
        if (!_wanted)
        {
            Close();
            return;
        }

        if (_capture is not null) return;
        _retryAfter = DateTime.UtcNow.AddSeconds(10);
        var capture = new WasapiLoopbackCapture();
        capture.DataAvailable += OnData;
        capture.RecordingStopped += OnStopped;
        capture.StartRecording();
        _capture = capture;
    }

    private void Close()
    {
        if (_capture is not { } capture) return;
        _capture = null;
        capture.DataAvailable -= OnData;
        capture.RecordingStopped -= OnStopped;
        capture.Dispose();
        _analyzer.Clear();
    }

    private void OnStopped(object? sender, StoppedEventArgs e) => Task.Run(() =>
    {
        lock (_gate)
        {
            if (!ReferenceEquals(sender, _capture)) return;
            Safe.Run("Ses dalgası durdu", Close);
            _retryAfter = DateTime.UtcNow.AddSeconds(3);
        }
    });

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (sender is not WasapiLoopbackCapture { WaveFormat: { } format } || e.BytesRecorded == 0) return;
        var channels = format.Channels;
        var frame = format.BlockAlign;
        if (format.BitsPerSample != 32 || channels < 1) return;
        for (var at = 0; at + frame <= e.BytesRecorded; at += frame)
        {
            var sample = BitConverter.ToSingle(e.Buffer, at);
            if (channels > 1) sample = (sample + BitConverter.ToSingle(e.Buffer, at + 4)) / 2;
            _analyzer.Add(float.IsFinite(sample) ? sample : 0, format.SampleRate);
        }
    }
}
