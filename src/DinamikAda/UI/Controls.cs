using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DinamikAda.Core;

namespace DinamikAda.UI;

/// <summary>Adanın gövdesi: gölge, dolgu ve ince kenarlık.</summary>
public sealed class IslandShape : FrameworkElement
{
    private static readonly Pen[] ShadowPens = MakeShadow();
    private Geometry _geometry = Geometry.Empty;

    public Brush Fill { get; set; } = Brushes.Black;
    public Pen? Outline { get; set; }

    /// <summary>0: gölge yok, 1: tam gölge.</summary>
    public double ShadowStrength { get; set; }

    public Geometry Geometry
    {
        get => _geometry;
        set
        {
            _geometry = value;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ShadowStrength > 0.02)
        {
            // Bulanıklık efekti her karede pahalıdır; iç içe saydam çizgiler aynı görüntüyü ucuza verir.
            dc.PushOpacity(ShadowStrength);
            dc.PushTransform(new TranslateTransform(0, 3));
            foreach (var pen in ShadowPens) dc.DrawGeometry(null, pen, _geometry);
            dc.Pop();
            dc.Pop();
        }

        dc.DrawGeometry(Fill, Outline, _geometry);
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
        _geometry.FillContains(p.HitPoint) ? new PointHitTestResult(this, p.HitPoint) : null;

    private static Pen[] MakeShadow()
    {
        var pens = new Pen[9];
        for (var i = 0; i < pens.Length; i++)
        {
            var brush = new SolidColorBrush(Color.FromArgb(9, 0, 0, 0));
            brush.Freeze();
            pens[i] = new Pen(brush, 4 + i * 4) { LineJoin = PenLineJoin.Round };
            pens[i].Freeze();
        }

        return pens;
    }
}

/// <summary>Ses, parlaklık ve şarkı konumu için sürüklenebilir çubuk.</summary>
public sealed class LevelBar : FrameworkElement
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush),
        typeof(LevelBar), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush),
        typeof(LevelBar), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double),
        typeof(LevelBar), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private bool _dragging;

    public LevelBar()
    {
        Height = 16;
        MouseEnter += (_, _) => InvalidateVisual();
        MouseLeave += (_, _) => InvalidateVisual();
        IsEnabledChanged += (_, _) => InvalidateVisual();
    }

    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Thickness { get; set; } = 5;
    public bool IsDragging => _dragging;

    /// <summary>Sürüklerken sürekli.</summary>
    public event Action<double>? Changing;

    /// <summary>Bırakınca bir kez.</summary>
    public event Action<double>? Committed;

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // Tıklama alanı
        var value = double.IsFinite(Value) ? Math.Clamp(Value, 0, 1) : 0;
        var h = Thickness + (IsEnabled && (IsMouseOver || _dragging) ? 3 : 0);
        var box = new Rect(0, (ActualHeight - h) / 2, ActualWidth, h);
        dc.PushClip(new RectangleGeometry(box, h / 2, h / 2));
        dc.DrawRectangle(Track, null, box);
        dc.DrawRectangle(Fill, null, new Rect(box.X, box.Y, box.Width * value, h));
        dc.Pop();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!CaptureMouse()) return;
        _dragging = true;
        Move(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging) Move(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        e.Handled = true;
        Move(e);
        _dragging = false;
        ReleaseMouseCapture();
        Committed?.Invoke(Value);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _dragging = false;
        InvalidateVisual();
    }

    private void Move(MouseEventArgs e)
    {
        if (ActualWidth <= 0) return;
        Value = Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1);
        Changing?.Invoke(Value);
    }
}

/// <summary>Müzik çalarken hareket eden çubuklar.</summary>
public sealed class VisualizerBars : FrameworkElement
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush),
        typeof(VisualizerBars), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    private double[] _levels = new double[6];

    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public void Set(double[] levels)
    {
        var moved = levels.Length != _levels.Length;
        for (var i = 0; !moved && i < levels.Length; i++) moved = Math.Abs(levels[i] - _levels[i]) > 0.02;
        if (!moved) return; // Sessizlikte boşuna çizme
        _levels = levels;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var n = _levels.Length;
        var slot = ActualWidth / n;
        var w = Math.Max(1.5, slot * 0.58);
        for (var i = 0; i < n; i++)
        {
            var h = Math.Max(w, _levels[i] * ActualHeight);
            dc.DrawRoundedRectangle(Fill, null, new Rect(i * slot + (slot - w) / 2, (ActualHeight - h) / 2, w, h), w / 2, w / 2);
        }
    }
}

/// <summary>Zamanlayıcı, pil ve sistem kullanımı için halka.</summary>
public sealed class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush),
        typeof(RingGauge), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush),
        typeof(RingGauge), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double),
        typeof(RingGauge), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Thickness { get; set; } = 3;

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        var r = (size - Thickness) / 2;
        if (r <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(Track, Thickness), c, r, r);
        var value = double.IsFinite(Value) ? Math.Clamp(Value, 0, 1) : 0;
        if (value <= 0.002) return;
        var pen = new Pen(Fill, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (value >= 0.998)
        {
            dc.DrawEllipse(null, pen, c, r, r);
            return;
        }

        var angle = value * 2 * Math.PI;
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(new Point(c.X, c.Y - r), false, false);
            g.ArcTo(new Point(c.X + r * Math.Sin(angle), c.Y - r * Math.Cos(angle)), new Size(r, r), 0, value > 0.5,
                SweepDirection.Clockwise, true, true);
        }

        arc.Freeze();
        dc.DrawGeometry(null, pen, arc);
    }
}

/// <summary>Ayarlar ekranındaki tasarım modu önizlemesi.</summary>
public sealed class ModePreview : FrameworkElement
{
    public IslandMode Mode { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize), 8, 8));
        var wall = new LinearGradientBrush(Color.FromRgb(0x5B, 0x7C, 0xFA), Color.FromRgb(0xC0, 0x6B, 0xD8), 35);
        dc.DrawRectangle(wall, null, new Rect(RenderSize));
        var state = Mode == IslandMode.Line ? IslandState.Idle : IslandState.Compact;
        var m = IslandGeometry.Metrics(Mode, state, 62, 20, 7, 1);
        dc.DrawGeometry(Brushes.Black, null, IslandGeometry.Build(ActualWidth / 2, m));
        dc.Pop();
    }
}
