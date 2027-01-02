using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Mac;

/// <summary>Masaüstünde, bütün uygulama pencerelerinin altında duran tek bir widget.</summary>
internal sealed class WidgetWindow : Window
{
    internal const double Edge = 16;
    private static readonly CornerRadius Corner = new(22);

    private readonly WidgetBoard _board;
    private readonly Border _glass, _tint, _remove;
    private readonly Stopwatch _clock = new();
    private Int32Rect _from, _to, _now;
    private Native.POINT _pressedAt;
    private Int32Rect _pressedBounds;
    private bool _pressed, _moving, _dragging, _closed;

    public WidgetWindow(WidgetBoard board, DesktopWidget widget, double scale)
    {
        (_board, Widget, Size) = (board, widget, widget.Size);
        Title = "Widget";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        ShowInTaskbar = false;
        ShowActivated = false;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var dark = MacStyle.IsDark;
        Resources = MacStyle.Resources(dark);

        var (w, h) = DesktopWidget.Cells(widget.Size);
        var size = WidgetGrid.SizeOf(w, h);
        View = WidgetView.Create(board.Shell, widget);
        _glass = new Border { CornerRadius = Corner };
        _tint = new Border
        {
            CornerRadius = Corner, BorderBrush = MacStyle.OuterLine(dark), BorderThickness = new Thickness(0.5),
            Child = new Border { CornerRadius = new CornerRadius(21.5), BorderBrush = MacStyle.InnerLine(dark), BorderThickness = new Thickness(0.5), Child = View },
        };
        var minus = new Border { Width = 10, Height = 2, CornerRadius = new CornerRadius(1), Background = Theme.Brush(Color.FromRgb(0x30, 0x30, 0x32)) };
        _remove = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Theme.Brush(Color.FromRgb(0xE4, 0xE4, 0xE8)), Child = minus, Margin = new Thickness(-7, -7, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(_remove, Loc.T("Widget'ı kaldır", "Remove widget"));
        _remove.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _remove.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            board.Remove(widget);
        };
        Root = new Grid
        {
            LayoutTransform = new ScaleTransform(scale, scale),
            Children =
            {
                new Grid
                {
                    Width = size.Width, Height = size.Height, Margin = new Thickness(Edge), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Children =
                    {
                        new Border { CornerRadius = Corner, Background = Brushes.Black, Margin = new Thickness(1), IsHitTestVisible = false, Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = 0.28, RenderingBias = RenderingBias.Performance } },
                        _glass, _tint, _remove,
                    },
                },
            },
        };
        Content = Root;
        Paint();

