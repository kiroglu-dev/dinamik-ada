using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI;

/// <summary>İlk açılışta gelen kurulum ekranı: parçaları seçersin, küçük masaüstü seçimini anında gösterir.</summary>
public sealed class SetupWindow : Window
{
    private readonly IslandController _c;
    private readonly DesktopPreview _preview = new();
    private readonly List<(CheckBox Box, Func<MacSetup, bool> Get)> _boxes = [];
    private readonly RadioButton _full, _island, _custom;
    private readonly CheckBox _startup;
    private MacSetup _setup;

    public SetupWindow(IslandController controller)
    {
        _c = controller;
        // İlk kurulumda hepsi seçili gelir, sonradan açılınca o anki durum görünür.
        _setup = controller.Settings.FirstRunDone ? MacSetup.From(controller.Settings) : MacSetup.Full;
        Title = Loc.T("Dinamik Ada Kurulumu", "Dynamic Island Setup");
        Width = 800;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Theme.Brush(Color.FromRgb(0x17, 0x17, 0x1A));
        UseLayoutRounding = true;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/DinamikAda;component/Assets/icon.ico"));
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/DinamikAda;component/UI/Styles.xaml", UriKind.Relative) });
        Resources["Accent"] = Theme.Brush(Color.FromRgb(0x0A, 0x84, 0xFF));

        var heading = Make.Text("TxtBold", Loc.T("Masaüstünü kur", "Set up your desktop"), 24);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        var about = Make.Text("TxtDim", Loc.T("Neyi istiyorsan onu aç. Hepsi sonradan ayarlardan değişir, kapatınca Windows eski haline döner.",
            "Turn on what you like. You can change all of it later in Settings, and Windows goes back to normal when you turn things off."), 13);
        (about.HorizontalAlignment, about.TextAlignment, about.TextWrapping, about.Margin) = (HorizontalAlignment.Center, TextAlignment.Center, TextWrapping.Wrap, new Thickness(0, 4, 0, 16));
        _preview.Width = 440;
        _preview.Height = 248;

        _full = Preset(Loc.T("Tam macOS", "Full macOS"), MacSetup.Full);
        _island = Preset(Loc.T("Yalnızca ada", "Island only"), MacSetup.IslandOnly);
        _custom = Preset(Loc.T("Özel", "Custom"), null);
        var presets = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 10), Children = { _full, _island, _custom } };

        _startup = Switch(StartupManager.IsEnabled);
        var tiles = new System.Windows.Controls.Primitives.UniformGrid
        {
            Columns = 2, Margin = new Thickness(-4, 0, -4, 0),
            Children =
            {
                Part("\uE75B", Loc.T("Menü çubuğu", "Menu bar"), Loc.T("Ada, üstteki çentik olur.", "The island becomes the notch."), s => s.MenuBar, (s, v) => s with { MenuBar = v }),
                Part("\uE75B", "Dock", Loc.T("Görev çubuğunun yerine geçer.", "Takes the place of the taskbar."), s => s.Dock, (s, v) => s with { Dock = v, Launchpad = v }),
                Part("\uE74C", Loc.T("Masaüstü widget'ları", "Desktop widgets"), Loc.T("Saat, takvim, müzik, sistem.", "Clock, calendar, music, system."), s => s.Widgets, (s, v) => s with { Widgets = v }),
                Part("\uE721", Loc.T("Arama", "Search"), Loc.T("Alt + Boşluk ile açılır.", "Opens with Alt + Space."), s => s.Search, (s, v) => s with { Search = v }),
                Part("\uF0E2", Loc.T("Uygulama ekranı", "Launchpad"), Loc.T("Dock'taki simgeyle açılır.", "Opens from its Dock icon."), s => s.Launchpad, (s, v) => s with { Launchpad = v, Dock = s.Dock || v }),
                Tile("\uE7E8", Loc.T("Windows ile başlat", "Start with Windows"), Loc.T("Bilgisayar açılınca hazır olur.", "Ready when you turn on your PC."), _startup),
            },
        };

        var install = new Button { Content = Loc.T("Kur", "Set up"), IsDefault = true, MinWidth = 110 };
        install.SetResourceReference(StyleProperty, "PillButton");
        install.SetResourceReference(BackgroundProperty, "Accent");
        install.Click += (_, _) => Safe.Run("Kurulum", Finish);
        var later = new Button { Content = Loc.T("Şimdi değil", "Not now"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        later.SetResourceReference(StyleProperty, "PillButton");
        later.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { later, install } };

        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
            Content = new StackPanel { Margin = new Thickness(36, 22, 36, 22), Children = { heading, about, _preview, presets, tiles, buttons } },
        };
        // Aynı simgenin baş aşağı hali: şerit üstte.
        if (((DockPanel)((Border)tiles.Children[0]).Child).Children[0] is { } bar) (bar.RenderTransformOrigin, bar.RenderTransform) = (new Point(0.5, 0.5), new ScaleTransform(1, -1));
        Refresh(false);
    }

    internal void Choose(MacSetup setup)
    {
        _setup = setup;
        Refresh(true);
    }

    internal void Finish()
    {
        _c.Store.Update(_setup.ApplyTo);
        if (_startup.IsChecked != StartupManager.IsEnabled) Safe.Run("Otomatik başlatma", () => StartupManager.Set(_startup.IsChecked == true));
        Close();
    }

    private void Refresh(bool animate)
    {
        foreach (var (box, get) in _boxes) box.IsChecked = get(_setup);
        (_setup == MacSetup.Full ? _full : _setup == MacSetup.IslandOnly ? _island : _custom).IsChecked = true;
        _preview.Show(_setup, animate);
    }

    private RadioButton Preset(string name, MacSetup? setup)
    {
        var chip = new RadioButton { Content = name, GroupName = "preset" };
        chip.SetResourceReference(StyleProperty, "Chip");
        chip.Click += (_, _) =>
        {
            // "Özel" yalnızca elle seçim yapıldığını gösterir, tıklanınca bir şey değiştirmez.
            if (setup is not null) Choose(setup);
        };
        return chip;
    }

    private Border Part(string glyph, string title, string about, Func<MacSetup, bool> get, Func<MacSetup, bool, MacSetup> set)
    {
        var box = Switch(get(_setup));
        _boxes.Add((box, get));
        box.Click += (_, _) => Choose(set(_setup, box.IsChecked == true));
        return Tile(glyph, title, about, box);
    }

    private static CheckBox Switch(bool value)
    {
        var box = new CheckBox { IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
        box.SetResourceReference(StyleProperty, "Switch");
        return box;
    }

    private static Border Tile(string glyph, string title, string about, CheckBox box)
    {
        AutomationProperties.SetName(box, title);
        var icon = Make.Text("Icon", glyph, 18);
        (icon.Width, icon.VerticalAlignment, icon.Margin) = (22, VerticalAlignment.Center, new Thickness(0, 0, 12, 0));
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(box, Dock.Right);
        var tile = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(4), Background = Theme.Brush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
            Child = new DockPanel { Children = { icon, box, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Make.Text("Txt", title, 14), Make.Text("TxtDim", about) } } } },
        };
        // Karonun her yeri anahtar gibi çalışsın.
        tile.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            box.IsChecked = box.IsChecked != true;
            box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        };
        return tile;
    }
}

