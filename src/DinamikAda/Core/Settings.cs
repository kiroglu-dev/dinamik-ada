using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DinamikAda.Core;

public enum IslandMode { Island, Notch, Drop, Line, Card }
public enum IslandTheme { Black, Graphite, Light, Glass, Accent, Album }
public enum MotionStyle { Smooth, Lively, Reduced }
public enum IdleContent { Empty, Clock, ClockDate, Battery }
public enum MonitorMode { Primary, Cursor, All }
public enum ExpandTrigger { Hover, Click }
public enum HorizontalPlace { Left, Center, Right }
public enum SearchKey { Off, AltSpace, CtrlSpace }
public enum AppLanguage { Auto, Turkish, English }

public sealed class Settings
{
    // Tasarım
    public IslandMode Mode { get; set; } = IslandMode.Island;
    public IslandTheme Theme { get; set; } = IslandTheme.Black;
    public MotionStyle Motion { get; set; } = MotionStyle.Lively;
    public IdleContent Idle { get; set; } = IdleContent.Clock;
    public HorizontalPlace Place { get; set; } = HorizontalPlace.Center;
    public double Scale { get; set; } = 1.0;
    public double Opacity { get; set; } = 1.0;
    public double TopGap { get; set; } = 8;
    public double IdleWidth { get; set; } = 124;
    public double Roundness { get; set; } = 1.0;

    /// <summary>Çentik modunda sağa ve sola eklenen genişlik (her yan için).</summary>
    public double NotchExtra { get; set; } = 24;

    /// <summary>Çentik ve Damla biçiminde üst kenara akan kıvrımların büyüklüğü.</summary>
    public double NotchFlare { get; set; } = 1;

    /// <summary>Üst bar açıkken kapalı çentiğin bardan ne kadar uzun (+) veya kısa (-) olduğu.</summary>
    public double NotchOffset { get; set; } = -2;
    public bool Shadow { get; set; } = true;
    public bool Border { get; set; } = true;

    // Davranış
    public ExpandTrigger Trigger { get; set; } = ExpandTrigger.Hover;
    public int HoverDelayMs { get; set; } = 180;
    public MonitorMode Monitor { get; set; } = MonitorMode.Primary;
    public bool HideInFullscreen { get; set; } = true;
    public bool AutoHideIdle { get; set; }
    public bool ScrollVolume { get; set; } = true;
    public AppLanguage Language { get; set; } = AppLanguage.Auto;
    
    /// <summary>Kapalıyken çizim işlemciyle yapılır: bu boyutta eşit akıcı, sürücü hatalarından etkilenmez.</summary>
    public bool HardwareRendering { get; set; }

    // Modüller
    public bool MediaEnabled { get; set; } = true;
    public bool TrackChangeHud { get; set; } = true;
    public bool VisualizerEnabled { get; set; } = true;
    public bool VolumeHud { get; set; } = true;
    public bool HideSystemOsd { get; set; } = true;
    public bool BrightnessHud { get; set; } = true;
    public bool PowerHud { get; set; } = true;
    public bool BluetoothHud { get; set; } = true;
    public bool PrivacyDots { get; set; } = true;
    public bool Notifications { get; set; }
    public bool NotificationContent { get; set; } = true;
    public bool ShelfEnabled { get; set; } = true;
    public bool ShelfRemoveAfterDrag { get; set; } = true;
    public bool MirrorEnabled { get; set; } = true;
    public bool ClipboardEnabled { get; set; } = true;
    public bool ClipboardHud { get; set; } = true;

    // macOS görünümü
    public bool MacMenuBar { get; set; }
    public double MenuBarHeight { get; set; } = 32;
    public bool MenuBarBatteryPercent { get; set; } = true;

    public BarSettings Bar { get; set; } = new();

    /// <summary>Menü çubuğundaki arama uygulamanın kendi aramasını açar, kapalıyken Windows aramasını.</summary>
    public bool MacSearch { get; set; } = true;
    public SearchKey SearchKey { get; set; } = SearchKey.Off;

    /// <summary>Dock'taki uygulamalar simgesi uygulamanın kendi ekranını açar, kapalıyken Başlat menüsünü.</summary>
    public bool MacLaunchpad { get; set; } = true;
    public List<string> LaunchpadHidden { get; set; } = [];

    public bool MacWidgets { get; set; }

    /// <summary>Boşsa (null) ilk açılışta örnek bir düzen kurulur.</summary>
    public List<DesktopWidget>? Widgets { get; set; }
    public double WidgetScale { get; set; } = 1;
    public string WeatherCity { get; set; } = "";

    /// <summary>Fare sağ alt köşeye gidince masaüstü gösterilsin mi?</summary>
    public bool DesktopCorner { get; set; }