        _tint.MouseLeftButtonDown += OnDown;
        _tint.MouseMove += OnDrag;
        _tint.MouseLeftButtonUp += OnUp;
        _tint.LostMouseCapture += (_, _) => Release(false);
        _tint.MouseRightButtonUp += (_, _) => Safe.Run("Widget menüsü", () => board.OpenMenu(this));
    }

    public DesktopWidget Widget { get; }

    /// <summary>Pencere açılırkenki boy. Değişince pencere yeniden kurulur.</summary>
    public WidgetSize Size { get; }

    public WidgetView View { get; }
    public Grid Root { get; }
    public nint Handle => new WindowInteropHelper(this).Handle;
    public bool IsDragging => _dragging;

    /// <summary>Masaüstü gösterilirken veya düzenlerken widget'lar öne çıkar.</summary>
    public bool Raised { get; private set; }

    public void Tick()
    {
        View.Tick();
        Paint();
    }

    public void ShowRemove(bool on) => _remove.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    public void Raise(bool on)
    {
        if (Raised == on || Handle == 0) return;
        Raised = on;
        if (on) Native.KeepOnTop(Handle);
        else Desktop.SendToBottom(Handle);
    }

    /// <summary>Gölgesiyle birlikte ekran pikseli olarak yer.</summary>
    public void MoveTo(Int32Rect bounds, bool animate)
    {
        if (_dragging || _to.Equals(bounds)) return;
        (_from, _to) = (_now, bounds);
        if (!animate || !IsLoaded || !SystemParameters.ClientAreaAnimation)
        {
            StopMoving();
            Put(bounds);
            return;
        }

        _clock.Restart();
        if (_moving) return;
        _moving = true;
        CompositionTarget.Rendering += OnFrame;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;
        source.AddHook(Hook);
        Native.MakeOverlay(source.Handle);
        Put(_to);
        Desktop.SendToBottom(source.Handle);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        StopMoving();
        base.OnClosed(e);
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == Native.WM_DPICHANGED) Ui.Post(() => Put(_to));
        if (message != Native.WM_MOUSEACTIVATE) return 0;
        handled = true;
        return Native.MA_NOACTIVATE;
    }

    internal void Paint()
    {
        var fill = View.Fill;
        _tint.Background = fill ?? MacStyle.Tint(MacStyle.IsDark);
        _glass.Visibility = fill is null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Arkasındaki duvar kâğıdı parçası.</summary>
    public void Glass(Brush brush) => _glass.Background = brush;

    private void Put(Int32Rect b)
    {
        if (_closed || Handle == 0 || b.Width == 0) return;
        _now = b;
        Desktop.Move(Handle, b.X, b.Y, b.Width, b.Height);
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var t = Math.Min(1, _clock.Elapsed.TotalMilliseconds / 220);
        var ease = 1 - Math.Pow(1 - t, 3);
        int Mix(int a, int b) => (int)Math.Round(a + (b - a) * ease);
        Put(new Int32Rect(Mix(_from.X, _to.X), Mix(_from.Y, _to.Y), _to.Width, _to.Height));
        if (t >= 1) StopMoving();
    }

    private void StopMoving()
    {
        if (_moving) CompositionTarget.Rendering -= OnFrame;
        _moving = false;
    }

    // Sürükleme

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (!Native.GetCursorPos(out _pressedAt)) return;
        _pressed = true;
        _pressedBounds = _to;
        _tint.CaptureMouse();
    }

    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (!_pressed || !Native.GetCursorPos(out var p)) return;
        var (dx, dy) = (p.X - _pressedAt.X, p.Y - _pressedAt.Y);
        if (!_dragging && Math.Abs(dx) + Math.Abs(dy) < 8) return;
        if (!_dragging) StopMoving();
        _dragging = true;
        Root.Opacity = 0.85;
        _to = _pressedBounds with { X = _pressedBounds.X + dx, Y = _pressedBounds.Y + dy };
        Put(_to);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        var click = _pressed && !_dragging;
        Release(true);
        if (click && !_board.Editing) Safe.Run("Widget tıklama", View.Click);
    }

    private void Release(bool keep)
    {
        if (!_pressed) return;
        var dragged = _dragging;
        (_pressed, _dragging) = (false, false);
        _tint.ReleaseMouseCapture();
        if (!dragged) return;
        Root.Opacity = 1;
        if (keep) _board.Dropped(this, _to);
        else _board.Layout(true);
    }
}

/// <summary>Widget'ları açar, ızgaraya dizer ve masaüstü katmanında tutar.</summary>
internal sealed class WidgetBoard(MacShell shell) : IDisposable
{
    private readonly List<WidgetWindow> _windows = [];
    private MonitorInfo? _monitor;
    private Native.RECT _area;
    private Backdrop? _wall;
    private (AppLanguage, double, bool, MonitorInfo?) _key;
    private bool _editing;

    public MacShell Shell { get; } = shell;
    public IReadOnlyList<WidgetWindow> Windows => _windows;
    public bool IsActive => _windows.Count > 0;
    private Settings S => Shell.Island.Settings;
    private double Scale => (_monitor?.Scale ?? 1) * S.WidgetScale;

    /// <summary>Galeri açıkken widget'lar öne çıkar ve kaldırma düğmeleri görünür.</summary>
    public bool Editing
    {
        get => _editing;
        set
        {
            _editing = value;
            foreach (var window in _windows) Dress(window);
        }
    }

    public void Apply()
    {
        if (!S.MacWidgets)
        {
            Close();
            return;
        }

        var monitors = Native.Monitors();
        if ((monitors.FirstOrDefault(m => m.Primary) ?? monitors.FirstOrDefault()) is not { } monitor) return;
        if (S.Widgets is null)
        {
            S.Widgets = DesktopWidget.Defaults();
            Shell.Island.Store.Save();
        }

        var key = (S.Language, S.WidgetScale, MacStyle.IsDark, monitor);
        if (key != _key) Close();
        (_key, _monitor) = (key, monitor);
        _area = Native.WorkArea(monitor.Handle);
        _wall ??= Backdrop.FromWallpaper(monitor);
        foreach (var gone in _windows.Where(w => !S.Widgets.Contains(w.Widget) || w.Size != w.Widget.Size).ToList())
        {
            _windows.Remove(gone);
            Safe.Run("Widget kapatma", gone.Close);
        }

        foreach (var widget in S.Widgets.Where(w => _windows.All(x => x.Widget != w))) Safe.Run("Widget açma", () => _windows.Add(new WidgetWindow(this, widget, S.WidgetScale)));
        Layout(true);
    }

