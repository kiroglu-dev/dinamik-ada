using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using DinamikAda.Core;
using Microsoft.Win32;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace DinamikAda.Services;

/// <summary>Pil ve şarj durumu.</summary>
public sealed class PowerService
{
    private static readonly int[] Warnings = [20, 10, 5];
    private bool _initialized;

    public bool HasBattery { get; private set; }
    public bool PluggedIn { get; private set; }
    public int Percent { get; private set; } = 100;
    public double Ratio => Percent / 100.0;

    public event Action? Changed;
    public event Action<bool>? PlugChanged;
    public event Action<int>? LowBattery;

    public void Poll()
    {
        if (!Native.GetSystemPowerStatus(out var s)) return;
        // 128: pil yok, 255: bilinmiyor
        Apply(s.BatteryFlag is not (128 or 255) && s.BatteryLifePercent <= 100, s.ACLineStatus == 1, s.BatteryLifePercent);
    }

    internal void Apply(bool hasBattery, bool plugged, int percent)
    {
        if (!hasBattery) percent = 100;
        var (oldPlugged, oldPercent, first) = (PluggedIn, Percent, !_initialized);
        if (!first && hasBattery == HasBattery && plugged == oldPlugged && percent == oldPercent) return;
        (HasBattery, PluggedIn, Percent, _initialized) = (hasBattery, plugged, percent, true);
        Changed?.Invoke();
        if (first || !hasBattery) return;
        if (plugged != oldPlugged) PlugChanged?.Invoke(plugged);
        else if (!plugged && Warnings.Any(w => oldPercent > w && percent <= w)) LowBattery?.Invoke(percent);
    }
}

/// <summary>
/// Ada ses veya parlaklığı gösterirken Windows'un aynı bilgiyi veren küçük penceresini kapatır.
/// Kalıcı bir değişiklik yapmaz: yalnızca o an açılan pencere gizlenir, uygulama kapanınca her şey eskisi gibidir.
/// </summary>
public sealed class SystemOsdService : IDisposable
{
    private const uint ObjectShow = 0x8002;
    private static readonly TimeSpan Together = TimeSpan.FromMilliseconds(350);
    private readonly Native.WinEventProc _proc; // Alan olarak tutulmazsa çöp toplayıcı geri çağrıyı silebilir.
    private nint _hook, _shown;
    private uint _shell;
    private DateTime _shownAt, _levelAt;

    public SystemOsdService() => _proc = OnShow;

    /// <summary>Gezgin yeniden başlarsa yeni sürecine bağlanır. Arayüz iş parçacığından çağrılmalıdır.</summary>
    public void Refresh(bool enabled)
    {
        uint shell = 0;
        if (enabled) Native.GetWindowThreadProcessId(Native.GetShellWindow(), out shell);
        if (shell == _shell) return;
        Dispose();
        _shell = shell;
        if (shell != 0) _hook = Native.SetWinEventHook(ObjectShow, ObjectShow, 0, _proc, shell, 0, 0);
    }

    /// <summary>Ada aynı düzeyi gösterdi; pencere biraz önce açıldıysa ya da birazdan açılacaksa gizle.</summary>
    public void LevelShown()
    {
        _levelAt = DateTime.UtcNow;
        if (_shown != 0 && _levelAt - _shownAt < Together) Hide(_shown);
    }

    public void Dispose()
    {
        if (_hook != 0) Native.UnhookWinEvent(_hook);
        (_hook, _shell, _shown) = (0, 0, 0);
    }

    private void OnShow(nint hook, uint ev, nint hwnd, int obj, int child, uint thread, uint time) => Safe.Run("Windows göstergesi", () =>
    {
        if (obj != 0 || hwnd == 0 || !IsLevelIndicator(hwnd)) return;
        (_shown, _shownAt) = (hwnd, DateTime.UtcNow);
        if (_shownAt - _levelAt < Together) Hide(hwnd);
    });

    /// <summary>Aynı pencere sınıfını Alt+Tab da kullanır; gösterge alt ortadaki küçük olandır.</summary>
    private static bool IsLevelIndicator(nint hwnd)
    {
        if (Native.ClassName(hwnd) != "XamlExplorerHostIslandWindow" || !Native.GetWindowRect(hwnd, out var r)) return false;
        var handle = Native.MonitorFromWindow(hwnd, 2);
        if (Native.Monitors().FirstOrDefault(m => m.Handle == handle) is not { } m) return false;
        return r.Bottom - r.Top <= 130 * m.Scale && r.Right - r.Left <= 460 * m.Scale
               && Math.Abs((r.Left + r.Right) / 2 - (m.X + m.Width / 2)) < m.Width / 20
               && r.Top > m.Y + m.Height * 0.65;
    }

    private void Hide(nint hwnd)
    {
        _shown = 0;
        Native.ShowWindow(hwnd, 0);
    }
}

/// <summary>Dizüstü ekranının parlaklığı. Harici monitörlerin çoğu bunu desteklemez.</summary>
public sealed class BrightnessService : IDisposable
{
    private ManagementEventWatcher? _watcher;
    private DateTime _ignoreUntil;
    private int _pending = -1;
    private int _writing;