/// <summary>Seçilen parçaları gösteren küçük masaüstü çizimi.</summary>
internal sealed class DesktopPreview : Border
{
    private const double W = 440, H = 248;
    private readonly Canvas _menu = new(), _dock = new(), _widgets = new(), _search = new(), _taskbar = new();
    private readonly Border _island = new() { Background = Brushes.Black };
    private readonly Border _launchpad = new() { Width = 17, Height = 17, CornerRadius = new CornerRadius(4.5), Background = Theme.Brush(Color.FromRgb(0xE8, 0xE8, 0xEE)) };

    public DesktopPreview()
    {
        CornerRadius = new CornerRadius(12);
        BorderThickness = new Thickness(1);
        BorderBrush = Theme.Brush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        HorizontalAlignment = HorizontalAlignment.Center;
        Background = new LinearGradientBrush(
            [new GradientStop(Color.FromRgb(0x1D, 0x2B, 0x6F), 0), new GradientStop(Color.FromRgb(0x7A, 0x3E, 0x9D), 0.55), new GradientStop(Color.FromRgb(0xF0, 0x7B, 0x6A), 1)], new Point(0, 0), new Point(1, 1));
        AutomationProperties.SetName(this, Loc.T("Önizleme", "Preview"));

        // Menü çubuğu
        Add(_menu, 0, 0, W, 14, Color.FromArgb(0x66, 0, 0, 0), new CornerRadius(11, 11, 0, 0));
        Add(_menu, 9, 4.5, 7, 5, Colors.White, new CornerRadius(1.5));
        foreach (var (x, w) in new[] { (24.0, 26.0), (57, 16), (80, 18), (105, 20) }) Add(_menu, x, 5.5, w, 3, Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF), new CornerRadius(1.5));
        foreach (var (x, w) in new[] { (350.0, 8.0), (364, 6), (376, 6), (390, 40) }) Add(_menu, x, 5.5, w, 3, Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF), new CornerRadius(1.5));

        // Dock
        Add(_dock, 130, 213, 180, 27, Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF), new CornerRadius(8));
        var colors = new[] { Color.FromRgb(0x2F, 0x9B, 0xFF), default, Color.FromRgb(0x34, 0xC7, 0x59), Color.FromRgb(0xFF, 0x9F, 0x0A), Color.FromRgb(0xFF, 0x45, 0x3A), Color.FromRgb(0xBF, 0x5A, 0xF2), Color.FromRgb(0x64, 0xD2, 0xFF), Color.FromRgb(0xC9, 0xCC, 0xD4) };
        for (var i = 0; i < colors.Length; i++)
        {
            if (i == 1) Put(_dock, _launchpad, 137 + i * 21.3, 218);
            else Add(_dock, 137 + i * 21.3, 218, 17, 17, colors[i], new CornerRadius(4.5));
        }

        var dots = new Canvas();
        for (var i = 0; i < 9; i++)
        {
            var dot = new Ellipse { Width = 3, Height = 3, Fill = Theme.Brush(colors[(i * 2 + 2) % 7 is 1 ? 0 : (i * 2 + 2) % 7]) };
            Canvas.SetLeft(dot, 2.6 + i % 3 * 4.4);
            Canvas.SetTop(dot, 2.6 + i / 3 * 4.4);
            dots.Children.Add(dot);
        }

        _launchpad.Child = dots;

        // Widget'lar
        foreach (var (x, y, w) in new[] { (387.0, 24.0, 42.0), (339, 24, 42), (339, 72, 90), (339, 120, 90) })
            Add(_widgets, x, y, w, 42, Color.FromArgb(0x8C, 0x1E, 0x1E, 0x28), new CornerRadius(8));
        Add(_widgets, 392, 29, 32, 32, Colors.White, new CornerRadius(16));
        Add(_widgets, 407.4, 35, 1.4, 11, Colors.Black, default);
        Add(_widgets, 408, 44.6, 8, 1.4, Color.FromRgb(0xFF, 0x9F, 0x0A), default);
        Add(_widgets, 345, 30, 14, 3, Color.FromRgb(0xFF, 0x45, 0x3A), new CornerRadius(1.5));
        for (var i = 0; i < 15; i++) Add(_widgets, 345 + i % 5 * 6.6, 39 + i / 5 * 7, 3.4, 3.4, i == 8 ? Color.FromRgb(0xFF, 0x45, 0x3A) : Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF), new CornerRadius(1.7));
        Add(_widgets, 345, 78, 30, 30, Color.FromRgb(0xFF, 0x7A, 0x59), new CornerRadius(5));
        Add(_widgets, 381, 84, 36, 3.4, Colors.White, new CornerRadius(1.7));
        Add(_widgets, 381, 92, 24, 3, Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF), new CornerRadius(1.5));
        for (var i = 0; i < 3; i++)
        {
            var ring = new Ellipse { Width = 20, Height = 20, StrokeThickness = 3, Stroke = Theme.Brush(i == 2 ? Color.FromRgb(0xFF, 0x9F, 0x0A) : Color.FromRgb(0x30, 0xD1, 0x58)) };
            Put(_widgets, ring, 346 + i * 28, 131);
        }

        // Arama
        Add(_search, 120, 84, 200, 28, Color.FromArgb(0xD8, 0x24, 0x24, 0x2C), new CornerRadius(8));
        Put(_search, new Ellipse { Width = 9, Height = 9, StrokeThickness = 1.6, Stroke = Brushes.White }, 130, 92);
        Put(_search, new Line { X1 = 0, Y1 = 0, X2 = 3.4, Y2 = 3.4, StrokeThickness = 1.8, Stroke = Brushes.White, StrokeEndLineCap = PenLineCap.Round }, 138, 100);
        Add(_search, 150, 96, 62, 4, Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF), new CornerRadius(2));

        // Dock yokken Windows görev çubuğu yerinde durur.
        Add(_taskbar, 0, 230, W - 2, 16, Color.FromArgb(0xB0, 0x14, 0x14, 0x1C), new CornerRadius(0, 0, 11, 11));
        for (var i = 0; i < 4; i++) Add(_taskbar, 183 + i % 2 * 4.4, 234 + i / 2 * 4.4, 3.8, 3.8, Color.FromRgb(0x4C, 0xC2, 0xFF), default);
        for (var i = 1; i < 5; i++) Add(_taskbar, 184 + i * 14, 234, 8, 8, colors[i + 1], new CornerRadius(2));

        _island.HorizontalAlignment = HorizontalAlignment.Center;
        _island.VerticalAlignment = VerticalAlignment.Top;
        Child = new Grid { Children = { _taskbar, _widgets, _search, _menu, _dock, _island } };
    }

    public void Show(MacSetup setup, bool animate)
    {
        Fade(_menu, setup.MenuBar);
        Fade(_dock, setup.Dock);
        Fade(_taskbar, !setup.Dock);
        Fade(_widgets, setup.Widgets);
        Fade(_search, setup.Search);
        Fade(_launchpad, setup.Launchpad);
        (_island.Width, _island.Height, _island.Margin, _island.CornerRadius) = setup.MenuBar
            ? (78, 13, default, new CornerRadius(0, 0, 6, 6))
            : (66, 15, new Thickness(0, 6, 0, 0), new CornerRadius(7.5));

        void Fade(UIElement part, bool on)
        {
            var to = on ? 1.0 : 0;
            if (!animate || !SystemParameters.ClientAreaAnimation)
            {
                part.BeginAnimation(OpacityProperty, null);
                part.Opacity = to;
            }
            else part.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(220)));
        }
    }

    private static void Add(Canvas canvas, double x, double y, double w, double h, Color color, CornerRadius corner) =>
        Put(canvas, new Border { Width = w, Height = h, Background = Theme.Brush(color), CornerRadius = corner }, x, y);

    private static void Put(Canvas canvas, UIElement item, double x, double y)
    {
        Canvas.SetLeft(item, x);
        Canvas.SetTop(item, y);
        canvas.Children.Add(item);
    }
}