    private WidgetGrid Grid() => new((_area.Right - _area.Left) / Scale, (_area.Bottom - _area.Top) / Scale);

    public void Layout(bool animate)
    {
        if (S.Widgets is null) return;
        var grid = Grid();
        var spots = grid.Arrange(S.Widgets);
        foreach (var window in _windows)
        {
            var index = S.Widgets.IndexOf(window.Widget);
            // Ekrana sığmayan widget silinmez, yer açılınca geri gelir.
            if (index < 0 || spots[index] is not { } spot)
            {
                if (window.IsVisible) window.Hide();
                continue;
            }

            var bounds = grid.Bounds(spot);
            var screen = new Rect(_area.Left + bounds.X * Scale, _area.Top + bounds.Y * Scale, bounds.Width * Scale, bounds.Height * Scale);
            if (_wall is not null) window.Glass(_wall.Brush(screen));
            var edge = WidgetWindow.Edge * Scale;
            window.MoveTo(new Int32Rect((int)Math.Round(screen.X - edge), (int)Math.Round(screen.Y - edge), (int)Math.Ceiling(screen.Width + edge * 2), (int)Math.Ceiling(screen.Height + edge * 2)), animate && window.IsVisible);
            if (window.IsVisible) continue;
            window.Show();
            Dress(window);
        }
    }

    private void Dress(WidgetWindow window)
    {
        window.ShowRemove(Editing);
        window.Raise(Editing);
    }

    public void Dropped(WidgetWindow window, Int32Rect at)
    {
        var grid = Grid();
        var spots = grid.Arrange(S.Widgets!);
        var taken = S.Widgets!.Select((w, i) => (Widget: w, Spot: spots[i])).Where(x => x.Widget != window.Widget && x.Spot is not null).Select(x => x.Spot!.Value).ToList();
        var edge = WidgetWindow.Edge * Scale;
        var corner = new Point((at.X + edge - _area.Left) / Scale, (at.Y + edge - _area.Top) / Scale);
        var (w, h) = DesktopWidget.Cells(window.Widget.Size);
        var spot = grid.Nearest(corner, w, h, taken);
        Shell.Island.Store.Update(s =>
        {
            // Küçük ekranda kaymış olanlar da göründükleri yerde kalsın.
            for (var i = 0; i < s.Widgets!.Count; i++)
                if (spots[i] is { } seen) (s.Widgets[i].Column, s.Widgets[i].Row) = (seen.Column, seen.Row);
            if (spot is { } to) (window.Widget.Column, window.Widget.Row) = (to.Column, to.Row);
        });
        Layout(true);
    }

    /// <summary>Boş yer yoksa false.</summary>
    public bool Add(WidgetKind kind, WidgetSize size)
    {
        var widgets = S.Widgets ?? [];
        var (w, h) = DesktopWidget.Cells(size);
        if (Grid().First(w, h, [.. Grid().Arrange(widgets).Where(s => s is not null).Select(s => s!.Value)]) is not { } spot) return false;
        Shell.Island.Store.Update(s => (s.Widgets ??= []).Add(new DesktopWidget { Kind = kind, Size = size, Column = spot.Column, Row = spot.Row }));
        return true;
    }

    public void Remove(DesktopWidget widget) => Shell.Island.Store.Update(s => s.Widgets?.Remove(widget));

    public void OpenMenu(WidgetWindow window)
    {
        if (_monitor is null || !Native.GetCursorPos(out var p)) return;
        var menu = new MacMenu(Shell.Popups, Entries(window));
        // Galeri açıkken sahibi odur ki menü galeriyi kapatmasın.
        Shell.Popups.Open((object?)(Shell.Overlay as WidgetGallery) ?? window, menu, _monitor, _ => new Point(p.X, p.Y)).KeyPressed = menu.OnKey;
    }

    private IEnumerable<MenuEntry> Entries(WidgetWindow window)
    {
        var widget = window.Widget;
        if (window.View is PhotoWidget photo)
        {
            yield return new(Loc.T("Fotoğraf Seç…", "Choose Photo…"), photo.Choose);
            yield return MenuEntry.Line;
        }

        if (widget.Kind == WidgetKind.Weather)
        {
            yield return new(Loc.T("Şehri Değiştir…", "Change City…"), Shell.OpenSettings);
            yield return MenuEntry.Line;
        }

        var sizes = DesktopWidget.Sizes(widget.Kind);
        if (sizes.Length > 1)
        {
            foreach (var size in sizes)
                yield return new(SizeName(size), () => Shell.Island.Store.Update(_ => widget.Size = size)) { Checked = widget.Size == size };
            yield return MenuEntry.Line;
        }

        yield return new(Loc.T("Widget'ı Kaldır", "Remove Widget"), () => Remove(widget));
        yield return new(Loc.T("Widget'ları Düzenle…", "Edit Widgets…"), Shell.OpenWidgets);
    }