    public bool Supported { get; private set; }
    public double Level { get; private set; }

    public event Action? Changed;
    public event Action? ChangedExternally;

    public void Start()
    {
        if (_watcher is not null) return;
        Safe.Forget("Parlaklık başlatma", () => Task.Run(() =>
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE");
                using var results = searcher.Get();
                foreach (var item in results)
                {
                    using (item) Level = Convert.ToInt32(item["CurrentBrightness"]) / 100.0;
                    Supported = true;
                    break;
                }

                if (!Supported) return;
                _watcher = new ManagementEventWatcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessEvent");
                _watcher.EventArrived += OnEvent;
                _watcher.Start();
                Ui.Post(() => Changed?.Invoke());
            }
            catch (ManagementException)
            {
                Supported = false; // Masaüstü bilgisayarlarda bu sınıf bulunmaz.
            }
        }));
    }

    /// <summary>Geliştirici araçları için örnek veri.</summary>
    internal void Inject(double level) => (Level, Supported) = (level, true);

    public void Set(double level)
    {
        if (!Supported) return;
        Level = Math.Clamp(level, 0.01, 1);
        _ignoreUntil = DateTime.UtcNow.AddSeconds(1);
        Interlocked.Exchange(ref _pending, (int)Math.Round(Level * 100));
        if (Interlocked.Exchange(ref _writing, 1) == 1) return;
        // WMI yavaştır: sürüklerken yalnızca son değer yazılır.
        Safe.Forget("Parlaklık ayarlama", () => Task.Run(() =>
        {
            try
            {
                int value;
                while ((value = Interlocked.Exchange(ref _pending, -1)) >= 0)
                {
                    using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE");
                    using var results = searcher.Get();
                    foreach (ManagementObject item in results)
                        using (item) item.InvokeMethod("WmiSetBrightness", [1u, (byte)value]);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _writing, 0);
            }
        }));
    }

    public void Dispose()
    {
        if (_watcher is not { } w) return;
        _watcher = null;
        Safe.Run("Parlaklık kapatma", () =>
        {
            w.EventArrived -= OnEvent;
            w.Stop();
            w.Dispose();
        });
    }

    private void OnEvent(object sender, EventArrivedEventArgs e) => Safe.Run("Parlaklık olayı", () =>
    {
        var level = Convert.ToInt32(e.NewEvent["Brightness"]) / 100.0;
        e.NewEvent.Dispose();
        Ui.Post(() =>
        {
            if (DateTime.UtcNow < _ignoreUntil) return;
            var moved = Math.Abs(level - Level) > 0.005;
            Level = level;
            Changed?.Invoke();
            if (moved) ChangedExternally?.Invoke();
        });
    });
}

public sealed record BluetoothInfo(string Name, bool Connected, int? Battery);

/// <summary>Bluetooth aygıtı bağlanınca ve ayrılınca haber verir.</summary>
public sealed class BluetoothService : IDisposable
{
    private const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string ContainerKey = "System.Devices.Aep.ContainerId";
    private readonly List<DeviceWatcher> _watchers = [];
    private readonly Dictionary<string, string> _names = [];
    private readonly Dictionary<string, DateTime> _recent = [];

    public event Action<BluetoothInfo>? DeviceChanged;

    public void Start()
    {
        if (_watchers.Count > 0) return;
        Watch(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
        Watch(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers)
        {
            Safe.Run("Bluetooth kapatma", () =>
            {
                if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) watcher.Stop();
            });
        }

        _watchers.Clear();
    }

    private void Watch(string selector)
    {
        var watcher = DeviceInformation.CreateWatcher(selector, [ContainerKey], DeviceInformationKind.AssociationEndpoint);
        var ready = false;
        watcher.Added += (_, device) =>
        {
            lock (_names) _names[device.Id] = device.Name;
            if (ready && !string.IsNullOrWhiteSpace(device.Name)) Safe.Forget("Bluetooth bağlantısı", () => ConnectedAsync(device));
        };
        watcher.Removed += (_, update) =>
        {
            string? name;
            lock (_names) _names.Remove(update.Id, out name);
            if (!string.IsNullOrWhiteSpace(name)) Raise(new BluetoothInfo(name, false, null));
        };
        watcher.Updated += (_, _) => { }; // Dinleyicisi yoksa Windows kaldırma olaylarını geciktirebiliyor.
        watcher.EnumerationCompleted += (_, _) => ready = true;
        watcher.Start();
        _watchers.Add(watcher);
    }

    private async Task ConnectedAsync(DeviceInformation device)
    {
        // Pil bilgisi bağlantıdan hemen sonra hazır olmuyor.
        await Task.Delay(1500);
        int? battery = null;
        try { battery = await BatteryAsync(device); }
        catch (Exception e) { Log.Error("Bluetooth pili okunamadı", e); }
        Raise(new BluetoothInfo(device.Name, true, battery));
    }

