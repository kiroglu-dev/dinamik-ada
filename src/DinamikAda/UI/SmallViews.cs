using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI;

/// <summary>Kodla kurulan küçük görünümler için kısa yardımcılar.</summary>
internal static class Make
{
    public static TextBlock Text(string style, string text = "", double? size = null)
    {
        var block = new TextBlock { Text = text };
        block.SetResourceReference(FrameworkElement.StyleProperty, style);
        if (size is { } s) block.FontSize = s;
        return block;
    }

    public static void Tint(this TextBlock block, Color? color, string fallback = "Fg")
    {
        if (color is { } c) block.Foreground = Theme.Brush(c);
        else block.SetResourceReference(TextBlock.ForegroundProperty, fallback);
    }

    /// <summary>Köşeleri yuvarlatılmış resim. Resim yoksa simge gösterir.</summary>
    public sealed class Art : Grid
    {
        private readonly Border _back = new();
        private readonly Border _image = new();
        private readonly TextBlock _glyph;
        private ImageSource? _current;

        public Art(double size, double radius)
        {
            Width = Height = size;
            _back.CornerRadius = _image.CornerRadius = new CornerRadius(radius);
            _back.SetResourceReference(Border.BackgroundProperty, "Surface");
            _glyph = Text("Icon", "\uE8D6", size * 0.45);
            Children.Add(_back);
            Children.Add(_glyph);
            Children.Add(_image);
        }

        public void Set(ImageSource? image, string glyph, Color? tint = null, Stretch stretch = Stretch.UniformToFill)
        {
            _glyph.Text = glyph;
            _glyph.Tint(tint);
            if (!ReferenceEquals(_current, image))
            {
                _current = image;
                _image.Background = image is null ? null : new ImageBrush(image) { Stretch = stretch };
                RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            }

            _glyph.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
            _back.Visibility = image is null || stretch != Stretch.UniformToFill ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}

/// <summary>Adanın küçük hali: boşta saat, müzikte kapak ve dalga, zamanlayıcıda kalan süre.</summary>
public sealed class CompactView : Grid, IDisposable
{
    private readonly IslandController _c;
    private readonly Make.Art _art = new(24, 6);
    private readonly TextBlock _icon = Make.Text("Icon");
    private readonly TextBlock _title = Make.Text("TxtBold", size: 12);
    private readonly TextBlock _trailing = Make.Text("TxtBold", size: 13);
    private readonly VisualizerBars _bars = new() { Width = 24, Height = 18, VerticalAlignment = VerticalAlignment.Center };
    private readonly System.Windows.Shapes.Ellipse _camera = Dot(IslandController.Green);
    private readonly System.Windows.Shapes.Ellipse _microphone = Dot(IslandController.Orange);
    private readonly StackPanel _right, _dots;

    public CompactView(IslandController controller)
    {
        _c = controller;
        Height = 34;
        Width = 124;
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _art.Margin = new Thickness(6, 0, 0, 0);
        _icon.Margin = new Thickness(12, 0, 0, 0);
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        _title.Margin = new Thickness(8, 0, 8, 0);
        _bars.SetResourceReference(VisualizerBars.FillProperty, "MediaTint");
        _right = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0), Children = { _trailing, _bars } };
        _dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Children = { _camera, _microphone } };
        SetColumn(_title, 1);
        SetColumn(_right, 2);
        SetColumn(_dots, 3);
        foreach (var child in new UIElement[] { _art, _icon, _title, _right, _dots }) Children.Add(child);