    public static string SizeName(WidgetSize size) => size switch { WidgetSize.Small => Loc.T("Küçük", "Small"), WidgetSize.Medium => Loc.T("Orta", "Medium"), _ => Loc.T("Büyük", "Large") };

    public void OnSecond()
    {
        if (!IsActive) return;
        if (S.Widgets?.Any(w => w.Kind == WidgetKind.Weather) == true || Editing) Shell.Weather.Poll(S.WeatherCity);
        foreach (var window in _windows) if (window.IsVisible) Safe.Run("Widget", window.Tick);
        // Dock, menü çubuğu veya görev çubuğu değişince boş alan da değişir.
        if (_monitor is not null && Native.WorkArea(_monitor.Handle) is var area && !area.Equals(_area) && area.Right > area.Left)
        {
            _area = area;
            Layout(true);
        }

        CheckDesktop();
    }

    /// <summary>Öndeki pencere değişince. Windows masaüstünü haberden biraz sonra öne aldığı için kısa aralıklarla yeniden bakılır.</summary>
    public void OnForeground()
    {
        CheckDesktop();
        if (!IsActive || !Desktop.IsDesktop(Native.GetForegroundWindow())) return;
        Safe.Forget("Widget sırası", async () =>
        {
            for (var i = 0; i < 4; i++)
            {
                await Task.Delay(70);
                Ui.Post(CheckDesktop);
            }
        });
    }

    /// <summary>"Masaüstünü göster" bütün pencereleri masaüstünün arkasına atar; widget'lar o sırada öne alınır.</summary>
    public void CheckDesktop()
    {
        if (Editing) return;
        var desktop = Desktop.IsDesktop(Native.GetForegroundWindow());
        foreach (var window in _windows)
        {
            if (!window.Raised && desktop && Desktop.IsBehindDesktop(window.Handle)) window.Raise(true);
            else if (window.Raised && !desktop) window.Raise(false);
        }
    }

    public void RefreshWall()
    {
        _wall = null;
        if (IsActive) Apply();
    }

    public void Dispose() => Close();

    private void Close()
    {
        foreach (var window in _windows) Safe.Run("Widget kapatma", window.Close);
        _windows.Clear();
        _wall = null;
    }
}

/// <summary>Ekranın altında açılan, tıklayınca widget ekleyen galeri.</summary>
internal sealed class WidgetGallery : OverlayWindow
{
    private const double BodyWidth = 820, BodyHeight = 336, Edge = 40, Preview = 0.58;
    private readonly double _dock;
    private readonly List<WidgetView> _views = [];
    private readonly TextBlock _note;
    private readonly Border _done;

    public WidgetGallery(MacShell shell, MonitorInfo monitor, Backdrop backdrop, double dockHeight) : base(shell, monitor, backdrop)
    {
        _dock = dockHeight;
        Title = Loc.T("Widget'lar", "Widgets");
        var heading = MacStyle.Text(Title, 17, FontWeights.SemiBold);
        _note = MacStyle.Text(Loc.T("Eklemek için tıkla. Masaüstündekileri sürükleyerek taşı.", "Click to add. Drag the ones on the desktop to move them."), 12, brush: "FgDim");
        _note.Margin = new Thickness(0, 2, 0, 0);
        var caption = MacStyle.Text(Loc.T("Bitti", "Done"), 13, FontWeights.Medium);
        caption.Foreground = Brushes.White;
        _done = new Border { Padding = new Thickness(16, 5, 16, 6), CornerRadius = new CornerRadius(7), Background = Theme.Brush(MacStyle.Blue), Child = caption, VerticalAlignment = VerticalAlignment.Center, Focusable = true, FocusVisualStyle = null };
        _done.MouseLeftButtonUp += (_, _) => Dismiss();
        AutomationProperties.SetName(_done, caption.Text);
        DockPanel.SetDock(_done, Dock.Right);
        var head = new DockPanel { Margin = new Thickness(22, 16, 18, 12), Children = { _done, new StackPanel { Children = { heading, _note } } } };
        DockPanel.SetDock(head, Dock.Top);

        var list = new WrapPanel { Margin = new Thickness(14, 0, 8, 12) };
        foreach (var kind in Enum.GetValues<WidgetKind>())
            foreach (var size in DesktopWidget.Sizes(kind)) list.Children.Add(Item(kind, size));
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

        var corner = new CornerRadius(20);
        var bounds = Bounds;
        var glass = new Border { CornerRadius = corner, Background = backdrop.Brush(new Rect(bounds.X + Edge * monitor.Scale, bounds.Y + Edge * monitor.Scale, BodyWidth * monitor.Scale, BodyHeight * monitor.Scale)) };
        Content = new Grid
        {
            Children =
            {
                new Grid
                {
                    Width = BodyWidth, Height = BodyHeight, Margin = new Thickness(Edge),
                    Children =
                    {
                        new Border { CornerRadius = corner, Background = Brushes.Black, Margin = new Thickness(1), Effect = new DropShadowEffect { BlurRadius = 36, ShadowDepth = 8, Direction = 270, Opacity = Dark ? 0.6 : 0.35, RenderingBias = RenderingBias.Performance } },
                        glass,
                        new Border
                        {
                            CornerRadius = corner, Background = MacStyle.Tint(Dark), BorderBrush = MacStyle.OuterLine(Dark), BorderThickness = new Thickness(0.5),
                            Child = new Border { CornerRadius = new CornerRadius(19.5), BorderBrush = MacStyle.InnerLine(Dark), BorderThickness = new Thickness(0.5), Child = new DockPanel { Children = { head, scroll } } },
                        },
                    },
                },
            },
        };
        shell.Island.Second += Tick;
        Closed += (_, _) =>
        {
            shell.Island.Second -= Tick;
            shell.Widgets.Editing = false;
        };
    }

