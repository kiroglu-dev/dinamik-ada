using System.Windows.Media;
using System.Windows.Threading;
using DinamikAda.Core;
using DinamikAda.Services;
using DinamikAda.UI;
using DinamikAda.UI.Mac;
using Microsoft.Win32;

namespace DinamikAda;

public enum AskResult { Answered, TimedOut }

/// <summary>Servisleri, kısa bilgileri ve ekranlardaki ada pencerelerini bir arada yönetir.</summary>
public sealed class IslandController : IDisposable
{
    public static readonly Color Green = Color.FromRgb(0x32, 0xD7, 0x4B);
    public static readonly Color Orange = Color.FromRgb(0xFF, 0x9F, 0x0A);
    public static readonly Color Red = Color.FromRgb(0xFF, 0x45, 0x3A);
    public static readonly Color Blue = Color.FromRgb(0x4C, 0x9D, 0xFF);

    private readonly List<IslandWindow> _windows = [];
    private readonly DispatcherTimer _second = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _hudTimer = new();
    private readonly DispatcherTimer _timerTick = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DispatcherTimer _wave = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Native.WinEventProc _foregroundProc;
    private nint _foregroundHook;
    private int _seconds;
    private bool _started;
    private (MonitorMode, AppLanguage, double) _layoutKey;
    private readonly List<AgentTask> _tasks = [];
    private readonly List<AgentQuestion> _questions = [];
    private const int MaxQuestions = 3;
    private readonly MacShell _mac;

    public IslandController(SettingsStore store)
    {
        Store = store;
        _mac = new MacShell(this);
        Bridge = new AgentBridge((client, tool, input, stop) => AgentTools.RunAsync(this, client, tool, input, stop));
        Timer = new TimerEngine(() => DateTime.UtcNow) { PomodoroLength = PomodoroLength };
        _foregroundProc = (_, _, _, _, _, _, _) => Ui.Post(OnForegroundChanged);

        _second.Tick += (_, _) => Safe.Run("Saniye döngüsü", OnSecond);
        _hudTimer.Tick += (_, _) => Safe.Run("Bilgi süresi", OnHudTimer);
        _timerTick.Tick += (_, _) => Safe.Run("Zamanlayıcı döngüsü", () =>
        {
            Timer.Tick();
            Ticked?.Invoke();
        });
        _wave.Tick += (_, _) => Safe.Run("Ses dalgası çizimi", () => Wave?.Invoke(Visualizer.Levels));

        Media.Changed += OnMediaChanged;
        Media.TrackChanged += OnTrackChanged;
        Audio.VolumeChangedExternally += () => OnLevel(Settings.VolumeHud, ShowVolume);
        Audio.MicMuteChanged += OnMicMute;
        Audio.OutputDeviceChanged += Visualizer.Restart;
        Brightness.ChangedExternally += () => OnLevel(Settings.BrightnessHud, ShowBrightness);
        Power.PlugChanged += OnPlug;
        Power.LowBattery += OnLowBattery;
        Bluetooth.DeviceChanged += OnBluetooth;
        Privacy.Changed += Refresh;
        Notifications.Received += OnToast;
        Timer.Changed += OnTimerChanged;
        Timer.Finished += OnTimerFinished;
        Clipboard.Copied += OnCopied;
        Connections.WatchChanged += OnWatchChanged;
        Connections.CalendarChanged += () => Calendar.Link(Connections.CalendarEvents, Connections.CalendarError);
        Store.Changed += OnSettingsChanged;
    }

