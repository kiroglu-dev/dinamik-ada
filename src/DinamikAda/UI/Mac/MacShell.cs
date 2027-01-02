using System.Windows;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Mac;

/// <summary>macOS görünümünün parçalarını ayarlara göre açar, kapatır ve günceller. Hepsi kapalıyken hiçbir yük bindirmez.</summary>
internal sealed class MacShell : IDisposable
{
    private readonly List<MenuBarWindow> _bars = [];
    private nint _fullscreen;
    private double _barHeight;
    private AppLanguage _language;

    public MacShell(IslandController island)
    {
        Island = island;
        Menus = new AppMenus(this);
        ActiveApp.Changed += () =>
        {
            foreach (var bar in _bars) bar.UpdateApp();
        };
        Network.Changed += UpdateStatus;
        island.Power.Changed += UpdateStatus;
    }

    public IslandController Island { get; }
    public AppMenus Menus { get; }
    public PopupHost Popups { get; } = new();
    public ActiveAppService ActiveApp { get; } = new();
    public NetworkService Network { get; } = new();

    public IReadOnlyList<MenuBarWindow> Bars => _bars;
    public bool IsActive => _bars.Count > 0;

    /// <summary>Ayar değişince. Yalnızca gereken parçalar yeniden kurulur.</summary>
    public void Apply()
    {
        var s = Island.Settings;
        if (s.MacMenuBar != _bars.Count > 0 || (s.MacMenuBar && _language != s.Language))
        {
            Rebuild();
            return;
        }

        if (!s.MacMenuBar) return;
        if (_barHeight != s.MenuBarHeight) RefreshWall();
        _barHeight = s.MenuBarHeight;
        foreach (var bar in _bars) bar.ApplySettings();
    }

    /// <summary>Ekranlar değişince veya parça açılıp kapanınca her şeyi baştan kurar.</summary>
    public void Rebuild()
    {
        Popups.Close();
        CloseBars();
        var s = Island.Settings;
        (_language, _barHeight) = (s.Language, s.MenuBarHeight);
        if (!s.MacMenuBar)
        {
            Network.Dispose();
            return;
        }

        Network.Start();
        ActiveApp.Update();
        foreach (var monitor in Native.Monitors())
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

        Fullscreen(_fullscreen, true);
        Stack();
    }

    public void RefreshWall()
    {
        foreach (var bar in _bars) Safe.Run("Duvar kâğıdı", () => bar.Wall(Backdrop.FromWallpaper(bar.Monitor)));
    }

    public void OnForeground() => ActiveApp.Update();

    public void OnSecond()
    {
        foreach (var bar in _bars) bar.UpdateClock();
    }

    /// <summary>Tam ekran uygulamanın olduğu ekranda çubuk kalkar.</summary>
    public void Fullscreen(nint monitor, bool force = false)
    {
        if (monitor == _fullscreen && !force) return;
        _fullscreen = monitor;
        foreach (var bar in _bars) bar.Visibility = bar.Monitor.Handle == monitor ? Visibility.Hidden : Visibility.Visible;
        if (monitor != 0) Popups.Close();
    }

    /// <summary>Çubuk her zaman üstte ama adanın altında durur.</summary>
    public void Stack()
    {
        foreach (var bar in _bars)
        {
            if (bar.Handle == 0) continue;
            var island = Island.Windows.FirstOrDefault(w => w.Monitor.Handle == bar.Monitor.Handle)?.Handle ?? 0;
            if (island != 0) Desktop.KeepUnder(bar.Handle, island);
            else Native.KeepOnTop(bar.Handle);
        }
    }

    public void OpenSettings() => Island.OpenSettings();

    public void OpenSearch() => Desktop.Send(0x5B, 'S');

    public void OpenNotifications() => Desktop.Send(0x5B, 'N');

    public void OpenControls(MenuBarWindow bar, FrameworkElement item) => Desktop.Send(0x5B, 'A');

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
        CloseBars();
        Network.Dispose();
    }

    private void UpdateStatus()
    {
        foreach (var bar in _bars) bar.UpdateStatus();
    }

    private void CloseBars()
    {
        foreach (var bar in _bars) Safe.Run("Menü çubuğu kapatma", bar.Close);
        _bars.Clear();
    }
}