    protected override Int32Rect Bounds
    {
        get
        {
            var (w, h) = ((BodyWidth + Edge * 2) * Monitor.Scale, (BodyHeight + Edge * 2) * Monitor.Scale);
            return new Int32Rect((int)(Monitor.X + (Monitor.Width - w) / 2), (int)(Monitor.Y + Monitor.Height - h + (Edge - 12 - _dock) * Monitor.Scale), (int)w, (int)h);
        }
    }

    protected override IInputElement FocusTarget => _done;

    protected override void OnOpened()
    {
        Shell.Widgets.Editing = true;
        Native.KeepOnTop(Handle); // Öne çıkan widget'lar galeriyi örtmesin.
    }

    protected override void OnKey(KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Dismiss();
        }
        else base.OnKey(e);
    }

    private void Tick()
    {
        foreach (var view in _views) Safe.Run("Widget önizleme", view.Tick);
    }

    private StackPanel Item(WidgetKind kind, WidgetSize size)
    {
        var (w, h) = DesktopWidget.Cells(size);
        var natural = WidgetGrid.SizeOf(w, h);
        var view = WidgetView.Create(Shell, new DesktopWidget { Kind = kind, Size = size });
        _views.Add(view);
        var card = new Border { Width = natural.Width, Height = natural.Height, CornerRadius = new CornerRadius(22), Child = view, IsHitTestVisible = false };
        if (view.Fill is { } fill) card.Background = fill;
        else card.SetResourceReference(Border.BackgroundProperty, "Card");
        // Büyük boy küçük boyla aynı yükseklikte görünsün, liste düzgün dursun.
        var scale = Preview / (size == WidgetSize.Large ? 2.09 : 1);
        card.LayoutTransform = new ScaleTransform(scale, scale);
        var frame = new Border { Child = card, CornerRadius = new CornerRadius(14), Padding = new Thickness(5), Background = Brushes.Transparent };
        var name = MacStyle.Text(WidgetView.TitleOf(kind), 11.5, FontWeights.Medium);
        var about = MacStyle.Text(WidgetBoard.SizeName(size), 10.5, brush: "FgDim");
        (name.HorizontalAlignment, about.HorizontalAlignment) = (HorizontalAlignment.Center, HorizontalAlignment.Center);
        var item = new StackPanel { Margin = new Thickness(3, 0, 3, 8), Background = Brushes.Transparent, Children = { frame, name, about } };
        AutomationProperties.SetName(item, $"{name.Text}, {about.Text}");
        item.MouseEnter += (_, _) => frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        item.MouseLeave += (_, _) => frame.Background = Brushes.Transparent;
        item.MouseLeftButtonUp += (_, _) => Safe.Run("Widget ekleme", () =>
        {
            if (!Shell.Widgets.Add(kind, size)) _note.Text = Loc.T("Masaüstünde bu boyda boş yer kalmadı.", "There's no room left for this size.");
            else Native.KeepOnTop(Handle);
        });
        return item;
    }
}
