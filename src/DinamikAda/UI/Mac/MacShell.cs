using System.Windows;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Mac;

/// <summary>macOS görünümünün parçalarını ayarlara göre açar, kapatır ve günceller. Hepsi kapalıyken hiçbir yük bindirmez.</summary>
internal sealed class MacShell : IDisposable
{
    private readonly List<MenuBarWindow> _bars = [];
    private DockWindow? _dock;
    private readonly HotKey _searchKey = new();
    private OverlayWindow? _overlay;
    private nint _fullscreen;
    private double _barHeight;
    private bool _allDisplays;
    private AppLanguage _language;

    public MacShell(IslandController island)
    {
        Island = island;
        Menus = new AppMenus(this);
        ActiveApp.Changed += () =>
        {
            foreach (var bar in _bars) bar.UpdateApp();
        };
        Search = new SearchEngine(this);
        Widgets = new WidgetBoard(this);
        _searchKey.Pressed += ToggleSearch;
        Corner.Entered += monitor =>
        {
            // Oyun ve filmde köşeye giden fare pencereyi indirmesin.
            if (monitor.Handle != Native.FullscreenMonitor()) ToggleDesktop();
        };
        Popups.Changed += () =>
        {
            if (Popups.IsOpen) MakeRoom(Popups.Owner as OverlayWindow); // Uygulama ekranının kendi menüsü onu kapatmaz.
        };
        Network.Changed += UpdateStatus;
        island.Power.Changed += UpdateStatus;
        Taskbar.PeekChanged += () => _dock?.Peek(Taskbar.IsPeeking);
    }

    public IslandController Island { get; }
    public AppMenus Menus { get; }
    public PopupHost Popups { get; } = new();
    public ActiveAppService ActiveApp { get; } = new();
    public NetworkService Network { get; } = new();
    public TaskbarService Taskbar { get; } = new();
    public RadioService Radios { get; } = new();
    public AppCatalog Apps { get; } = new();
    public SearchEngine Search { get; }
    public WidgetBoard Widgets { get; }
    public WeatherService Weather { get; } = new();
    public HotCorner Corner { get; } = new();
    public OverlayWindow? Overlay => _overlay;

    /// <summary>Seçilen arama kısayolunu başka bir uygulama mı kullanıyor?</summary>
    public bool SearchKeyTaken => !_searchKey.Works;

    public IReadOnlyList<MenuBarWindow> Bars => _bars;
    public DockWindow? Dock => _dock;
    public bool IsActive => _bars.Count > 0 || _dock is not null;

    /// <summary>Ayar değişince. Yalnızca gereken parçalar yeniden kurulur.</summary>
    public void Apply()
    {
        var s = Island.Settings;
        ApplySearchKey();
        Corner.Set(s.DesktopCorner);
        Safe.Run("Widget'lar", Widgets.Apply);
        // Liste bir saniyede okunuyor; ilk arama beklemesin.
        if (s.MacMenuBar || s.MacDock || s.SearchKey != SearchKey.Off) Apps.Refresh();
        if (s.MacMenuBar != _bars.Count > 0 || s.MacDock != _dock is not null || (s.MacMenuBar && _allDisplays != s.Bar.AllDisplays) || (IsActive && _language != s.Language))
        {
            Rebuild();
            return;
        }

        if (!IsActive) return;
        ApplyTaskbar();
        if (_barHeight != s.MenuBarHeight) RefreshWall();
        _barHeight = s.MenuBarHeight;
        foreach (var bar in _bars) bar.ApplySettings();
        _dock?.ApplySettings();
    }

    /// <summary>Ekranlar değişince veya parça açılıp kapanınca her şeyi baştan kurar.</summary>
    public void Rebuild()
    {
        Safe.Run("Widget'lar", Widgets.Apply);
        Popups.Close();
        CloseAll();
        var s = Island.Settings;
        (_language, _barHeight, _allDisplays) = (s.Language, s.MenuBarHeight, s.Bar.AllDisplays);
        if (s.MacMenuBar) Network.Start();
        else Network.Dispose();
        ApplyTaskbar();
        if (!s.MacMenuBar && !s.MacDock) return;

        ActiveApp.Update();
        var monitors = Native.Monitors();
        if (s.MacMenuBar) OpenBars(s.Bar.AllDisplays || !monitors.Any(m => m.Primary) ? monitors : monitors.FindAll(m => m.Primary));
        foreach (var island in Island.Windows) OnIsland(island);
        if (s.MacDock && (monitors.FirstOrDefault(m => m.Primary) ?? monitors.FirstOrDefault()) is { } primary) OpenDock(primary);
        Fullscreen(_fullscreen, true);
        Stack();
    }