    public bool MacDock { get; set; }
    public double DockSize { get; set; } = 52;

    /// <summary>İmlecin altındaki simgenin kaç katına çıkacağı. 1 ise büyütme yoktur.</summary>
    public double DockMagnify { get; set; } = 1.5;
    public bool DockAutoHide { get; set; }

    /// <summary>Dock açıkken Windows görev çubuğu gizlensin mi?</summary>
    public bool HideTaskbar { get; set; } = true;

    /// <summary>Boşsa (null) Dock ilk açılışta görev çubuğuna sabitlenmiş uygulamaları alır.</summary>
    public List<DockPin>? DockPins { get; set; }

    /// <summary>Menü çubuğu kapatılınca geri dönülecek ada görünümü.</summary>
    public IslandMode? ModeBeforeMac { get; set; }
    public IdleContent? IdleBeforeMac { get; set; }

    // Yapay zekâ
    /// <summary>Claude ve ChatGPT gibi uygulamalar MCP ile adaya yazabilsin mi?</summary>
    public bool AgentEnabled { get; set; }
    public List<McpConnection> Connections { get; set; } = [];

    // Zamanlayıcı
    public int PomodoroWork { get; set; } = 25;
    public int PomodoroBreak { get; set; } = 5;
    public int PomodoroLongBreak { get; set; } = 15;
    public bool TimerSound { get; set; } = true;

    // Takvim adresi gizli bir bağlantı olabildiği için diskte şifreli durur.
    public string CalendarSecret { get; set; } = "";

    public bool FirstRunDone { get; set; }

    /// <summary>Menü çubuğu adanın görünümünü MacBook çentiğine çevirir, kapanınca eskisine döndürür.</summary>
    public void SetMenuBar(bool on)
    {
        if (on == MacMenuBar) return;
        MacMenuBar = on;
        if (on)
        {
            (ModeBeforeMac, IdleBeforeMac) = (Mode, Idle);
            (Mode, Idle) = (IslandMode.Notch, IdleContent.Empty); // Saat zaten çubukta durur.
            return;
        }

        (Mode, Idle) = (ModeBeforeMac ?? Mode, IdleBeforeMac ?? Idle);
        (ModeBeforeMac, IdleBeforeMac) = (null, null);
    }

    /// <summary>Menü çubuğu varken ada ortada durur, yoksa menülerin üstünü örterdi.</summary>
    [JsonIgnore]
    public HorizontalPlace IslandPlace => MacMenuBar ? HorizontalPlace.Center : Place;

    /// <summary>Üst bar sayfasındaki görünüm seçimlerini başa döndürür; bar açıksa açık kalır.</summary>
    public void ResetBar()
    {
        var fresh = new Settings();
        (Bar, MenuBarHeight, MenuBarBatteryPercent) = (fresh.Bar, fresh.MenuBarHeight, fresh.MenuBarBatteryPercent);
        (NotchOffset, NotchFlare, NotchExtra, IdleWidth, Roundness, Opacity, Theme, AutoHideIdle) =
            (fresh.NotchOffset, fresh.NotchFlare, fresh.NotchExtra, fresh.IdleWidth, fresh.Roundness, fresh.Opacity, fresh.Theme, fresh.AutoHideIdle);
        if (MacMenuBar) Idle = IdleContent.Empty;
    }

    /// <summary>Kapalı adanın yüksekliği. Menü çubuğunda MacBook çentiği gibi çubuktan biraz kısadır.</summary>
    [JsonIgnore]
    public double CompactHeight => MacMenuBar ? Math.Clamp(MenuBarHeight + NotchOffset, 26, 46) : 34;

    [JsonIgnore]
    public double SideExtra => Mode == IslandMode.Notch ? NotchExtra * 2 : 0;

    [JsonIgnore]
    public string CalendarSource
    {
        get => Secret.Unprotect(CalendarSecret);
        set => CalendarSecret = Secret.Protect(value.Trim());
    }

