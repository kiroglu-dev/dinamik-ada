using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DinamikAda.Core;
using DinamikAda.UI.Pages;

namespace DinamikAda.UI;

public enum IslandTab { Home, Shelf, Timer, Calendar, Mirror, System, Clipboard, Agent }

/// <summary>Açık adadaki bir sekme. Yalnızca görünürken çalışır, kapanınca kaynaklarını bırakır.</summary>
public interface IIslandPage
{
    /// <summary>Üst çubuk dahil bütün adanın boyutu.</summary>
    Size IslandSize { get; }
    void Enter();
    void Leave();
}

public sealed class ExpandedView : Grid, IDisposable
{
    private readonly IslandController _c;
    private readonly IslandWindow _window;
    private readonly Dictionary<IslandTab, IIslandPage> _pages = [];
    private readonly Dictionary<IslandTab, RadioButton> _tabs = [];
    private readonly Grid _host = new() { Margin = new Thickness(20, 8, 20, 18) };
    private readonly TextBlock _battery = Make.Text("TxtDim");
    private readonly TextBlock _privacy = Make.Text("TxtDim");
    private IIslandPage? _page;
    private bool _active;

    public ExpandedView(IslandController controller, IslandWindow window)
    {
        _c = controller;
        _window = window;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());

        var header = new DockPanel { Margin = new Thickness(16, 12, 14, 0), Height = 28, LastChildFill = false };
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (tab, glyph, tip) in new[]
                 {
                     (IslandTab.Home, "\uE80F", Loc.T("Ana sayfa", "Home")),
                     (IslandTab.Shelf, "\uE838", Loc.T("Dosya rafı", "File shelf")),
                     (IslandTab.Clipboard, "\uE8C8", Loc.T("Kopyalananlar", "Clipboard")),
                     (IslandTab.Timer, "\uE823", Loc.T("Zamanlayıcı", "Timer")),
                     (IslandTab.Calendar, "\uE787", Loc.T("Takvim", "Calendar")),
                     (IslandTab.Mirror, "\uE722", Loc.T("Ayna", "Mirror")),
                     (IslandTab.System, "\uE9D9", Loc.T("Sistem", "System")),
                     (IslandTab.Agent, "\uE99A", Loc.T("Yapay zekâ ve bağlantılar", "AI and connections")),
                 })
        {
            var button = new RadioButton { Content = glyph, ToolTip = tip, GroupName = "tabs" + GetHashCode() };
            button.SetResourceReference(StyleProperty, "TabButton");
            System.Windows.Automation.AutomationProperties.SetName(button, tip);
            button.Click += (_, _) => Select(tab);
            _tabs[tab] = button;
            tabs.Children.Add(button);
        }

        var settings = new Button { Content = "\uE713", Width = 28, Height = 28, ToolTip = Loc.T("Ayarlar", "Settings") };
        settings.SetResourceReference(StyleProperty, "IconButton");
        settings.Click += (_, _) =>
        {
            _c.OpenSettings();
            _window.Collapse();
        };
        _battery.Margin = new Thickness(10, 0, 6, 0);
        _privacy.MaxWidth = 130;
        DockPanel.SetDock(settings, Dock.Right);
        DockPanel.SetDock(_battery, Dock.Right);
        DockPanel.SetDock(_privacy, Dock.Right);
        foreach (var child in new UIElement[] { tabs, settings, _battery, _privacy }) header.Children.Add(child);

        SetRow(_host, 1);
        Children.Add(header);
        Children.Add(_host);
        SelectDefault();
    }

    public IslandTab Tab { get; private set; }
    public Size PageSize => _page?.IslandSize ?? new Size(480, 200);

    /// <summary>Raftan dışarı dosya sürükleniyor; ada bunu kendine bırakılmış saymamalı.</summary>
    public bool DraggingOut { get; set; }
    public bool HoldOpen => DraggingOut;

    public void Dispose() => Leave();

    public void SelectDefault()
    {
        Select(_c.Activity.Primary switch
        {
            ActivityKind.Timer => IslandTab.Timer,
            ActivityKind.Agent => IslandTab.Agent,
            _ => IslandTab.Home,
        });
    }

    public void Select(IslandTab tab)
    {
        if (!Available(tab)) tab = IslandTab.Home;
        foreach (var (t, button) in _tabs)
        {
            button.IsChecked = t == tab;
            button.Visibility = Available(t) ? Visibility.Visible : Visibility.Collapsed;
        }

        if (!_pages.TryGetValue(tab, out var page)) _pages[tab] = page = Create(tab);
        if (ReferenceEquals(page, _page)) return;

        if (_active) Safe.Run("Sekmeden çıkış", () => _page?.Leave());
        _page = page;
        Tab = tab;
        _host.Children.Clear();
        var element = (UIElement)page;
        _host.Children.Add(element);
        if (_active)
        {
            Safe.Run("Sekmeye giriş", page.Enter);
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }

        Resize();
    }

    public void Enter()
    {
        if (_active) return;
        _active = true;
        _c.Power.Changed += UpdateHeader;
        _c.Privacy.Changed += UpdateHeader;
        UpdateHeader();
        Safe.Run("Sekmeye giriş", () => _page?.Enter());
        Resize();
    }

    public void Leave()
    {
        if (!_active) return;
        _active = false;
        _c.Power.Changed -= UpdateHeader;
        _c.Privacy.Changed -= UpdateHeader;
        Safe.Run("Sekmeden çıkış", () => _page?.Leave());
    }

    /// <summary>Sayfa içeriği değişip başka boyut isteyince.</summary>
    public void Resize()
    {
        (Width, Height) = (PageSize.Width, PageSize.Height);
        _window.PageResized();
    }

    private bool Available(IslandTab tab) => tab switch
    {
        IslandTab.Shelf => _c.Settings.ShelfEnabled,
        IslandTab.Mirror => _c.Settings.MirrorEnabled,
        IslandTab.Clipboard => _c.Settings.ClipboardEnabled,
        IslandTab.Agent => _c.Settings.AgentEnabled || _c.Settings.Connections.Count > 0,
        _ => true,
    };

    private IIslandPage Create(IslandTab tab) => tab switch
    {
        IslandTab.Shelf => new ShelfPage(_c, this),
        IslandTab.Timer => new TimerPage(_c),
        IslandTab.Calendar => new CalendarPage(_c),
        IslandTab.Mirror => new MirrorPage(_c),
        IslandTab.System => new SystemPage(_c),
        IslandTab.Clipboard => new ClipboardPage(_c, this),
        IslandTab.Agent => new AgentPage(_c, this, _window),
        _ => new HomePage(_c, this),
    };

    private void UpdateHeader()
    {
        _battery.Visibility = _c.Power.HasBattery ? Visibility.Visible : Visibility.Collapsed;
        _battery.Text = Loc.Percent(_c.Power.Ratio);
        _battery.Tint(_c.Power.PluggedIn ? IslandController.Green : _c.Power.Percent <= 20 ? IslandController.Red : null, "FgDim");

        var (camera, microphone) = (_c.Privacy.CameraApp, _c.Privacy.MicrophoneApp);
        _privacy.Text = camera is not null ? $"● {camera}" : microphone is not null ? $"● {microphone}" : "";
        _privacy.ToolTip = camera is not null ? Loc.T("Kamerayı kullanıyor", "Using the camera")
            : microphone is not null ? Loc.T("Mikrofonu kullanıyor", "Using the microphone") : null;
        _privacy.Tint(camera is not null ? IslandController.Green : IslandController.Orange);
    }
}