    private void OpenBars(List<MonitorInfo> monitors)
    {
        foreach (var monitor in monitors)
        {
            Safe.Run("Menü çubuğu açma", () =>
            {
                var bar = new MenuBarWindow(this, monitor);
                _bars.Add(bar);
                bar.Wall(Backdrop.FromWallpaper(monitor));
                bar.Show();
                bar.ApplySettings();
            });
        }
    }

    private void OpenDock(MonitorInfo monitor) => Safe.Run("Dock açma", () =>
    {
        if (Island.Settings.DockPins is null)
        {
            Island.Settings.DockPins = TaskbarPins.Read();
            Island.Store.Save();
        }

        _dock = new DockWindow(this, monitor);
        _dock.Wall(Backdrop.FromWallpaper(monitor));
        _dock.Show();
        _dock.ApplySettings();
    });

    /// <summary>Dock yoksa görev çubuğu asla gizli kalmaz.</summary>
    private void ApplyTaskbar() => Safe.Run("Görev çubuğu", () =>
    {
        if (Island.Settings is { MacDock: true, HideTaskbar: true }) Taskbar.Hide();
        else Taskbar.Dispose();
    });

    public void RefreshWall()
    {
        foreach (var bar in _bars) Safe.Run("Duvar kâğıdı", () => bar.Wall(Backdrop.FromWallpaper(bar.Monitor)));
        if (_dock is { } dock) Safe.Run("Duvar kâğıdı", () => dock.Wall(Backdrop.FromWallpaper(dock.Monitor)));
        Safe.Run("Duvar kâğıdı", Widgets.RefreshWall);
    }

    public void OnForeground()
    {
        ActiveApp.Update();
        Taskbar.Refresh();
        _dock?.Update();
    }

    public void OnSecond()
    {
        foreach (var bar in _bars) bar.UpdateClock();
        Safe.Run("Görev çubuğu", Taskbar.Refresh);
        _dock?.OnSecond();
        Safe.Run("Widget'lar", Widgets.OnSecond);
    }

    /// <summary>Tam ekran uygulamanın olduğu ekranda çubuk kalkar.</summary>
    public void Fullscreen(nint monitor, bool force = false)
    {
        if (monitor == _fullscreen && !force) return;
        _fullscreen = monitor;
        // Uygulama ekranı açıkken menü çubuğu kalkar, Dock ise üstünde kalır.
        var launchpad = (_overlay as LaunchpadWindow)?.Monitor.Handle ?? 0;
        foreach (var bar in _bars) bar.Visibility = bar.Monitor.Handle == monitor || bar.Monitor.Handle == launchpad ? Visibility.Hidden : Visibility.Visible;
        if (_dock is { } dock) dock.Visibility = dock.Monitor.Handle == monitor && dock.Monitor.Handle != launchpad ? Visibility.Hidden : Visibility.Visible;
        if (monitor != 0) Popups.Close();
    }

    /// <summary>Çubuk her zaman üstte ama adanın altında durur.</summary>
    public void Stack()
    {
        if (_dock is { Handle: not 0 } dock && !Taskbar.IsPeeking) Native.KeepOnTop(dock.Handle);
        foreach (var bar in _bars)
        {
            if (bar.Handle == 0) continue;
            var island = Island.Windows.FirstOrDefault(w => w.Monitor.Handle == bar.Monitor.Handle)?.Handle ?? 0;
            if (island != 0) Desktop.KeepUnder(bar.Handle, island);
            else Native.KeepOnTop(bar.Handle);
        }
    }

    public void OpenSettings() => Island.OpenSettings(SettingsWindow.MacSection);

    /// <summary>Widget galerisini açar, kapalıysa widget'ları da açar.</summary>
    public void OpenWidgets()
    {
        if (!Island.Settings.MacWidgets) Island.Store.Update(s => s.MacWidgets = true);
        var monitors = Native.Monitors();
        if ((monitors.FirstOrDefault(m => m.Primary) ?? monitors.FirstOrDefault()) is not { } monitor) return;
        Popups.Close();
        Show(new WidgetGallery(this, monitor, Backdrop.FromWallpaper(monitor), DockSpace(monitor)));
    }

    /// <summary>Dock'un o ekranın altında kapladığı yükseklik.</summary>
    private double DockSpace(MonitorInfo monitor) => _dock is { } d && d.Monitor.Handle == monitor.Handle && !Island.Settings.DockAutoHide ? d.View.Thickness : 0;

    public void OpenSearch()
    {
        if (Island.Settings.MacSearch) ToggleSearch();
        else Desktop.Send(0x5B, 'S');
    }

