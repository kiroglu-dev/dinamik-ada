using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI;

/// <summary>
/// Bir ekrandaki ada. Pencerenin boyutu sabittir, yalnızca içindeki biçim hareket eder;
/// böylece animasyon sırasında pencere titremez. Saydam alanlar tıklamayı alttaki uygulamaya geçirir.
/// </summary>
public sealed class IslandWindow : Window
{
    private const double BaseWidth = 720, BaseHeight = 420, EdgeMargin = 16, BubbleGap = 8;
    private static readonly TimeSpan CollapseDelay = TimeSpan.FromMilliseconds(320);

    private sealed class Layer
    {
        public readonly FrameworkElement View;
        public readonly ScaleTransform Scale = new(1, 1);
        public readonly TranslateTransform Move = new();
        public bool Shown;

        public Layer(FrameworkElement view)
        {
            View = view;
            view.HorizontalAlignment = HorizontalAlignment.Left;
            view.VerticalAlignment = VerticalAlignment.Top;
            view.RenderTransformOrigin = new Point(0.5, 0);
            view.RenderTransform = new TransformGroup { Children = { Scale, Move } };
            view.Visibility = Visibility.Collapsed;
            view.Opacity = 0;
        }
    }

    private readonly IslandController _c;
    private readonly Grid _root = new() { Width = BaseWidth, Height = BaseHeight };
    private readonly IslandShape _shape = new();
    private readonly Grid _content = new();
    private readonly Border _edge = new() { Height = 2, Width = 220, VerticalAlignment = VerticalAlignment.Top };
    private readonly BubbleView _bubble;
    private readonly TranslateTransform _bubbleMove = new();
    private readonly ScaleTransform _bubbleScale = new();
    private readonly CompactView _compactView;
    private readonly HudView _hudView;
    private readonly ExpandedView _expandedView;
    private readonly QuestionView _questionView;
    private readonly Layer _compact, _hud, _expanded, _question;
    private readonly DispatcherTimer _pointer = new() { Interval = TimeSpan.FromMilliseconds(60) };

    private readonly Spring _w = new(120), _h = new(34), _top = new(8), _topRadius = new(17), _bottomRadius = new(17),
        _flare = new(0), _hide = new(0), _bubbleSize = new(0, 0.005);

    private TimeSpan _lastFrame;
    private bool _animating, _isOpen, _hover, _closed, _suppressOpen;
    private DateTime _hoverSince, _leftAt;
    private ShapeMetrics _target;
    private Color? _album;

    public IslandWindow(IslandController controller, MonitorInfo monitor)
    {
        _c = controller;
        Monitor = monitor;
        Title = "Dinamik Ada";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = monitor.X;
        Top = monitor.Y;
        Width = BaseWidth * controller.Settings.Scale;
        Height = BaseHeight * controller.Settings.Scale;
        UseLayoutRounding = true;

        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/DinamikAda;component/UI/Styles.xaml", UriKind.Relative) });

        _compactView = new CompactView(controller);
        _hudView = new HudView(controller);
        _expandedView = new ExpandedView(controller, this);
        _questionView = new QuestionView(controller);
        _bubble = new BubbleView(controller)
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new TransformGroup { Children = { _bubbleScale, _bubbleMove } },
            Visibility = Visibility.Collapsed,
        };
        (_compact, _hud, _expanded, _question) = (new Layer(_compactView), new Layer(_hudView), new Layer(_expandedView), new Layer(_questionView));
        foreach (var layer in Layers) _content.Children.Add(layer.View);

        // Gizli adayı geri çağırmak için ekranın en üstünde neredeyse görünmez bir şerit.
        _edge.Background = Theme.Brush(Color.FromArgb(1, 0, 0, 0));
        _root.Children.Add(_edge);
        _root.Children.Add(_bubble);
        _root.Children.Add(_shape);
        _root.Children.Add(_content);
        _root.LayoutTransform = new ScaleTransform(controller.Settings.Scale, controller.Settings.Scale);
        Content = _root;