    public SettingsStore Store { get; }
    public Settings Settings => Store.Current;
    public HudQueue Hud { get; } = new();
    public TimerEngine Timer { get; }
    public MediaService Media { get; } = new();
    public AudioService Audio { get; } = new();
    public VisualizerService Visualizer { get; } = new();
    public PowerService Power { get; } = new();
    public BrightnessService Brightness { get; } = new();
    public SystemOsdService SystemOsd { get; } = new();
    public BluetoothService Bluetooth { get; } = new();
    public PrivacyService Privacy { get; } = new();
    public NotificationService Notifications { get; } = new();
    public ShelfService Shelf { get; } = new();
    public CalendarService Calendar { get; } = new();
    public CameraService Camera { get; } = new();
    public SystemStats Stats { get; } = new();
    public ClipboardService Clipboard { get; } = new();
    public ConnectionService Connections { get; } = new();
    public AgentBridge Bridge { get; }
    internal MacShell Mac => _mac;

    /// <summary>Yapay zekânın en son haber verdiği iş.</summary>
    public AgentTask? Task => _tasks.MaxBy(t => t.At);
    public IReadOnlyList<IslandWindow> Windows => _windows;
    public nint FullscreenMonitor { get; private set; }

    /// <summary>Zamanlayıcı görünümleri için sık vuruş.</summary>
    public event Action? Ticked;

    /// <summary>Saat ve süre yazıları için saniyelik vuruş.</summary>
    public event Action? Second;
    public event Action<double[]>? Wave;
    public event Action<int>? OpenSettingsRequested;

    public void Start()
    {
        _started = true;
        Shelf.Load();
        Power.Poll();
        ApplyModules();
        RebuildWindows();
        Safe.Run("macOS görünümü", _mac.Apply);
        _second.Start();
        _foregroundHook = Native.SetWinEventHook(3, 3, 0, _foregroundProc, 0, 0, 0);
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.PowerModeChanged += OnPowerMode;
        SystemEvents.UserPreferenceChanged += OnPreference;
    }

    /// <summary>Ekran görüntüsü araçları için: servis başlatmadan tek pencere.</summary>
    internal IslandWindow StartPreview(MonitorInfo? monitor = null)
    {
        _layoutKey = LayoutKey();
        var window = new IslandWindow(this, monitor ?? Native.Monitors().First(m => m.Primary)) { IsPreview = true };
        _windows.Add(window);
        return window;
    }

    public void Dispose()
    {
        if (_started)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            SystemEvents.PowerModeChanged -= OnPowerMode;
            SystemEvents.UserPreferenceChanged -= OnPreference;
            if (_foregroundHook != 0) Native.UnhookWinEvent(_foregroundHook);
        }