        _c.Second += UpdateText;
        _c.Ticked += UpdateText;
        _c.Wave += _bars.Set;
    }

    public bool IsIdle { get; private set; } = true;

    public void Dispose()
    {
        _c.Second -= UpdateText;
        _c.Ticked -= UpdateText;
        _c.Wave -= _bars.Set;
    }

    public void Update()
    {
        var kind = _c.Activity.Primary;
        var camera = _c.Settings.PrivacyDots && _c.Privacy.CameraApp is not null;
        var microphone = _c.Settings.PrivacyDots && _c.Privacy.MicrophoneApp is not null;
        IsIdle = kind == ActivityKind.None && !camera && !microphone;
        _camera.Visibility = Show(camera);
        _microphone.Visibility = Show(microphone);
        _right.Visibility = Show(kind != ActivityKind.None);
        _dots.Visibility = Show(camera || microphone);
        _art.Visibility = Show(kind == ActivityKind.Media);
        _bars.Visibility = Show(kind == ActivityKind.Media);
        _icon.Visibility = Show(kind is ActivityKind.Timer or ActivityKind.Agent);
        _trailing.Visibility = Show(kind is ActivityKind.Timer or ActivityKind.Agent);

        double width;
        switch (kind)
        {
            case ActivityKind.Media:
                _art.Set(_c.Media.State?.Cover, "\uE8D6");
                _bars.Opacity = _c.Media.State?.Playing == true ? 1 : 0.45;
                width = 250;
                break;
            case ActivityKind.Timer:
                _icon.Text = _c.Timer.Mode == TimerMode.Stopwatch ? "\uE916" : "\uE823";
                _icon.Tint(IslandController.Orange);
                _trailing.Tint(IslandController.Orange);
                width = 150;
                break;
            case ActivityKind.Agent:
                _icon.Text = "\uE99A";
                _icon.Tint(IslandController.Blue);
                _trailing.Tint(IslandController.Blue);
                width = 250;
                break;
            default:
                width = _c.Settings.Idle == IdleContent.ClockDate ? Math.Max(168, _c.Settings.IdleWidth) : _c.Settings.IdleWidth;
                break;
        }

        Height = _c.Settings.CompactHeight;
        Width = width + _c.Settings.SideExtra + (camera || microphone ? 16 : 0) + (camera && microphone ? 10 : 0);
        UpdateText();
    }

    private void UpdateText()
    {
        switch (_c.Activity.Primary)
        {
            case ActivityKind.Media:
                _title.Text = _c.Media.State?.Title ?? "";
                break;
            case ActivityKind.Timer:
                _title.Text = "";
                _trailing.Text = _c.Timer.Display;
                _trailing.Opacity = _c.Timer.IsRunning ? 1 : 0.55;
                break;
            case ActivityKind.Agent:
                _title.Text = _c.Task?.Title ?? "";
                _trailing.Text = _c.Task?.Progress is { } progress ? Loc.Percent(progress) : "…";
                _trailing.Opacity = 1;
                break;
            default:
                var now = DateTime.Now;
                _title.Text = _c.Settings.Idle switch
                {
                    IdleContent.Clock => now.ToString("HH:mm", Loc.Culture),
                    IdleContent.ClockDate => now.ToString("d MMM ddd  HH:mm", Loc.Culture),
                    IdleContent.Battery when _c.Power.HasBattery => Loc.Percent(_c.Power.Ratio),
                    _ => "",
                };
                break;
        }
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private static System.Windows.Shapes.Ellipse Dot(Color color) =>
        new() { Width = 7, Height = 7, Margin = new Thickness(1.5, 0, 1.5, 0), Fill = Theme.Brush(color) };
}

/// <summary>İki etkinlik aynı anda sürerken ikincisini gösteren yuvarlak baloncuk.</summary>
public sealed class BubbleView : Grid, IDisposable
{
    private readonly IslandController _c;
    private readonly System.Windows.Shapes.Ellipse _back = new();
    private readonly RingGauge _ring = new() { Width = 22, Height = 22, Thickness = 2.5 };
    private readonly Make.Art _art = new(24, 12);
    private ActivityKind _kind;

    public BubbleView(IslandController controller)
    {
        _c = controller;
        Width = Height = 34;
        Cursor = System.Windows.Input.Cursors.Hand;
        Children.Add(_back);
        Children.Add(_ring);
        Children.Add(_art);
        _c.Ticked += Tick;
    }

    public void Dispose() => _c.Ticked -= Tick;

    public void Fill(Brush fill, Pen? outline) => (_back.Fill, _back.Stroke) = (fill, outline?.Brush);

    public void Update(ActivityKind kind)
    {
        _kind = kind;
        var tint = kind == ActivityKind.Agent ? IslandController.Blue : IslandController.Orange;
        _ring.Fill = Theme.Brush(tint);
        _ring.Track = Theme.Brush(Color.FromArgb(0x50, tint.R, tint.G, tint.B));
        _ring.Visibility = kind is ActivityKind.Timer or ActivityKind.Agent ? Visibility.Visible : Visibility.Collapsed;
        _art.Visibility = kind == ActivityKind.Media ? Visibility.Visible : Visibility.Collapsed;
        if (kind == ActivityKind.Media) _art.Set(_c.Media.State?.Cover, "\uE8D6");
        Tick();
    }