        _pointer.Tick += (_, _) => Safe.Run("Fare izleme", TrackPointer);
        _root.MouseMove += (_, _) => BeginHover();
        _root.MouseLeftButtonUp += OnClick;
        _root.MouseRightButtonUp += (_, _) => _c.OpenSettings();
        _root.MouseWheel += OnWheel;
        _bubble.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Open(_c.Activity.Secondary switch
            {
                ActivityKind.Timer => IslandTab.Timer,
                ActivityKind.Agent => IslandTab.Agent,
                _ => IslandTab.Home,
            });
        };
        _root.AllowDrop = true;
        _root.DragEnter += OnDrag;
        _root.DragOver += OnDrag;
        _root.Drop += OnDrop;

        ApplySettings();
        Evaluate();
        SnapAll();
    }

    public MonitorInfo Monitor { get; private set; }
    public nint Handle => new WindowInteropHelper(this).Handle;
    public bool IsExpanded => _isOpen;
    public bool IsBusy => _isOpen || _hover || _c.Question is not null;
    public bool IsOnScreen => !_closed && _c.FullscreenMonitor != Monitor.Handle;

    private Layer[] Layers => [_compact, _hud, _expanded, _question];
    private bool Reduced => _c.Settings.Motion == MotionStyle.Reduced || !SystemParameters.ClientAreaAnimation;

    public void ApplySettings()
    {
        _album = null;
        ApplyTheme(true);
        Place();
        Evaluate();
    }

    public void StayOnTop()
    {
        if (!_closed && new WindowInteropHelper(this).Handle is var hwnd and not 0) Native.KeepOnTop(hwnd);
    }

    public void MoveTo(MonitorInfo monitor)
    {
        Monitor = monitor;
        Place();
        Evaluate();
    }

    public void Open(IslandTab? tab = null)
    {
        if (tab is { } t) _expandedView.Select(t);
        else if (!_isOpen) _expandedView.SelectDefault();
        if (!_isOpen)
        {
            _c.Mac.CloseSurfaces(); // Açılan ada menülerin ve aramanın üstüne binmesin.
            _isOpen = true;
            _leftAt = default;
            _expandedView.Enter();
        }

        _pointer.Start();
        Evaluate();
    }

    public void Collapse()
    {
        if (!_isOpen) return;
        _isOpen = false;
        // Kapandıktan hemen sonra fare hâlâ üstündeyse yeniden açılmasın.
        _suppressOpen = true;
        _expandedView.Leave();
        Evaluate();
    }

    /// <summary>Açık ada soruyu örtmesin. Dosya sürüklenirken dokunulmaz, soru sürükleme bitince görünür.</summary>
    public void MakeRoomForQuestion()
    {
        if (!_expandedView.HoldOpen) Collapse();
    }

    /// <summary>Duruma bakar, gösterilecek katmanı ve hedef biçimi seçer.</summary>
    public void Evaluate()
    {
        if (_closed) return;
        ApplyTheme(false);
        var s = _c.Settings;
        IslandState state;
        Layer layer;
        double w, h;

        var question = _isOpen ? null : _c.Question;
        _questionView.Show(question);
        if (_isOpen)
        {
            (layer, state) = (_expanded, IslandState.Expanded);
            (w, h) = (_expandedView.PageSize.Width, _expandedView.PageSize.Height);
        }
        else if (question is not null)
        {
            (layer, state) = (_question, IslandState.Expanded);
            (w, h) = (_questionView.Width, _questionView.Height);
        }
        else if (_c.Hud.Current is { } hud)
        {
            (layer, state) = (_hud, IslandState.Hud);
            _hudView.Show(hud);
            (w, h) = (_hudView.Width, _hudView.Height);
        }
        else
        {
            _compactView.Update();
            state = _compactView.IsIdle && !_hover ? IslandState.Idle : IslandState.Compact;
            layer = _compact;
            (w, h) = (_compactView.Width, _compactView.Height);
        }

        var nudge = _hover && !_isOpen && state == IslandState.Compact;
        _target = IslandGeometry.Metrics(s.Mode, state, w + (nudge ? 8 : 0), h + (nudge ? 2 : 0), s.TopGap, s.Roundness, s.NotchFlare);
        var thin = s.Mode == IslandMode.Line && state == IslandState.Idle;
        foreach (var l in Layers) Reveal(l, l == layer && !thin);

        var secondary = state is IslandState.Compact && !_isOpen ? _c.Activity.Secondary : ActivityKind.None;
        if (secondary != ActivityKind.None) _bubble.Update(secondary);

        var idleHidden = s.AutoHideIdle && state == IslandState.Idle && !_hover;
        var hidden = idleHidden || !IsOnScreen;

        var growing = _target.Height >= _h.Value;
        foreach (var spring in new[] { _w, _h, _top, _topRadius, _bottomRadius, _flare, _hide, _bubbleSize })
        {
            spring.Response = s.Motion == MotionStyle.Lively ? 0.42 : 0.46;
            spring.Damping = s.Motion != MotionStyle.Lively ? 1 : growing ? 0.74 : 0.86;
        }

        _hide.Damping = 1;
        (_w.Target, _h.Target, _top.Target) = (_target.Width, _target.Height, _target.Top);
        (_topRadius.Target, _bottomRadius.Target, _flare.Target) = (_target.TopRadius, _target.BottomRadius, _target.Flare);
        _hide.Target = hidden ? -(_target.Height + _target.Top + 24) : 0;
        _bubbleSize.Target = secondary != ActivityKind.None && !hidden ? 1 : 0;
        _edge.Visibility = idleHidden && IsOnScreen ? Visibility.Visible : Visibility.Collapsed;
        if (!hidden && Visibility != Visibility.Visible && IsLoaded) Visibility = Visibility.Visible;

        if (Reduced) SnapAll();
        else Animate();
        _c.Mac.OnIsland(this);
    }

    /// <summary>Adanın ekranın ortasından sola ve sağa kapladığı genişlik. Gizliyken 0.</summary>
    public (double Left, double Right) Span
    {
        get
        {
            if (_hide.Target < 0) return (0, 0);
            var half = (_target.Width / 2 + _target.Flare + 8) * _c.Settings.Scale;
            return (half, half + (_bubbleSize.Target > 0 ? 52 * _c.Settings.Scale : 0));
        }
    }

    /// <summary>Açık sekmenin boyutu değiştiğinde çağrılır.</summary>
    public void PageResized()
    {
        if (_isOpen) Evaluate();
    }

    internal void SnapAll()
    {
        foreach (var spring in new[] { _w, _h, _top, _topRadius, _bottomRadius, _flare, _hide, _bubbleSize }) spring.Snap(spring.Target);
        Draw();
        Settled();
    }

    /// <summary>Katman geçişlerini beklemeden son haline getirir (ekran görüntüsü için).</summary>
    internal void FinishTransitions()
    {
        foreach (var layer in Layers)
        {
            foreach (var property in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
                layer.Scale.BeginAnimation(property, null);
            (layer.Scale.ScaleX, layer.Scale.ScaleY) = (1, 1);
            layer.View.BeginAnimation(OpacityProperty, null);
            layer.View.Opacity = layer.Shown ? 1 : 0;
            layer.View.Visibility = layer.Shown ? Visibility.Visible : Visibility.Collapsed;
        }

        SnapAll();
    }

    /// <summary>Ekran görüntüsü alınırken fare izlenmez, yoksa ada kendiliğinden kapanır.</summary>
    internal bool IsPreview { get; init; }

    internal Rect ShapeBounds => _shape.Geometry.Bounds;
    internal Grid Root => _root;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        if (!_c.Settings.HardwareRendering) source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;
        source.AddHook(Hook);
        Native.MakeOverlay(source.Handle);
        Place();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _pointer.Stop();
        StopAnimation();
        _expandedView.Dispose();
        _compactView.Dispose();
        _questionView.Dispose();
        _bubble.Dispose();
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
        }

        return 0;
    }

    private void Place()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (_closed || hwnd == 0) return;
        // Ölçek değişmiş olabilir, güncel değeri kullan.
        Monitor = Native.Monitors().FirstOrDefault(m => m.Handle == Monitor.Handle) ?? Monitor;
        var scale = Monitor.Scale * _c.Settings.Scale;
        var w = (int)Math.Round(BaseWidth * scale);
        var h = (int)Math.Round(BaseHeight * scale);
        var x = _c.Settings.IslandPlace switch
        {
            HorizontalPlace.Left => Monitor.X,
            HorizontalPlace.Right => Monitor.X + Monitor.Width - w,
            _ => Monitor.X + (Monitor.Width - w) / 2,
        };
        Native.Place(hwnd, x, Monitor.Y, w, h);
    }

    private void ApplyTheme(bool force)
    {
        var album = _c.Media.State?.Dominant;
        if (!force && album == _album) return;
        _album = album;
        (_shape.Fill, _shape.Outline) = Theme.Apply(Resources, _c.Settings, album);
        _bubble.Fill(_shape.Fill, _shape.Outline);
        _shape.InvalidateVisual();
    }

    private void Reveal(Layer layer, bool show)
    {
        if (layer.Shown == show) return;
        layer.Shown = show;
        if (show) layer.View.Visibility = Visibility.Visible;
        if (Reduced)
        {
            layer.View.BeginAnimation(OpacityProperty, null);
            layer.View.Opacity = show ? 1 : 0;
            if (!show) layer.View.Visibility = Visibility.Collapsed;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(show ? 240 : 110);
        var fade = new DoubleAnimation(show ? 1 : 0, duration) { BeginTime = TimeSpan.FromMilliseconds(show ? 70 : 0) };
        if (!show)
        {
            fade.Completed += (_, _) =>
            {
                if (!layer.Shown) layer.View.Visibility = Visibility.Collapsed;
            };
        }

        layer.View.BeginAnimation(OpacityProperty, fade);
        var scale = show
            ? new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(360)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }
            : new DoubleAnimation(0.94, duration);
        layer.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        layer.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
    }

    private void Animate()
    {
        if (_animating) return;
        _animating = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopAnimation()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e) => Safe.Run("Animasyon", () =>
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return; // WPF aynı kare için birden çok kez çağırabilir.
        var dt = _lastFrame == TimeSpan.Zero ? 1.0 / 60 : (now - _lastFrame).TotalSeconds;
        _lastFrame = now;
        var moving = false;
        foreach (var spring in new[] { _w, _h, _top, _topRadius, _bottomRadius, _flare, _hide, _bubbleSize }) moving |= spring.Step(dt);
        Draw();
        if (moving) return;
        StopAnimation();
        Settled();
    });

    private void Settled()
    {
        // Tam ekranda pencere tamamen kaldırılır ki oyunlara hiç yük bindirmesin.
        if (!IsOnScreen && IsLoaded) Visibility = Visibility.Hidden;
    }

    private double CenterX(double width, double flare) => _c.Settings.IslandPlace switch
    {
        HorizontalPlace.Left => EdgeMargin + flare + width / 2,
        HorizontalPlace.Right => BaseWidth - EdgeMargin - flare - width / 2,
        _ => BaseWidth / 2,
    };

    private void Draw()
    {
        var w = Math.Max(4, _w.Value);
        var h = Math.Max(3, _h.Value);
        var flare = Math.Max(0, _flare.Value);
        var top = Math.Max(0, _top.Value) + _hide.Value;
        var cx = CenterX(w, flare);
        var geometry = IslandGeometry.Build(cx, new ShapeMetrics(w, h, _topRadius.Value, _bottomRadius.Value, flare, top));
        _shape.ShadowStrength = _c.Settings.Shadow ? Math.Clamp((h - 44) / 70, 0, 1) : 0;
        _shape.Geometry = geometry;
        _content.Clip = geometry;

        foreach (var layer in Layers)
        {
            if (layer.View.Visibility != Visibility.Visible) continue;
            layer.Move.X = cx - layer.View.Width / 2;
            // Küçük katmanlar yaylanırken ortada kalsın, açık görünüm üstten hizalı olsun.
            layer.Move.Y = layer == _expanded || layer == _question ? top : top + (h - layer.View.Height) / 2;
        }

        var b = Math.Clamp(_bubbleSize.Value, 0, 1.2);
        _bubble.Visibility = b > 0.02 ? Visibility.Visible : Visibility.Collapsed;
        if (b <= 0.02) return;
        var side = _c.Settings.IslandPlace == HorizontalPlace.Right ? -1 : 1;
        var size = _bubble.Width;
        // Ana adanın içinden ayrılıyormuş gibi kayarak çıkar.
        var offset = w / 2 + flare + (BubbleGap + size / 2) * b - size / 2 * (1 - b);
        var fit = _c.Settings.CompactHeight / 34;
        _bubbleScale.ScaleX = _bubbleScale.ScaleY = b * fit;
        _bubbleMove.X = cx + side * offset - size / 2;
        _bubbleMove.Y = Math.Max(top, (_c.Settings.MacMenuBar ? 0 : 3) + _hide.Value) + (Math.Min(h, _c.Settings.CompactHeight + 2) - size) / 2;
    }

    private void BeginHover()
    {
        if (_hover) return;
        _hover = true;
        _hoverSince = DateTime.UtcNow;
        _pointer.Start();
        Evaluate();
    }

    /// <summary>
    /// Biçim küçülürken WPF'in fare-çıktı olayı kaçabildiği için imleç, yalnızca üzerindeyken, elle izlenir.
    /// </summary>
    private void TrackPointer()
    {
        if (IsPreview) return;
        var inside = PointerInside();
        var now = DateTime.UtcNow;
        if (inside)
        {
            _leftAt = default;
            if (_isOpen) return;
            if (_c.Question is not null)
            {
                _suppressOpen = true; // Yanıttan sonra fare hâlâ üstündeyken ada birden açılmasın.
                return;
            }

            if (_c.Hud.Current is { } hud)
            {
                if (hud.Kind is HudKind.Notification or HudKind.Alarm or HudKind.Device) _c.HoldHud();
                _hoverSince = now; // Bilgi kaybolunca ada birden açılmasın.
                return;
            }

            if (_hover && !_suppressOpen && _c.Settings.Trigger == ExpandTrigger.Hover
                && (now - _hoverSince).TotalMilliseconds >= _c.Settings.HoverDelayMs) Open();
            return;
        }

        _suppressOpen = false;
        if (_leftAt == default) _leftAt = now;
        if (_isOpen)
        {
            // Sürükleme veya kaydırma sürerken kapanma.
            if (Mouse.Captured is not null || _expandedView.HoldOpen || now - _leftAt < CollapseDelay) return;
            _hover = false;
            Collapse();
        }

        _suppressOpen = false;
        _hover = false;
        _pointer.Stop();
        Evaluate();
    }

    private bool PointerInside()
    {
        if (!Native.GetCursorPos(out var p) || PresentationSource.FromVisual(_root) is null) return false;
        var at = _root.PointFromScreen(new Point(p.X, p.Y));
        var cx = CenterX(_target.Width, _target.Flare);
        var box = new Rect(cx - _target.Width / 2, 0, _target.Width, _target.Top + Math.Max(_target.Height, 12));
        box.Inflate(6, 4);
        if (box.Contains(at)) return true;
        return !_isOpen && _bubble.Visibility == Visibility.Visible
               && new Rect(_bubbleMove.X - 4, 0, _bubble.Width + 8, 42).Contains(at);
    }

    private void OnClick(object sender, MouseButtonEventArgs e)
    {
        if (_isOpen || _c.Question is not null) return;
        if (_c.Hud.Current is { } hud && (hud.Click is not null || hud.Kind == HudKind.Alarm))
        {
            if (hud.Click is { } click) Safe.Run("Bilgiye tıklama", click);
            _c.DismissHud();
            return;
        }

        _suppressOpen = false;
        Open();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (_isOpen || !_c.Settings.ScrollVolume || !_c.Audio.HasOutput) return;
        _c.Audio.SetVolume(_c.Audio.Volume + Math.Sign(e.Delta) * 0.02);
        _c.ShowVolume();
    }

    private void OnDrag(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var accept = _c.Settings.ShelfEnabled && !_expandedView.DraggingOut && ShelfService.CanAccept(e.Data);
        e.Effects = accept ? DragDropEffects.Copy | (e.AllowedEffects & DragDropEffects.Link) : DragDropEffects.None;
        if (!accept) return;
        if (!_isOpen || _expandedView.Tab != IslandTab.Shelf) Open(IslandTab.Shelf);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!_c.Settings.ShelfEnabled || _expandedView.DraggingOut) return;
        // Kopyala: kaynak uygulama dosyayı taşındı sanıp silmesin.
        e.Effects = DragDropEffects.Copy;
        Safe.Run("Rafa bırakma", () => _c.Shelf.Accept(e.Data));
    }
}