    private static async Task<int?> BatteryAsync(DeviceInformation device)
    {
        if (!device.Properties.TryGetValue(ContainerKey, out var value) || value is not Guid container) return null;
        var nodes = await DeviceInformation.FindAllAsync(
            $"System.Devices.ContainerId:=\"{{{container}}}\"", [BatteryKey], DeviceInformationKind.Device);
        foreach (var node in nodes)
            if (node.Properties.TryGetValue(BatteryKey, out var level) && level is byte b and <= 100) return b;
        return null;
    }

    /// <summary>Kulaklıklar hem klasik hem LE olarak görünür, aynı bilgiyi iki kez gösterme.</summary>
    private void Raise(BluetoothInfo info)
    {
        lock (_recent)
        {
            var key = $"{info.Name}|{info.Connected}";
            if (_recent.TryGetValue(key, out var at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(6)) return;
            _recent[key] = DateTime.UtcNow;
        }

        Ui.Post(() => DeviceChanged?.Invoke(info));
    }
}

/// <summary>Mikrofonu veya kamerayı o anda hangi uygulamanın kullandığını Windows'un kendi kaydından okur.</summary>
public sealed class PrivacyService : IDisposable
{
    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
    private static readonly string OwnKey = (Environment.ProcessPath ?? "").Replace('\\', '#');
    private Timer? _timer;
    private int _busy;

    public string? MicrophoneApp { get; private set; }
    public string? CameraApp { get; private set; }

    public event Action? Changed;

    public void Start() => _timer ??= new Timer(_ => Poll(), null, 1000, 2000);

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
        (MicrophoneApp, CameraApp) = (null, null);
    }

    private void Poll()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var (mic, cam) = (InUse("microphone"), InUse("webcam"));
            if (mic == MicrophoneApp && cam == CameraApp) return;
            Ui.Post(() =>
            {
                if (_timer is null) return;
                (MicrophoneApp, CameraApp) = (mic, cam);
                Changed?.Invoke();
            });
        }
        catch (Exception e)
        {
            Log.Error("Gizlilik durumu okunamadı", e);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private static string? InUse(string capability)
    {
        using var root = Registry.CurrentUser.OpenSubKey(Store + capability);
        if (root is null) return null;
        foreach (var name in root.GetSubKeyNames())
        {
            if (name == "NonPackaged")
            {
                using var desktop = root.OpenSubKey(name);
                foreach (var app in desktop?.GetSubKeyNames() ?? [])
                    if (!app.Equals(OwnKey, StringComparison.OrdinalIgnoreCase) && Active(desktop!, app))
                        return Path.GetFileNameWithoutExtension(app.Replace('#', '\\'));
            }
            else if (Active(root, name))
            {
                return name.Split('_')[0].Split('.')[^1];
            }
        }

        return null;
    }

    private static bool Active(RegistryKey parent, string name)
    {
        using var key = parent.OpenSubKey(name);
        return key?.GetValue("LastUsedTimeStop") is long stop && stop == 0
               && key.GetValue("LastUsedTimeStart") is long start && start != 0;
    }
}

public readonly record struct SystemSample(double Cpu, double Memory, double MemoryUsedGb, double MemoryTotalGb, double DownBytes, double UpBytes);

/// <summary>İşlemci, bellek ve ağ kullanımı. Yalnızca sistem sekmesi açıkken örnek alınır.</summary>
public sealed class SystemStats
{
    private long _idle, _total, _down, _up;
    private DateTime _at;

    public SystemSample Sample()
    {
        double cpu = 0, down = 0, up = 0;
        if (Native.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var total = kernel + user; // Çekirdek süresi boşta geçen süreyi de içerir.
            if (_total != 0 && total > _total) cpu = Math.Clamp(1 - (double)(idle - _idle) / (total - _total), 0, 1);
            (_idle, _total) = (idle, total);
        }

        var memory = new Native.MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        Native.GlobalMemoryStatusEx(ref memory);
        const double gb = 1024 * 1024 * 1024;

        var (received, sent) = Network();
        var now = DateTime.UtcNow;
        var seconds = (now - _at).TotalSeconds;
        if (_at != default && seconds is > 0 and < 10)
        {
            down = Math.Max(0, received - _down) / seconds;
            up = Math.Max(0, sent - _up) / seconds;
        }

        (_down, _up, _at) = (received, sent, now);
        return new SystemSample(cpu, memory.MemoryLoad / 100.0,
            (memory.TotalPhys - memory.AvailPhys) / gb, memory.TotalPhys / gb, down, up);
    }

    private static (long, long) Network()
    {
        long down = 0, up = 0;
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                // Sanal anahtarlar aynı trafiği ikinci kez saymasın.
                if (n.OperationalStatus != OperationalStatus.Up || n.GetIPProperties().GatewayAddresses.Count == 0) continue;
                var s = n.GetIPStatistics();
                down += s.BytesReceived;
                up += s.BytesSent;
            }
        }
        catch (NetworkInformationException)
        {
        }

        return (down, up);
    }
}