    private void Tick()
    {
        if (_kind == ActivityKind.Timer) _ring.Value = _c.Timer.Fraction;
        // Yüzdesi bilinmeyen iş, sürdüğü belli olsun diye kısa bir yayla gösterilir.
        if (_kind == ActivityKind.Agent) _ring.Value = _c.Task?.Progress ?? 0.25;
    }
}

/// <summary>Ses, şarj, aygıt, bildirim ve alarm gibi kısa bilgiler.</summary>
public sealed class HudView : Grid
{
    private readonly IslandController _c;
    private readonly Make.Art _art = new(40, 10);
    private readonly TextBlock _icon = Make.Text("Icon", size: 16);
    private readonly TextBlock _title = Make.Text("TxtBold");
    private readonly TextBlock _subtitle = Make.Text("TxtDim");
    private readonly TextBlock _trailing = Make.Text("TxtDim");
    private readonly LevelBar _level = new() { IsHitTestVisible = false, Thickness = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly RingGauge _ring = new() { Width = 26, Height = 26, Thickness = 3, Margin = new Thickness(8, 0, 0, 0) };
    private readonly StackPanel _texts;

    public HudView(IslandController controller)
    {
        _c = controller;
        (Width, Height) = (280, 38);
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _level.SetResourceReference(LevelBar.FillProperty, "Fg");
        _level.SetResourceReference(LevelBar.TrackProperty, "SurfaceHover");
        _ring.SetResourceReference(RingGauge.TrackProperty, "SurfaceHover");
        _texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _subtitle } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { _trailing, _ring } };
        SetColumn(_texts, 1);
        SetColumn(_level, 1);
        SetColumn(right, 2);
        foreach (var child in new UIElement[] { _art, _icon, _texts, _level, right }) Children.Add(child);
    }

    public void Show(Hud hud)
    {
        var tall = hud.Kind is HudKind.Track or HudKind.Notification or HudKind.Device or HudKind.Alarm or HudKind.Clip;
        (Width, Height) = hud.Kind switch
        {
            HudKind.Level => (290, 38),
            HudKind.Power => (250, 38),
            HudKind.Notification => (400, 76),
            HudKind.Alarm => (330, 62),
            _ => (320, 58),
        };
        Width += _c.Settings.SideExtra;

        var level = hud.Kind == HudKind.Level;
        _art.Visibility = Visible(tall);
        _icon.Visibility = Visible(!tall);
        _texts.Visibility = Visible(!level);
        _level.Visibility = Visible(level);
        _ring.Visibility = Visible(hud.Kind == HudKind.Device && hud.Level is not null);

        _art.Margin = new Thickness(hud.Kind == HudKind.Notification ? 16 : 10, 0, 12, 0);
        _art.Set(hud.Image, hud.Glyph, hud.Tint, hud.Kind == HudKind.Notification ? Stretch.Uniform : Stretch.UniformToFill);
        _icon.Margin = new Thickness(14, 0, 10, 0);
        _icon.Text = hud.Glyph;
        _icon.Tint(hud.Tint);

        _title.Text = hud.Title;
        _subtitle.Text = (hud.Subtitle ?? "").ReplaceLineEndings(" ");
        _subtitle.Visibility = Visible(tall && !string.IsNullOrWhiteSpace(hud.Subtitle));
        var two = hud.Kind == HudKind.Notification;
        _subtitle.TextWrapping = two ? TextWrapping.Wrap : TextWrapping.NoWrap;
        _subtitle.MaxHeight = two ? 34 : 18;

        _trailing.Text = hud.Trailing ?? "";
        _trailing.Tint(tall ? null : hud.Tint, tall ? "FgDim" : "Fg");
        _trailing.Margin = new Thickness(10, 0, tall ? 18 : 16, 0);
        _trailing.MaxWidth = 110;
        // Yüzde değişirken çubuğun boyu oynamasın.
        _trailing.MinWidth = level ? 34 : 0;
        _trailing.TextAlignment = TextAlignment.Right;
        _trailing.VerticalAlignment = two ? VerticalAlignment.Top : VerticalAlignment.Center;
        if (hud.Level is { } value)
        {
            _level.Value = value;
            _ring.Value = value;
            _ring.Fill = Theme.Brush(value <= 0.2 ? IslandController.Red : IslandController.Green);
            if (!level) _trailing.Margin = new Thickness(10, 0, 0, 0);
        }

        _ring.Margin = new Thickness(8, 0, 16, 0);
    }

    private static Visibility Visible(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}