    private void ToggleSearch()
    {
        if (_overlay is SpotlightWindow)
        {
            CloseOverlay();
            return;
        }

        var monitors = Native.Monitors();
        if ((monitors.FirstOrDefault(m => m.Handle == Native.CursorMonitor()) ?? monitors.FirstOrDefault()) is not { } monitor) return;
        Popups.Close();
        Show(new SpotlightWindow(this, monitor, Backdrop.FromScreen(monitor)));
    }

    public void OpenLaunchpad(MonitorInfo? on = null)
    {
        if (!Island.Settings.MacLaunchpad)
        {
            CloseOverlay();
            Desktop.Send(0x5B);
            return;
        }

        if (_overlay is LaunchpadWindow)
        {
            CloseOverlay();
            return;
        }

        var monitors = Native.Monitors();
        if ((on ?? monitors.FirstOrDefault(m => m.Handle == Native.CursorMonitor()) ?? monitors.FirstOrDefault()) is not { } monitor) return;
        Popups.Close();
        Show(new LaunchpadWindow(this, monitor, Backdrop.FromWallpaper(monitor), DockSpace(monitor)));
    }

    private void ApplySearchKey() => _searchKey.Set(Island.Settings.SearchKey switch { SearchKey.AltSpace => 1u, SearchKey.CtrlSpace => 2u, _ => 0u }, Island.Settings.SearchKey == SearchKey.Off ? 0u : 0x20u);

    // Yerleşim kuralı: ada, menüler ve büyük yüzeylerden aynı anda yalnızca biri açık durur.

    private void Show(OverlayWindow overlay)
    {
        var previous = _overlay;
        _overlay = null;
        previous?.CloseNow();
        MakeRoom(null);
        _overlay = overlay;
        overlay.Closed += (_, _) =>
        {
            if (_overlay == overlay) _overlay = null;
            if (overlay is LaunchpadWindow) Fullscreen(_fullscreen, true);
        };
        overlay.Open();
        if (overlay is not LaunchpadWindow) return;
        Fullscreen(_fullscreen, true);
        Stack();
    }

    private void MakeRoom(OverlayWindow? opening)
    {
        if (_overlay != opening) CloseOverlay();
        foreach (var window in Island.Windows) window.MakeRoomForQuestion();
    }

    private void CloseOverlay()
    {
        var overlay = _overlay;
        _overlay = null;
        overlay?.Dismiss();
    }

    /// <summary>Ada açılırken menüler ve arama kapanır.</summary>
    public void CloseSurfaces()
    {
        Popups.Close();
        CloseOverlay();
    }

    /// <summary>Ada büyüyüp küçüldükçe menü çubuğu ona yer açar.</summary>
    public void OnIsland(IslandWindow island)
    {
        foreach (var bar in _bars)
        {
            bar.Paint(); // Ada rengi albüm kapağıyla değişebilir.
            if (bar.Monitor.Handle == island.Monitor.Handle) bar.Avoid(island.Span);
        }
    }

    /// <summary>Bütün pencereleri indirir, yeniden çağrılınca geri getirir.</summary>
    public void ToggleDesktop()
    {
        CloseSurfaces();
        Desktop.Send(0x5B, 'D');
    }

    public void OpenNotifications() => Desktop.Send(0x5B, 'N');

    public void OpenControls(MenuBarWindow bar, FrameworkElement item) =>
        Popups.Open(item, new ControlCenter(this), bar.Monitor, size => new Point(bar.Monitor.X + bar.Monitor.Width - size.Width, bar.Under(item).Y + 6 * bar.Monitor.Scale), bar.HitBar, 18);

    /// <summary>Ekranın üst ortasına yakın, macOS uyarısı gibi bir kutu açar.</summary>
    public void Alert(FrameworkElement content)
    {
        var monitors = Native.Monitors();
        var monitor = monitors.FirstOrDefault(m => m.Handle == Native.CursorMonitor()) ?? monitors[0];
        Popups.Open(content, content, monitor, size => new Point(monitor.X + (monitor.Width - size.Width) / 2, monitor.Y + (monitor.Height - size.Height) * 0.36), radius: 12);
    }

    public void Dispose()
    {
        Popups.Dispose();
        _overlay?.Close();
        _searchKey.Dispose();
        Corner.Dispose();
        Widgets.Dispose();
        Weather.Dispose();
        CloseAll();
        Safe.Run("Görev çubuğu", Taskbar.Dispose);
        Network.Dispose();
    }

    private void UpdateStatus()
    {
        foreach (var bar in _bars) bar.UpdateStatus();
    }

    private void CloseAll()
    {
        if (_dock is { } dock) Safe.Run("Dock kapatma", dock.Close);
        _dock = null;
        foreach (var bar in _bars) Safe.Run("Menü çubuğu kapatma", bar.Close);
        _bars.Clear();
    }
}
