using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Mac;

/// <summary>Ekranın üstündeki macOS menü çubuğu. Windows'tan yer ayırır, ekranı kaplatılan pencereler altında başlar.</summary>
internal sealed class MenuBarWindow : Window
{
    private const int BarMessage = 0x8000 + 71;

    private sealed class Item : Border
    {
        private readonly Border _pill;

        public Item(FrameworkElement content, string name, double padding)
        {
            content.Margin = new Thickness(padding, 0, padding, 0);
            _pill = new Border { CornerRadius = new CornerRadius(5), Child = content, VerticalAlignment = VerticalAlignment.Center };
            Background = Brushes.Transparent; // Çubuğun bütün yüksekliği tıklanabilsin.
            Child = _pill;
            AutomationProperties.SetName(this, name);
        }

        public Func<IEnumerable<MenuEntry>>? Menu { get; init; }
        public Action<Item>? Press { get; init; }

        public void Highlight(bool on, double height)
        {
            _pill.Height = height;
            if (on) _pill.SetResourceReference(BackgroundProperty, "SurfaceHover");
            else _pill.Background = null;
        }
    }

    private readonly MacShell _shell;
    private readonly Border _wall = new(), _tint = new(), _line = new() { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly StackPanel _left = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 0) };
    private readonly StackPanel _right = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 0) };
    private readonly StatusIcon _network = new(StatusGlyph.Wifi), _battery = new(StatusGlyph.Battery);
    private readonly TextBlock _percent = MacStyle.Text("", 12), _clock = MacStyle.Text("", weight: FontWeights.Medium);
    private readonly Item _batteryItem, _trayItem, _networkItem, _searchItem, _controlsItem;
    private double _wallLight;
    private (BarStyle, double, Color, bool, bool, bool, Color?, IslandTheme, double)? _paint;
    private Desktop.AppBar? _bar;
    private Native.RECT _rect;
    private bool _closed;

    public MenuBarWindow(MacShell shell, MonitorInfo monitor)
    {
        _shell = shell;
        Monitor = monitor;
        Title = Loc.T("Menü Çubuğu", "Menu Bar");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (monitor.X, monitor.Y, monitor.Width / monitor.Scale, shell.Island.Settings.MenuBarHeight);
        AllowsTransparency = true;
        Background = null;
        Resources = MacStyle.Resources(true);

        _percent.Margin = new Thickness(0, 0, 5, 0);
        _clock.Padding = new Thickness(0, 0, 0, 1);
        _batteryItem = new Item(new StackPanel { Orientation = Orientation.Horizontal, Children = { _percent, _battery } }, Loc.T("Pil", "Battery"), 7) { Menu = shell.Menus.Battery };
        _trayItem = new Item(new StatusIcon(StatusGlyph.Tray), Loc.T("Bildirim alanı", "System tray"), 7) { Press = _ => shell.Taskbar.Peek() };
        _networkItem = new Item(_network, Loc.T("Ağ", "Network"), 7) { Menu = shell.Menus.Network };
        _searchItem = new Item(new StatusIcon(StatusGlyph.Search), Loc.T("Ara", "Search"), 7) { Press = _ => shell.OpenSearch() };
        _controlsItem = new Item(new StatusIcon(StatusGlyph.Controls), Loc.T("Denetim Merkezi", "Control Center"), 7) { Press = item => shell.OpenControls(this, item) };
        foreach (var item in new[]
                 {
                     _trayItem, _batteryItem, _networkItem, _searchItem, _controlsItem,
                     new Item(_clock, Loc.T("Tarih ve saat", "Date and time"), 7) { Press = _ => shell.OpenNotifications() },
                 }) AddItem(_right, item);

        // Tamamen saydam piksel tıklamayı alttaki pencereye geçirir, bu yüzden zemin neredeyse görünmez bir renktir.
        Root = new Grid { Background = Theme.Brush(Color.FromArgb(1, 0, 0, 0)), Children = { _wall, _tint, _line, _left, _right } };
        _line.SetResourceReference(BackgroundProperty, "Line");
        Root.MouseRightButtonUp += (_, _) => shell.Island.OpenSettings(SettingsWindow.BarSection);
        Root.MouseLeftButtonDown += (_, _) => shell.Popups.Close();
        Content = Root;
        _left.SizeChanged += (_, _) => Fit();
        _right.SizeChanged += (_, _) => Fit();
        shell.Popups.Changed += PaintItems;
        UpdateApp();
        UpdateStatus();
        ApplySettings();
    }

    public MonitorInfo Monitor { get; private set; }
    public Grid Root { get; }
    internal Native.RECT Area => _rect;
    private double BarHeight => _shell.Island.Settings.MenuBarHeight;
    private BarSettings Bar => _shell.Island.Settings.Bar;

    public nint Handle => new WindowInteropHelper(this).Handle;

    /// <summary>Duvar kâğıdı, yükseklik veya ekran değişince.</summary>
    public void ApplySettings()
    {
        Place();
        foreach (var panel in new[] { _left, _right })
        {
            if (panel.LayoutTransform is not ScaleTransform old || old.ScaleX != Bar.Scale) panel.LayoutTransform = new ScaleTransform(Bar.Scale, Bar.Scale);
        }

        Paint();
        UpdateApp();
        PaintItems();
        UpdateStatus();
        Fit();
    }

    public void Wall(Backdrop backdrop)
    {
        var area = new Rect(Monitor.X, Monitor.Y, Monitor.Width, Math.Round(BarHeight * Monitor.Scale));
        _wall.Background = backdrop.Brush(area);
        // macOS gibi: yazı rengini sistem teması değil arkadaki duvar kâğıdı belirler.
        _wallLight = backdrop.Luminance(area);
        Paint();
    }

    /// <summary>Zemin ve yazı rengi. Yalnızca bir şey değiştiyse çizer.</summary>
    public void Paint()
    {
        var s = _shell.Island.Settings;
        var album = _shell.Island.Media.State?.Dominant;
        var active = _shell.ActiveApp;
        var maximized = Bar.BlackWhenMaximized && active.Monitor == Monitor.Handle && active.Window != 0 && Desktop.IsZoomed(active.Window);
        var style = Bar.StyleFor(maximized);
        var tone = Bar.Tone switch
        {
            BarTone.Dark => Colors.Black,
            BarTone.Light => Colors.White,
            BarTone.Accent => Theme.SystemAccent(),
            _ => _wallLight < 0.62 ? Colors.Black : Colors.White,
        };
        var light = Bar.Ink switch
        {
            BarInk.White => true,
            BarInk.Black => false,
            _ => style switch { BarStyle.Black => true, BarStyle.Island => s.Theme != IslandTheme.Light, _ => Bar.WhiteInk(_wallLight, (tone.R * 0.299 + tone.G * 0.587 + tone.B * 0.114) / 255) },
        };
        var paint = (style, Bar.Tint, tone, Bar.Line, Bar.InkShadow, light, style == BarStyle.Island && s.Theme == IslandTheme.Album ? album : null, s.Theme, s.Opacity);
        if (_paint == paint) return;
        _paint = paint;
        Resources = MacStyle.Resources(light);
        Resources["Fg"] = Theme.Brush(light ? Colors.White : Color.FromArgb(0xE6, 0, 0, 0));
        _wall.Visibility = style == BarStyle.Glass ? Visibility.Visible : Visibility.Collapsed;
        _line.Visibility = Bar.Line ? Visibility.Visible : Visibility.Collapsed;
        _tint.Background = style switch
        {
            BarStyle.Black => Brushes.Black,
            BarStyle.Island => Theme.Fill(s, album),
            _ => Theme.Brush(MacStyle.WithAlpha(tone, (int)Math.Round(Bar.Tint * 255))),
        };
        // Gölge yazının tersi renkte olur, yoksa siyah yazıyı bulandırır.
        foreach (var panel in new[] { _left, _right })
            panel.Effect = Bar.InkShadow ? new DropShadowEffect { Color = light ? Colors.Black : Colors.White, BlurRadius = 5, ShadowDepth = light ? 0.6 : 0, Direction = 270, Opacity = light ? 0.75 : 0.9, RenderingBias = RenderingBias.Performance } : null;
    }

    /// <summary>Öndeki uygulamanın adı ve menüleri.</summary>
    public void UpdateApp()
    {
        var active = _shell.ActiveApp;
        // Öndeki pencere başka ekrandaysa bu çubuk macOS'taki gibi soluklaşır.
        Paint();
        _left.Opacity = _right.Opacity = active.Monitor == 0 || active.Monitor == Monitor.Handle ? 1 : 0.5;
        var name = active.App?.Name ?? Loc.T("Masaüstü", "Desktop");
        if (_left.Tag is (string shown, bool full) && shown == name && full == Bar.Menus) return;
        _left.Tag = (name, Bar.Menus);
        _left.Children.Clear();
        var menus = _shell.Menus;
        AddItem(_left, new Item(new StatusIcon(StatusGlyph.Logo), Loc.T("Sistem menüsü", "System menu"), 10) { Menu = menus.System });
        AddItem(_left, Title(name, menus.Application, FontWeights.Bold));
        if (!Bar.Menus)
        {
            PaintItems();
            return;
        }

        AddItem(_left, Title(Loc.T("Dosya", "File"), menus.File));
        AddItem(_left, Title(Loc.T("Düzen", "Edit"), menus.Edit));
        AddItem(_left, Title(Loc.T("Görüntü", "View"), menus.View));
        if (active.App?.IsExplorer != false) AddItem(_left, Title(Loc.T("Git", "Go"), menus.Go));
        AddItem(_left, Title(Loc.T("Pencere", "Window"), menus.Windows));
        AddItem(_left, Title(Loc.T("Yardım", "Help"), menus.Help));
        PaintItems();

        static Item Title(string text, Func<IEnumerable<MenuEntry>> menu, FontWeight? weight = null)
        {
            var label = MacStyle.Text(text, 13, weight ?? FontWeights.Medium);
            label.MaxWidth = 220;
            label.Padding = new Thickness(0, 0, 0, 1);
            return new Item(label, text, 10) { Menu = menu };
        }
    }

    public void UpdateStatus()
    {
        var power = _shell.Island.Power;
        foreach (var (item, on) in new[] { (_batteryItem, power.HasBattery && Bar.Battery), (_trayItem, _shell.Taskbar.IsHidden && Bar.Tray), (_networkItem, Bar.Network), (_searchItem, Bar.Search), (_controlsItem, Bar.Controls) })
            item.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _battery.Set(StatusGlyph.Battery, power.Ratio, power.PluggedIn);
        _percent.Text = Loc.Percent(power.Ratio);
        _percent.Visibility = _shell.Island.Settings.MenuBarBatteryPercent ? Visibility.Visible : Visibility.Collapsed;
        var network = _shell.Network;
        _network.Set(network.Kind switch { NetworkKind.Wifi => StatusGlyph.Wifi, NetworkKind.Ethernet => StatusGlyph.Ethernet, _ => StatusGlyph.NoNetwork }, network.Level);
        UpdateClock();
    }

    public void UpdateClock()
    {
        if (Bar.BlackWhenMaximized) Paint();
        var text = Bar.Clock(DateTime.Now, Loc.Culture, Loc.IsTurkish);
        if (_clock.Text != text) _clock.Text = text;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        if (!_shell.Island.Settings.HardwareRendering) source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;
        source.AddHook(Hook);
        Native.MakeOverlay(source.Handle);
        _bar = new Desktop.AppBar(source.Handle, Desktop.Edge.Top, BarMessage);
        Place();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _shell.Popups.Changed -= PaintItems;
        _bar?.Dispose();
        base.OnClosed(e);
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        switch (message)
        {
            case Native.WM_MOUSEACTIVATE:
                handled = true;
                return Native.MA_NOACTIVATE;
            case Native.WM_DPICHANGED:
                Ui.Post(Place);
                break;
            case BarMessage when wParam == Desktop.AppBarMoved:
                Ui.Post(Place);
                break;
            default:
                if (message == Desktop.ExplorerRestarted) Ui.Post(_shell.Rebuild);
                break;
        }

        return 0;
    }

    private void Place()
    {
        if (_closed || _bar is null) return;
        Monitor = Native.Monitors().FirstOrDefault(m => m.Handle == Monitor.Handle) ?? Monitor;
        _rect = _bar.Reserve(Monitor, (int)Math.Round(BarHeight * Monitor.Scale));
        Native.Place(Handle, _rect.Left, _rect.Top, _rect.Right - _rect.Left, _rect.Bottom - _rect.Top);
        _shell.Stack();
    }

    private (double Left, double Right) _island;

    /// <summary>Adanın ortadan iki yana kapladığı yer değişince.</summary>
    public void Avoid((double Left, double Right) island)
    {
        if (_island == island) return;
        _island = island;
        Fit();
    }

    /// <summary>Adanın altına girecek öğeler macOS'taki gibi gizlenir, ada küçülünce geri gelir.</summary>
    private void Fit()
    {
        var half = Monitor.Width / Monitor.Scale / 2;
        Hide(_left.Children.Cast<Item>(), (half - _island.Left - _left.Margin.Left) / Bar.Scale);
        Hide(_right.Children.Cast<Item>().Reverse(), (half - _island.Right - _right.Margin.Right) / Bar.Scale);

        static void Hide(IEnumerable<Item> items, double room)
        {
            double used = 0;
            foreach (var item in items)
            {
                used += item.DesiredSize.Width;
                item.Opacity = used <= room ? 1 : 0;
                item.IsHitTestVisible = used <= room;
            }
        }
    }

    private void AddItem(StackPanel panel, Item item)
    {
        item.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (_shell.Popups.Owner == item) _shell.Popups.Close();
            else Press(item);
        };
        item.MouseEnter += (_, _) =>
        {
            // Bir menü açıkken komşu başlığın üstüne gelmek yeterli.
            if (_shell.Popups.Owner is Item open && open != item && item.Menu is not null) Press(item);
        };
        panel.Children.Add(item);
    }

    private void Press(Item item)
    {
        if (item.Menu is null)
        {
            _shell.Popups.Close();
            item.Press?.Invoke(item);
            return;
        }

        var menu = new MacMenu(_shell.Popups, item.Menu()) { Sideways = step => OpenNext(item, step) };
        var popup = _shell.Popups.Open(item, menu, Monitor, _ => Under(item), HitBar);
        popup.KeyPressed = menu.OnKey;
    }

    /// <summary>Verilen öğenin altındaki ekran noktası.</summary>
    public Point Under(FrameworkElement item) => new(item.PointToScreen(new Point(0, 0)).X, _rect.Bottom);

    public bool HitBar(Native.POINT p) => p.X >= _rect.Left && p.X < _rect.Right && p.Y >= _rect.Top && p.Y < _rect.Bottom;

    /// <summary>Geliştirici araçları için soldan sırayla menü açar.</summary>
    internal void PressAt(int index) => Press((Item)_left.Children[index]);

    internal void PressControls() => Press(_right.Children.Cast<Item>().Single(i => i.Child is Border { Child: StatusIcon { Glyph: StatusGlyph.Controls } }));

    private void OpenNext(Item from, int step)
    {
        var items = _left.Children.Cast<Item>().Concat(_right.Children.Cast<Item>())
            .Where(i => i.Menu is not null && i.IsHitTestVisible && i.Visibility == Visibility.Visible).ToList();
        var index = items.IndexOf(from);
        if (index >= 0) Press(items[(index + step + items.Count) % items.Count]);
    }

    private void PaintItems()
    {
        var height = Math.Max(20, BarHeight - 8) / Bar.Scale;
        foreach (var item in _left.Children.Cast<Item>().Concat(_right.Children.Cast<Item>())) item.Highlight(item == _shell.Popups.Owner, height);
    }
}
