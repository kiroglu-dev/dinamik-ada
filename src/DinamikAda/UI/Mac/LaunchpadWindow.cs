using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Mac;

/// <summary>Bulanık duvar kâğıdı üstünde, sayfalara bölünmüş uygulama ekranı.</summary>
internal sealed class LaunchpadWindow : OverlayWindow
{
    private sealed record Cell(AppEntry App, Grid Box, Border Plate);

    private readonly TextBox _box;
    private readonly TextBlock _hint, _empty;
    private readonly Grid _root;
    private readonly Canvas _pages = new();
    private readonly TranslateTransform _slide = new();
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly List<Cell> _cells = [];
    private readonly Size _size;
    private readonly double _top, _bottom, _side;
    private readonly LaunchGrid _grid;
    private int _page, _selected = -1;
    private DateTime _wheelAt;
    private Point? _pressedAt;
    private double _pressedSlide;
    private bool _swiping;

    public LaunchpadWindow(MacShell shell, MonitorInfo monitor, Backdrop backdrop, double dockHeight) : base(shell, monitor, backdrop, true)
    {
        Title = Loc.T("Uygulamalar", "Launchpad");
        _size = new Size(monitor.Width / monitor.Scale, monitor.Height / monitor.Scale);
        // Üstte çentiğe ve arama kutusuna, altta sayfa noktalarına ve Dock'a yer kalır.
        (_top, _bottom) = (Math.Max(96, _size.Height * 0.115), dockHeight + 46);
        _side = _size.Width * 0.09;
        _grid = LaunchGrid.Fit(_size.Width - _side * 2, _size.Height - _top - _bottom);

        _box = new TextBox
        {
            FontFamily = MacStyle.Font, FontSize = 13, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 100, FocusVisualStyle = null,
        };
        _box.SetResourceReference(ForegroundProperty, "Fg");
        _box.SetResourceReference(TextBox.CaretBrushProperty, "Fg");
        AutomationProperties.SetName(_box, Loc.T("Uygulama ara", "Search apps"));
        _box.TextChanged += (_, _) => Safe.Run("Uygulama arama", Fill);
        _hint = MacStyle.Text(Loc.T("Ara", "Search"), 13, brush: "FgDim");
        (_hint.IsHitTestVisible, _hint.Margin) = (false, new Thickness(3, 0, 0, 0));
        var glass = Make.Text("Icon", "\uE721", 12);
        glass.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        (glass.Margin, glass.VerticalAlignment) = (new Thickness(9, 1, 5, 0), VerticalAlignment.Center);
        DockPanel.SetDock(glass, Dock.Left);
        var search = new Border
        {
            Width = 240, Height = 28, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(0.75), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, _top - 52, 0, 0), Background = Theme.Brush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)), BorderBrush = Theme.Brush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)),
            Child = new DockPanel { Children = { glass, new Grid { Children = { _hint, _box } } } },
        };
        search.MouseLeftButtonUp += (_, e) => e.Handled = true;

        _empty = MacStyle.Text(Loc.T("Sonuç Yok", "No Results"), 22, brush: "FgDim");
        (_empty.HorizontalAlignment, _empty.Visibility) = (HorizontalAlignment.Center, Visibility.Collapsed);
        _dots.Margin = new Thickness(0, 0, 0, dockHeight + 14);
        _pages.RenderTransform = _slide;
        _root = new Grid
        {
            Width = _size.Width, Height = _size.Height, ClipToBounds = true, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1),
            Children = { _pages, _empty, search, _dots },
        };
        Content = new Grid
        {
            Background = backdrop.Brush(new Rect(monitor.X, monitor.Y, monitor.Width, monitor.Height)),
            Children = { new Border { Background = Theme.Brush(Color.FromArgb(0x4A, 0, 0, 0)) }, _root },
        };

        MouseWheel += (_, e) =>
        {
            // Dokunmatik yüzey tek kaydırmada onlarca küçük adım yollar.
            if (DateTime.UtcNow - _wheelAt < TimeSpan.FromMilliseconds(380)) return;
            _wheelAt = DateTime.UtcNow;
            Go(_page + (e.Delta < 0 ? 1 : -1));
        };
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            // Menüyü kapatmak için yapılan tıklama ekranı da kapatmasın.
            _pressedAt = Shell.Popups.IsOpen || DateTime.UtcNow - Shell.Popups.ClosedAt < TimeSpan.FromMilliseconds(300) ? null : e.GetPosition(this);
            _pressedSlide = _slide.X;
            _swiping = false;
        };
        PreviewMouseMove += (_, e) => Swipe(e);
        PreviewMouseLeftButtonUp += OnUp;
        shell.Apps.Changed += Fill;
        Closed += (_, _) => shell.Apps.Changed -= Fill;
        shell.Apps.Refresh();
        Fill();
    }

    protected override Int32Rect Bounds => new(Monitor.X, Monitor.Y, Monitor.Width, Monitor.Height);
    protected override IInputElement FocusTarget => _box;

    internal FrameworkElement Root => _root;
    internal int Count => _cells.Count;
    internal int PageCount => _grid.Pages(_cells.Count);

    internal void Type(string text) => _box.Text = text;

    internal void OpenMenuAt(int index) => OpenMenu(_cells[index].App, _cells[index].Box.PointToScreen(new Point(60, 60)));

    protected override void OnOpened()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        foreach (var property in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            _root.RenderTransform.BeginAnimation(property, new DoubleAnimation(1.12, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
    }

    private void Fill()
    {
        var query = _box.Text.Trim();
        _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var hidden = Shell.Island.Settings.LaunchpadHidden;
        // Gizlenen uygulama adıyla arayınca yine bulunur.
        var apps = query.Length == 0
            ? Shell.Apps.Apps.Where(a => !hidden.Contains(a.Id))
            : Shell.Apps.Apps.Select(a => (App: a, Score: TextMatch.Score(query, a.Name))).Where(x => x.Score > 0).OrderByDescending(x => x.Score).Select(x => x.App);

        _cells.Clear();
        _pages.Children.Clear();
        foreach (var app in apps) Add(app);
        (_empty.Text, _empty.Visibility) = (Shell.Apps.Apps.Count == 0 ? Loc.T("Uygulamalar okunuyor…", "Loading apps…") : Loc.T("Sonuç Yok", "No Results"), _cells.Count == 0 ? Visibility.Visible : Visibility.Collapsed);
        _selected = -1;
        _page = Math.Clamp(query.Length == 0 ? _page : 0, 0, PageCount - 1);
        if (query.Length > 0 && _cells.Count > 0) Select(0);
        BuildDots();
        Go(_page, false);
    }

    private void Add(AppEntry app)
    {
        var image = new Image { Width = _grid.Icon, Height = _grid.Icon };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        // Simgesi okunamayan uygulamada boşluk yerine sade bir kutu durur.
        var letter = MacStyle.Text(app.Name[..1].ToUpper(Loc.Culture), _grid.Icon * 0.42, FontWeights.SemiBold);
        letter.HorizontalAlignment = HorizontalAlignment.Center;
        var inset = _grid.Icon * 0.09;
        var blank = new Border { Margin = new Thickness(inset), CornerRadius = new CornerRadius(_grid.Icon * 0.2), Background = Theme.Brush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)), Child = letter, Visibility = Visibility.Collapsed };
        IconService.Load(app.Icon, icon =>
        {
            image.Source = icon;
            blank.Visibility = icon is null ? Visibility.Visible : Visibility.Collapsed;
            image.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { FillBehavior = FillBehavior.Stop });
        });
        var picture = new Grid { Width = _grid.Icon, Height = _grid.Icon, Children = { blank, image } };
        var name = MacStyle.Text(app.Name, 12.5);
        (name.HorizontalAlignment, name.Margin, name.MaxWidth) = (HorizontalAlignment.Center, new Thickness(0, 7, 0, 0), _grid.CellWidth - 14);
        name.Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Direction = 270, Opacity = 0.5 };
        var plate = new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Children = { picture, name } }, Background = Brushes.Transparent,
        };
        var box = new Grid { Width = _grid.CellWidth, Height = _grid.CellHeight, Children = { plate } };
        AutomationProperties.SetName(plate, app.Name);
        if (app.Name.Length > 14) plate.ToolTip = app.Name;
        plate.MouseLeftButtonDown += (_, _) => image.Opacity = 0.6;
        plate.MouseLeave += (_, _) => image.Opacity = 1;
        plate.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenMenu(app, plate.PointToScreen(e.GetPosition(plate)));
        };
        var index = _cells.Count;
        var (column, row) = _grid.Cell(index);
        Canvas.SetLeft(box, _grid.PageOf(index) * _size.Width + _side + column * _grid.CellWidth);
        Canvas.SetTop(box, _top + row * _grid.CellHeight);
        _cells.Add(new Cell(app, box, plate));
        _pages.Children.Add(box);
    }

    // Sayfalar

    private void BuildDots()
    {
        _dots.Children.Clear();
        if (PageCount < 2) return;
        for (var i = 0; i < PageCount; i++)
        {
            var page = i;
            var dot = new Border { Width = 20, Height = 20, Background = Brushes.Transparent, Child = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = Brushes.White } };
            AutomationProperties.SetName(dot, Loc.T($"{i + 1}. sayfa", $"Page {i + 1}"));
            dot.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                Go(page);
            };
            _dots.Children.Add(dot);
        }
    }

    private void Go(int page, bool animate = true)
    {
        _page = Math.Clamp(page, 0, PageCount - 1);
        for (var i = 0; i < _dots.Children.Count; i++) _dots.Children[i].Opacity = i == _page ? 1 : 0.4;
        var target = -_page * _size.Width;
        if (!animate || !SystemParameters.ClientAreaAnimation)
        {
            _slide.BeginAnimation(TranslateTransform.XProperty, null);
            _slide.X = target;
            return;
        }

        _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(360)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void Swipe(MouseEventArgs e)
    {
        if (_pressedAt is not { } from || e.LeftButton != MouseButtonState.Pressed) return;
        var move = e.GetPosition(this).X - from.X;
        if (!_swiping && Math.Abs(move) < 12) return;
        _swiping = true;
        // İlk ve son sayfanın dışına çekerken direnç hissedilir.
        var x = _pressedSlide + move;
        var last = -(PageCount - 1) * _size.Width;
        _slide.BeginAnimation(TranslateTransform.XProperty, null);
        _slide.X = x > 0 ? x * 0.3 : x < last ? last + (x - last) * 0.3 : x;
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        var (from, swiped) = (_pressedAt, _swiping);
        (_pressedAt, _swiping) = (null, false);
        if (from is not { } start) return;
        if (swiped)
        {
            var move = e.GetPosition(this).X - start.X;
            Go(_page + (move < -70 ? 1 : move > 70 ? -1 : 0));
            e.Handled = true;
            return;
        }

        if (e.OriginalSource is not DependencyObject source) return;
        if (_cells.FirstOrDefault(c => c.Plate == source || c.Plate.IsAncestorOf(source)) is { } cell)
        {
            e.Handled = true;
            Run(cell.App);
        }
        else if (ReferenceEquals(source, ((Grid)Content).Children[0])) Dismiss(); // Boş yere tıklandı.
    }

    // Seçim ve klavye

    private void Select(int index)
    {
        if (_selected >= 0 && _selected < _cells.Count) _cells[_selected].Plate.Background = Brushes.Transparent;
        _selected = index;
        if (index < 0) return;
        _cells[index].Plate.Background = Theme.Brush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        if (_grid.PageOf(index) != _page) Go(_grid.PageOf(index));
    }

    protected override void OnKey(KeyEventArgs e)
    {
        var (dx, dy) = e.Key switch { Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1), _ => (0, 0) };
        e.Handled = true;
        if ((dx, dy) != (0, 0))
        {
            if (Keyboard.Modifiers == ModifierKeys.Control) Go(_page + dx);
            else if (_cells.Count > 0) Select(_selected < 0 ? _page * _grid.PerPage : _grid.Move(_selected, dx, dy, _cells.Count));
        }
        else if (e.Key is Key.PageDown or Key.PageUp) Go(_page + (e.Key == Key.PageDown ? 1 : -1));
        else if (e.Key == Key.Enter && _selected >= 0) Run(_cells[_selected].App);
        else if (e.Key == Key.Escape && _box.Text.Length > 0) _box.Clear();
        else
        {
            e.Handled = false;
            base.OnKey(e);
        }
    }

    private void Run(AppEntry app) => Leave(() => DinamikAda.Services.Shell.Open(app.Target));

    private void OpenMenu(AppEntry app, Point at)
    {
        var menu = new MacMenu(Shell.Popups, Entries(app));
        Shell.Popups.Open(this, menu, Monitor, _ => at).KeyPressed = menu.OnKey;
    }

    private IEnumerable<MenuEntry> Entries(AppEntry app)
    {
        yield return new(Loc.T("Aç", "Open"), () => Run(app));
        yield return MenuEntry.Line;
        if (Shell.Dock is { } dock)
        {
            var pinned = dock.IsPinned(app.Key);
            yield return new(Loc.T("Dock'ta Tut", "Keep in Dock"), () => dock.SetPin(new DockPin { Key = app.Key, Target = app.Target, Name = app.Name }, !pinned)) { Checked = pinned };
        }

        if (File.Exists(app.Path)) yield return new(Loc.T("Dosya Gezgini'nde Göster", "Show in File Explorer"), () => Leave(() => DinamikAda.Services.Shell.Reveal(app.Path)));
        var hidden = Shell.Island.Settings.LaunchpadHidden.Contains(app.Id);
        yield return new(hidden ? Loc.T("Yeniden Göster", "Show Again") : Loc.T("Bu Ekrandan Gizle", "Hide from Launchpad"), () =>
        {
            Shell.Island.Store.Update(s => s.LaunchpadHidden = hidden ? [.. s.LaunchpadHidden.Where(id => id != app.Id)] : [.. s.LaunchpadHidden, app.Id]);
            Fill();
        });
        yield return MenuEntry.Line;
        yield return new(Loc.T("Kaldır…", "Uninstall…"), () => Leave(() => DinamikAda.Services.Shell.Open("ms-settings:appsfeatures")));
    }
}