    /// <summary>Elle bozulmuş veya eski bir dosyadan gelen değerleri güvenli aralığa çeker.</summary>
    public Settings Normalize()
    {
        Mode = Valid(Mode, IslandMode.Island);
        Theme = Valid(Theme, IslandTheme.Black);
        Motion = Valid(Motion, MotionStyle.Lively);
        Idle = Valid(Idle, IdleContent.Clock);
        Place = Valid(Place, HorizontalPlace.Center);
        Trigger = Valid(Trigger, ExpandTrigger.Hover);
        Monitor = Valid(Monitor, MonitorMode.Primary);
        Language = Valid(Language, AppLanguage.Auto);
        Scale = Clamp(Scale, 0.8, 1.4, 1);
        Opacity = Clamp(Opacity, 0.2, 1, 1);
        NotchFlare = Clamp(NotchFlare, 0, 1.5, 1);
        NotchOffset = Clamp(NotchOffset, -8, 6, -2);
        (Bar ??= new()).Normalize();
        TopGap = Clamp(TopGap, 0, 40, 8);
        IdleWidth = Clamp(IdleWidth, 80, 260, 124);
        Roundness = Clamp(Roundness, 0.4, 1.6, 1);
        NotchExtra = Clamp(NotchExtra, 0, 100, 24);
        LaunchpadHidden = [.. (LaunchpadHidden ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().Take(500)];
        WidgetScale = Clamp(WidgetScale, 0.8, 1.4, 1);
        WeatherCity ??= "";
        if (Widgets is not null)
        {
            Widgets.RemoveAll(w => w is null || !Enum.IsDefined(w.Kind));
            if (Widgets.Count > 40) Widgets.RemoveRange(40, Widgets.Count - 40);
            foreach (var widget in Widgets)
            {
                if (!DesktopWidget.Sizes(widget.Kind).Contains(widget.Size)) widget.Size = DesktopWidget.Sizes(widget.Kind)[0];
                (widget.Column, widget.Row, widget.Photo) = (Math.Clamp(widget.Column, 0, 60), Math.Clamp(widget.Row, 0, 60), widget.Photo ?? "");
            }
        }

        SearchKey = Valid(SearchKey, SearchKey.Off);
        MenuBarHeight = Clamp(MenuBarHeight, 28, 40, 32);
        DockSize = Clamp(DockSize, 32, 80, 52);
        DockMagnify = Clamp(DockMagnify, 1, 2, 1.5);
        if (DockPins is not null) DockPins = [.. DockPins.Where(p => p is { Key.Length: > 0, Target.Length: > 0 }).DistinctBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Take(40)];
        if (ModeBeforeMac is { } mode && !Enum.IsDefined(mode)) ModeBeforeMac = null;
        if (IdleBeforeMac is { } idle && !Enum.IsDefined(idle)) IdleBeforeMac = null;
        HoverDelayMs = Math.Clamp(HoverDelayMs, 0, 1000);
        PomodoroWork = Math.Clamp(PomodoroWork, 1, 180);
        PomodoroBreak = Math.Clamp(PomodoroBreak, 1, 60);
        PomodoroLongBreak = Math.Clamp(PomodoroLongBreak, 1, 90);
        CalendarSecret ??= "";
        Connections = [.. (Connections ?? []).Where(c => c is not null && c.Address is not null).Take(McpConnection.Limit)];
        return this;
    }

    private static T Valid<T>(T value, T fallback) where T : struct, Enum => Enum.IsDefined(value) ? value : fallback;

    private static double Clamp(double v, double min, double max, double fallback) =>
        double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
}

/// <summary>Kullanıcının eklediği bir MCP sunucusu. Adres anahtar içerebildiği için o da şifreli durur.</summary>
public sealed class McpConnection
{
    public const int Limit = 8;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string AddressSecret { get; set; } = "";
    public string TokenSecret { get; set; } = "";

    /// <summary>Sonucu düzenli okunan ve değişince adada gösterilen araç. Boşsa izleme yoktur.</summary>
    public string WatchTool { get; set; } = "";

    /// <summary>Sunucuda takvim varsa etkinlikleri Takvim sekmesine gelsin mi?</summary>
    public bool SyncCalendar { get; set; } = true;

    [JsonIgnore]
    public Uri? Address => McpClient.ParseAddress(Secret.Unprotect(AddressSecret));

    [JsonIgnore]
    public string Token => Secret.Unprotect(TokenSecret);
}

public static class Secret
{
    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser));
    }

    public static string Unprotect(string cipher)
    {
        if (string.IsNullOrEmpty(cipher)) return "";
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(cipher), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return ""; // Başka bir kullanıcıdan veya bilgisayardan taşınmış dosya.
        }
    }
}

/// <summary>Ayarları okur, yarım yazılmaya karşı güvenli şekilde kaydeder.</summary>
public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public Settings Current { get; private set; } = new();

    public event Action? Changed;

    public void Load()
    {
        try
        {
            if (File.Exists(path))
                Current = (JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new Settings()).Normalize();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Error("Ayar dosyası okunamadı, varsayılanlar kullanılıyor", e);
            try { File.Copy(path, path + ".bozuk", true); } catch { /* yedek alınamazsa da devam */ }
            Current = new Settings();
        }
    }

    public void Update(Action<Settings> change)
    {
        change(Current);
        Current.Normalize();
        Save();
        Changed?.Invoke();
    }

    public void Reset()
    {
        Current = new Settings { FirstRunDone = true };
        Save();
        Changed?.Invoke();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, Json));
            File.Move(temp, path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Ayarlar kaydedilemedi", e);
        }
    }
}