        foreach (var timer in new[] { _second, _hudTimer, _timerTick, _wave }) timer.Stop();
        Safe.Run("macOS görünümü kapatma", _mac.Dispose);
        CloseWindows();
        foreach (var service in new IDisposable[] { Media, Visualizer, Audio, Brightness, SystemOsd, Bluetooth, Privacy, Notifications, Calendar, Camera, Clipboard, Connections, Bridge })
            Safe.Run("Kapatma: " + service.GetType().Name, service.Dispose);
    }

    internal void EmitWave(double[] levels) => Wave?.Invoke(levels);

    public event Action? OpenSetupRequested;
    public void OpenSetup() => OpenSetupRequested?.Invoke();

    /// <param name="section">Açılacak bölüm. Verilmezse en son bakılan.</param>
    public void OpenSettings(int section = -1) => OpenSettingsRequested?.Invoke(section);

    public (ActivityKind Primary, ActivityKind Secondary) Activity => Activities.Resolve(
        Media.State is not null, Media.State?.Playing == true, DateTime.UtcNow - Media.PausedAt, Timer.IsActive, Task is not null);

    /// <summary>Her yapay zekânın tek bir güncel işi olur. İş boşsa listeden kalkar.</summary>
    public void SetTask(string client, AgentTask? task)
    {
        _tasks.RemoveAll(t => t.Client == client);
        if (task is not null) _tasks.Add(task);
        Ticked?.Invoke();
        Refresh();
    }

    /// <summary>Ekranda duran soru. Birden çok soru varsa sırayla gösterilir.</summary>
    public AgentQuestion? Question => _questions.FirstOrDefault();

    /// <summary>Soruyu gösterip yanıtı bekler. Soran taraf giderse soru da kalkar.</summary>
    public async Task<AskResult> AskAsync(AgentQuestion question, CancellationToken stop)
    {
        if (_questions.Count >= MaxQuestions) throw new ToolException("Other questions are already waiting. Ask in the chat instead.");
        if (_windows.Count > 0 && !_windows.Any(w => w.IsOnScreen)) throw new ToolException("The island is hidden because a full-screen app is open. Ask in the chat instead.");
        _questions.Add(question);
        foreach (var window in _windows.ToArray()) window.MakeRoomForQuestion();
        Refresh();
        try
        {
            var left = question.Deadline - DateTime.UtcNow;
            await question.Answer.WaitAsync(left > TimeSpan.Zero ? left : TimeSpan.Zero, stop);
            return AskResult.Answered;
        }
        catch (TimeoutException)
        {
            return AskResult.TimedOut;
        }
        finally
        {
            _questions.Remove(question);
            // Soru dururken gelen bildirim okunmadan kaybolmasın.
            Hud.Hold(DateTime.UtcNow, 3);
            ScheduleHud();
            Refresh();
        }
    }

    public void OpenTab(IslandTab tab) => (_windows.FirstOrDefault(w => w.IsOnScreen) ?? _windows.FirstOrDefault())?.Open(tab);

    public void Show(Hud hud)
    {
        Hud.Push(hud, DateTime.UtcNow);
        ScheduleHud();
        Refresh();
    }

    public void DismissHud()
    {
        Hud.Dismiss(DateTime.UtcNow);
        ScheduleHud();
        Refresh();
    }

    public void HoldHud() => Hud.Hold(DateTime.UtcNow);

    public void ShowVolume()
    {
        var muted = Audio.Muted || Audio.Volume <= 0.001;
        Show(new Hud(HudKind.Level, "volume", Loc.T("Ses", "Volume"))
        {
            Glyph = VolumeGlyph(Audio.Volume, Audio.Muted),
            Level = muted ? 0 : Audio.Volume,
            Trailing = muted ? Loc.T("Kapalı", "Muted") : Loc.Percent(Audio.Volume),
            Duration = TimeSpan.FromSeconds(1.6),
        });
    }

    public void ShowBrightness() => Show(new Hud(HudKind.Level, "brightness", Loc.T("Parlaklık", "Brightness"))
    {
        Glyph = "\uE706",
        Level = Brightness.Level,
        Trailing = Loc.Percent(Brightness.Level),
        Duration = TimeSpan.FromSeconds(1.6),
    });

    public static string VolumeGlyph(double volume, bool muted) => muted || volume <= 0.001 ? "\uE74F" : volume switch
    {
        < 0.33 => "\uE993",
        < 0.66 => "\uE994",
        _ => "\uE995",
    };

    /// <summary>Bütün pencereler ne göstereceğine yeniden karar verir.</summary>
    public void Refresh()
    {
        foreach (var window in _windows.ToArray()) window.Evaluate();
    }

    private TimeSpan PomodoroLength(PomodoroPhase phase) => TimeSpan.FromMinutes(phase switch
    {
        PomodoroPhase.Work => Settings.PomodoroWork,
        PomodoroPhase.Break => Settings.PomodoroBreak,
        _ => Settings.PomodoroLongBreak,
    });

    private void ApplyModules()
    {
        if (!_started) return;
        var s = Settings;
        Safe.Run("Ses", Audio.Start);
        Toggle(s.MediaEnabled, Media.Start, Media.Stop);
        Safe.Run("Parlaklık", Brightness.Start);
        SystemOsd.Refresh(s.HideSystemOsd);
        Toggle(s.BluetoothHud, Bluetooth.Start, Bluetooth.Dispose);
        Toggle(s.PrivacyDots, Privacy.Start, Privacy.Dispose);
        Toggle(s.Notifications, Notifications.Start, Notifications.Dispose);
        Calendar.Configure(s.CalendarSource);
        Toggle(s.ClipboardEnabled, Clipboard.Start, Clipboard.Stop);
        Toggle(s.AgentEnabled, Bridge.Start, StopAgents);
        Safe.Run("MCP bağlantıları", () => Connections.Configure(s.Connections));
        UpdateWave();

        static void Toggle(bool on, Action start, Action stop) => Safe.Run("Modül", on ? start : stop);
    }

    private void StopAgents()
    {
        Bridge.Dispose();
        _tasks.Clear();
    }

    private (MonitorMode, AppLanguage, double) LayoutKey() => (Settings.Monitor, Settings.Language, Settings.Scale);

    private void OnSettingsChanged()
    {
        Loc.Apply(Settings.Language);
        ApplyModules();
        if (_layoutKey != LayoutKey()) RebuildWindows();
        else foreach (var window in _windows) window.ApplySettings();
        if (_started) Safe.Run("macOS görünümü", _mac.Apply);
        Refresh();
    }

    public void RebuildWindows()
    {
        if (!_started) return;
        CloseWindows();
        _layoutKey = LayoutKey();
        var monitors = Native.Monitors();
        if (monitors.Count == 0) return; // Ekran kapalıyken olabilir, açılınca olay yeniden gelir.
        var primary = monitors.FirstOrDefault(m => m.Primary) ?? monitors[0];
        IEnumerable<MonitorInfo> targets = Settings.Monitor switch
        {
            MonitorMode.All => monitors,
            MonitorMode.Cursor => [monitors.FirstOrDefault(m => m.Handle == Native.CursorMonitor()) ?? primary],
            _ => [primary],
        };
        foreach (var monitor in targets)
        {
            Safe.Run("Pencere açma", () =>
            {
                var window = new IslandWindow(this, monitor);
                _windows.Add(window);
                window.Show();
            });
        }

        Refresh();
    }

    private void CloseWindows()
    {
        foreach (var window in _windows) Safe.Run("Pencere kapatma", window.Close);
        _windows.Clear();
    }

    private void OnSecond()
    {
        _seconds++;
        Power.Poll();
        CheckFullscreen();
        Calendar.Poll();
        Connections.Poll();
        if (_tasks.RemoveAll(t => DateTime.UtcNow - t.At > AgentTask.Expiry) > 0) Refresh();
        if (_seconds % 5 == 0)
        {
            Media.Request();
            SystemOsd.Refresh(Settings.HideSystemOsd);
        }

        if (_seconds % 3 == 0) StayOnTop();
        _mac.OnSecond();
        if (Settings.Monitor == MonitorMode.Cursor) FollowCursor();
        Second?.Invoke();
        // Duraklatılan müziğin adadan çekilme anı için.
        if (Media.State is { Playing: false }) Refresh();
        UpdateWave();
    }

    private void FollowCursor()
    {
        if (_windows is not [var window] || window.IsBusy) return;
        var handle = Native.CursorMonitor();
        if (handle == 0 || handle == window.Monitor.Handle) return;
        if (Native.Monitors().FirstOrDefault(m => m.Handle == handle) is { } target) window.MoveTo(target);
    }

    private void OnForegroundChanged()
    {
        CheckFullscreen();
        StayOnTop();
        if (_mac.IsActive) _mac.OnForeground();
        _mac.Widgets.OnForeground();
    }

    private void StayOnTop()
    {
        foreach (var window in _windows) window.StayOnTop();
        _mac.Stack();
    }

    private void CheckFullscreen()
    {
        // Arama öndeyken altındaki tam ekran uygulama hâlâ tam ekrandır, çubuklar belirmesin.
        if (_mac.Overlay is not null) return;
        var full = Settings.HideInFullscreen || _mac.IsActive ? Native.FullscreenMonitor() : 0;
        _mac.Fullscreen(full);
        var monitor = Settings.HideInFullscreen ? full : 0;
        if (monitor == FullscreenMonitor) return;
        FullscreenMonitor = monitor;
        Refresh();
    }

    private void OnHudTimer()
    {
        if (Question is not null) HoldHud();
        var changed = Hud.Tick(DateTime.UtcNow);
        ScheduleHud();
        if (changed) Refresh();
    }

    private void ScheduleHud()
    {
        _hudTimer.Stop();
        if (Hud.Current is null) return;
        var wait = Hud.Until - DateTime.UtcNow;
        _hudTimer.Interval = wait > TimeSpan.FromMilliseconds(30) ? wait : TimeSpan.FromMilliseconds(30);
        _hudTimer.Start();
    }

    private void OnMediaChanged()
    {
        UpdateWave();
        Refresh();
    }

    private void UpdateWave()
    {
        if (!_started) return;
        var wanted = Settings.VisualizerEnabled && Media.State?.Playing == true && _windows.Any(w => w.IsOnScreen);
        Visualizer.Want(wanted);
        if (wanted && !_wave.IsEnabled) _wave.Start();
        if (!wanted && _wave.IsEnabled)
        {
            _wave.Stop();
            Wave?.Invoke(new double[VisualizerService.Bands]);
        }
    }

    private void OnTrackChanged(MediaState m)
    {
        if (!Settings.TrackChangeHud || Question is not null) return;
        Show(new Hud(HudKind.Track, "track", m.Title) { Subtitle = m.Artist, Image = m.Cover, Glyph = "\uE8D6" });
    }

    private void OnLevel(bool enabled, Action show)
    {
        // Soru varken düğmeler yerinden oynamasın; o sırada Windows'un kendi göstergesi görünür.
        if (!enabled || Question is not null) return;
        show();
        // Ada tam ekranda gizliyken Windows göstergesi kalsın, kullanıcı ikisinden de mahrum olmasın.
        if (_windows.Any(w => w.IsOnScreen)) SystemOsd.LevelShown();
    }

    private void OnMicMute() => Show(new Hud(HudKind.Power, "mic", Loc.T("Mikrofon", "Microphone"))
    {
        Glyph = Audio.MicMuted ? "\uF781" : "\uE720",
        Trailing = Audio.MicMuted ? Loc.T("Kapalı", "Muted") : Loc.T("Açık", "On"),
        Tint = Audio.MicMuted ? Red : Green,
        Duration = TimeSpan.FromSeconds(1.8),
    });

    private void OnPlug(bool plugged)
    {
        if (!Settings.PowerHud) return;
        Show(new Hud(HudKind.Power, "power", plugged ? Loc.T("Şarj oluyor", "Charging") : Loc.T("Pil kullanılıyor", "On battery"))
        {
            Glyph = plugged ? "\uE945" : "\uE83F",
            Trailing = Loc.Percent(Power.Ratio),
            Level = null,
            Tint = plugged ? Green : null,
        });
    }

    private void OnLowBattery(int percent)
    {
        if (!Settings.PowerHud) return;
        Show(new Hud(HudKind.Power, "power", Loc.T("Pil azalıyor", "Low battery"))
        {
            Glyph = "\uE851", Trailing = Loc.Percent(percent / 100.0), Tint = Red, Duration = TimeSpan.FromSeconds(5),
        });
    }

    private void OnBluetooth(BluetoothInfo d) => Show(new Hud(HudKind.Device, "bt:" + d.Name, d.Name)
    {
        Subtitle = d.Connected ? Loc.T("Bağlandı", "Connected") : Loc.T("Bağlantı kesildi", "Disconnected"),
        Glyph = "\uE702",
        Level = d.Battery / 100.0,
        Trailing = d.Battery is { } b ? Loc.Percent(b / 100.0) : null,
        Tint = d.Connected ? Blue : null,
        Duration = TimeSpan.FromSeconds(3),
    });

    private void OnToast(ToastInfo t)
    {
        var hidden = !Settings.NotificationContent;
        Show(new Hud(HudKind.Notification, "toast:" + t.Id, hidden ? t.App : t.Title)
        {
            Subtitle = hidden ? Loc.T("Yeni bildirim", "New notification") : t.Body,
            Trailing = hidden ? null : t.App,
            Image = t.Icon,
            Glyph = "\uEA8F",
            Duration = TimeSpan.FromSeconds(5),
            Click = t.AppId.Length == 0 ? null : () =>
            {
                Shell.OpenApp(t.AppId);
                Notifications.Dismiss(t.Id);
            },
        });
    }

    private void OnCopied(ClipEntry entry)
    {
        if (!Settings.ClipboardHud || Question is not null) return;
        Show(new Hud(HudKind.Clip, "clip", Loc.T("Kopyalandı", "Copied"))
        {
            Subtitle = entry.Preview,
            Image = entry.Thumbnail,
            Glyph = ClipGlyph(entry.Kind),
            Duration = TimeSpan.FromSeconds(1.8),
            Click = () => OpenTab(IslandTab.Clipboard),
        });
    }

    public static string ClipGlyph(ClipKind kind) => kind switch
    {
        ClipKind.Link => "\uE71B",
        ClipKind.Color => "\uE790",
        ClipKind.Image => "\uE8B9",
        ClipKind.Files => "\uE8A5",
        _ => "\uE8C8",
    };

    private void OnWatchChanged(ConnectionState connection, string line) =>
        Show(new Hud(HudKind.Notification, "mcp:" + connection.Config.Id, connection.Config.Name)
        {
            Subtitle = line,
            Glyph = "\uE774",
            Tint = Blue,
            Duration = TimeSpan.FromSeconds(5),
            Click = () => OpenTab(IslandTab.Agent),
        });

    private void OnTimerChanged()
    {
        if (Timer.IsRunning) _timerTick.Start();
        else _timerTick.Stop();
        Ticked?.Invoke();
        Refresh();
    }

    private void OnTimerFinished(TimerMode mode, PomodoroPhase phase)
    {
        if (Settings.TimerSound) PlayAlarm();
        var pomodoro = mode == TimerMode.Pomodoro;
        Show(new Hud(HudKind.Alarm, "alarm", !pomodoro ? Loc.T("Süre doldu", "Time's up")
            : phase == PomodoroPhase.Work ? Loc.T("Mola zamanı", "Time for a break") : Loc.T("Odaklanma zamanı", "Time to focus"))
        {
            Subtitle = pomodoro
                ? Loc.T($"Sıradaki: {Timer.Display}", $"Next: {Timer.Display}")
                : Loc.T("Zamanlayıcı bitti", "Timer finished"),
            Glyph = "\uE823",
            Tint = Orange,
            Duration = TimeSpan.FromSeconds(8),
        });
    }

    private static void PlayAlarm() => Safe.Forget("Alarm sesi", () => System.Threading.Tasks.Task.Run(() =>
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm01.wav");
        if (!File.Exists(file))
        {
            System.Media.SystemSounds.Exclamation.Play();
            return;
        }

        using var player = new System.Media.SoundPlayer(file);
        player.PlaySync();
    }));

    private void OnDisplayChanged(object? sender, EventArgs e) => Ui.Post(() =>
    {
        RebuildWindows();
        _mac.Rebuild();
    });

    private void OnPowerMode(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        Ui.Post(() =>
        {
            Media.Request();
            Visualizer.Restart();
            RebuildWindows();
            _mac.Rebuild();
        });
    }

    private void OnPreference(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.General) Ui.Post(_mac.RefreshWall);
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            Ui.Post(() => { foreach (var window in _windows) window.ApplySettings(); });
    }
}
