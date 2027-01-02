using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DinamikAda.Core;
using DinamikAda.Services;
using IoPath = System.IO.Path;

namespace DinamikAda.UI.Mac;

/// <summary>Bir widget'ın içi. Zemini, köşeleri ve sürüklemeyi pencere verir.</summary>
internal abstract class WidgetView : Grid
{
    protected static readonly Color Red = Color.FromRgb(0xFF, 0x45, 0x3A), Orange = Color.FromRgb(0xFF, 0x9F, 0x0A), Green = Color.FromRgb(0x30, 0xD1, 0x58), Blue = Color.FromRgb(0x0A, 0x84, 0xFF);

    /// <summary>Buzlu cam yerine kendi zemini (hava durumu, fotoğraf).</summary>
    public virtual Brush? Fill => null;

    /// <summary>Saniyede bir çağrılır, yalnızca değişen çizilir.</summary>
    public abstract void Tick();

    public virtual void Click() { }

    public static string TitleOf(WidgetKind kind) => kind switch
    {
        WidgetKind.Clock => Loc.T("Saat", "Clock"),
        WidgetKind.Month => Loc.T("Takvim", "Calendar"),
        WidgetKind.Agenda => Loc.T("Yaklaşanlar", "Up Next"),
        WidgetKind.Weather => Loc.T("Hava Durumu", "Weather"),
        WidgetKind.Battery => Loc.T("Pil", "Battery"),
        WidgetKind.Media => Loc.T("Müzik", "Music"),
        WidgetKind.System => Loc.T("Sistem", "System"),
        _ => Loc.T("Fotoğraf", "Photo"),
    };

    public static WidgetView Create(MacShell shell, DesktopWidget widget)
    {
        WidgetView view = widget.Kind switch
        {
            WidgetKind.Clock => new ClockWidget(),
            WidgetKind.Month => new MonthWidget(shell, widget.Size),
            WidgetKind.Agenda => new AgendaWidget(shell, widget.Size),
            WidgetKind.Weather => new WeatherWidget(shell, widget.Size),
            WidgetKind.Battery => new BatteryWidget(shell),
            WidgetKind.Media => new MediaWidget(shell),
            WidgetKind.System => new SystemWidget(),
            _ => new PhotoWidget(shell, widget),
        };
        AutomationProperties.SetName(view, TitleOf(widget.Kind));
        view.Tick();
        return view;
    }

    protected static TextBlock Text(string text, double size, FontWeight? weight = null, string brush = "Fg") => MacStyle.Text(text, size, weight, brush);

    protected static T Place<T>(T item, double left = 0, double top = 0, double right = 0, double bottom = 0, HorizontalAlignment x = HorizontalAlignment.Left, VerticalAlignment y = VerticalAlignment.Top) where T : FrameworkElement
    {
        (item.Margin, item.HorizontalAlignment, item.VerticalAlignment) = (new Thickness(left, top, right, bottom), x, y);
        return item;
    }
}

internal sealed class ClockWidget : WidgetView
{
    private sealed class Face : FrameworkElement
    {
        public DateTime Time { get; set; }

        protected override void OnRender(DrawingContext dc)
        {
            var radius = Math.Min(ActualWidth, ActualHeight) / 2 - 9;
            var center = new Point(ActualWidth / 2, ActualHeight / 2);
            var ink = Theme.Brush(Color.FromRgb(0x1C, 0x1C, 0x1E));
            dc.DrawEllipse(Brushes.White, null, center, radius, radius);
            Point At(double angle, double distance) => new(center.X + Math.Sin(angle) * distance, center.Y - Math.Cos(angle) * distance);
            for (var i = 0; i < 60; i++)
            {
                var hour = i % 5 == 0;
                dc.DrawLine(new Pen(hour ? ink : Theme.Brush(Color.FromArgb(0x50, 0, 0, 0)), hour ? 1.6 : 0.9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                    At(i * Math.PI / 30, radius - 4), At(i * Math.PI / 30, radius - (hour ? 8 : 6.5)));
            }

            var face = new Typeface(MacStyle.Font, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
            for (var i = 1; i <= 12; i++)
            {
                var text = new FormattedText(i.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 12.5, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                var at = At(i * Math.PI / 6, radius - 17);
                dc.DrawText(text, new Point(at.X - text.Width / 2, at.Y - text.Height / 2));
            }

            var (hours, minutes, seconds) = (Time.Hour % 12 + Time.Minute / 60.0, Time.Minute + Time.Second / 60.0, Time.Second);
            Hand(hours * Math.PI / 6, radius * 0.5, 4.2, ink);
            Hand(minutes * Math.PI / 30, radius * 0.78, 3.4, ink);
            dc.DrawEllipse(ink, null, center, 3.4, 3.4);
            var orange = Theme.Brush(Orange);
            dc.DrawLine(new Pen(orange, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, At(seconds * Math.PI / 30 + Math.PI, 11), At(seconds * Math.PI / 30, radius * 0.86));
            dc.DrawEllipse(Brushes.White, new Pen(orange, 1.4), center, 1.9, 1.9);

            void Hand(double angle, double length, double width, Brush brush)
            {
                // macOS saatindeki gibi: ortada ince sap, üstünde kalın gövde.
                dc.DrawLine(new Pen(brush, 1.5), center, At(angle, 12));
                dc.DrawLine(new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, At(angle, 11), At(angle, length));
            }
        }
    }

    private readonly Face _face = new();

    public ClockWidget() => Children.Add(_face);

    public override void Tick()
    {
        _face.Time = DateTime.Now;
        _face.InvalidateVisual();
    }

    public override void Click() => Shell.Open("ms-clock:");
}

internal sealed class MonthWidget : WidgetView
{
    private readonly MacShell _shell;
    private readonly Grid _content = new() { Width = 134, Height = 134 };
    private DateTime _day;
    private CultureInfo? _culture;

    public MonthWidget(MacShell shell, WidgetSize size)
    {
        _shell = shell;
        Children.Add(new Viewbox { Child = _content, Margin = new Thickness(size == WidgetSize.Small ? 12 : 22) });
    }

    public override void Tick()
    {
        var today = DateTime.Today;
        if (_day == today && _culture == Loc.Culture) return;
        (_day, _culture) = (today, Loc.Culture);
        _content.Children.Clear();
        _content.Children.Add(Place(Text(today.ToString("MMMM", Loc.Culture).ToUpper(Loc.Culture), 10.5, FontWeights.Bold), 5, 0));
        ((TextBlock)_content.Children[0]).Foreground = Theme.Brush(Red);

        var first = new DateTime(today.Year, today.Month, 1);
        var start = (int)Loc.Culture.DateTimeFormat.FirstDayOfWeek;
        var offset = ((int)first.DayOfWeek - start + 7) % 7;
        var days = DateTime.DaysInMonth(today.Year, today.Month);
        var weeks = (offset + days + 6) / 7;
        var (w, h) = (134 / 7.0, (134 - 18.0) / (weeks + 1));
        for (var i = 0; i < 7; i++)
        {
            var day = (DayOfWeek)((start + i) % 7);
            Cell(i, 0, Loc.Culture.DateTimeFormat.GetShortestDayName(day)[..1].ToUpper(Loc.Culture), day is DayOfWeek.Saturday or DayOfWeek.Sunday, false);
        }

        for (var d = 1; d <= days; d++)
        {
            var date = first.AddDays(d - 1);
            var at = offset + d - 1;
            Cell(at % 7, at / 7 + 1, d.ToString(CultureInfo.InvariantCulture), date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday, date == today);
        }

        void Cell(int column, int row, string text, bool dim, bool on)
        {
            var label = Text(text, 9.5, FontWeights.SemiBold, dim ? "FgDim" : "Fg");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            if (on) label.Foreground = Brushes.White;
            var size = Math.Min(w, h);
            var cell = new Grid { Width = w, Height = h, Children = { new Ellipse { Width = size, Height = size, Fill = on ? Theme.Brush(Red) : null }, label } };
            _content.Children.Add(Place(cell, column * w, 18 + row * h));
        }
    }

    public override void Click() => _shell.Island.OpenTab(IslandTab.Calendar);
}

internal sealed class AgendaWidget : WidgetView
{
    private readonly MacShell _shell;
    private readonly WidgetSize _size;
    private string _key = "";

    public AgendaWidget(MacShell shell, WidgetSize size) => (_shell, _size) = (shell, size);

    public override void Tick()
    {
        var now = DateTime.Now;
        var calendar = _shell.Island.Calendar;
        var count = _size == WidgetSize.Large ? 7 : 3;
        var events = calendar.Events.Where(e => (e.AllDay ? e.Start.Date >= now.Date : e.End > now) && e.Start < now.Date.AddDays(14)).Take(count).ToList();
        var key = now.Date + Loc.Culture.Name + calendar.HasSource + string.Join("|", events.Select(e => e.Title + e.Start));
        if (key == _key) return;
        _key = key;
        Children.Clear();
        var weekday = Text(now.ToString("dddd", Loc.Culture).ToUpper(Loc.Culture), 10.5, FontWeights.Bold);
        weekday.Foreground = Theme.Brush(Red);
        Children.Add(Place(weekday, 17, 16));
        Children.Add(Place(Text(now.Day.ToString(CultureInfo.InvariantCulture), 36), 16, 26));
        var large = _size == WidgetSize.Large;
        var list = new StackPanel { Width = large ? 296 : 190 };
        Children.Add(large ? Place(list, 17, 88) : Place(list, 0, 16, 14, 0, HorizontalAlignment.Right));
        if (events.Count == 0)
        {
            var empty = Text(calendar.HasSource ? Loc.T("Yaklaşan etkinlik yok", "No upcoming events") : Loc.T("Takvimini ayarlardan bağla", "Connect your calendar in Settings"), 12.5, brush: "FgDim");
            empty.TextWrapping = TextWrapping.Wrap;
            list.Children.Add(empty);
            return;
        }

        foreach (var e in events)
        {
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Background = Theme.Brush(Blue), Margin = new Thickness(0, 1, 8, 1) };
            DockPanel.SetDock(bar, Dock.Left);
            var day = e.Start.Date == now.Date || e.Start < now ? "" : e.Start.Date == now.Date.AddDays(1) ? Loc.T("Yarın ", "Tomorrow ") : e.Start.ToString("d MMM ", Loc.Culture);
            var time = e.AllDay ? Loc.T("Tüm gün", "All day") : e.Start.ToString("t", Loc.Culture) + " – " + e.End.ToString("t", Loc.Culture);
            list.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { bar, new StackPanel { Children = { Text(e.Title, 12.5, FontWeights.SemiBold), Text(day + time, 11, brush: "FgDim") } } } });
        }
    }

    public override void Click() => _shell.Island.OpenTab(IslandTab.Calendar);
}

/// <summary>Hava simgesi: güneş, ay, bulut, yağmur, kar, şimşek.</summary>
internal sealed class SkyIcon(Sky sky, bool day) : FrameworkElement
{
    private static readonly Geometry Cloud = Freeze(Geometry.Parse("M7.2,19 A4.7,4.7 0 0 1 6.9,9.7 A6.3,6.3 0 0 1 18.9,8.2 A5.5,5.5 0 0 1 18.6,19 Z"));
    private static readonly Geometry Moon = Freeze(Geometry.Parse("M15.5,3.2 A9,9 0 1 0 21,15.6 A7.6,7.6 0 0 1 15.5,3.2 Z"));

    protected override void OnRender(DrawingContext dc)
    {
        var scale = Math.Min(ActualWidth, ActualHeight) / 24;
        dc.PushTransform(new ScaleTransform(scale, scale));
        var sun = Theme.Brush(Color.FromRgb(0xFF, 0xD6, 0x0A));
        switch (sky)
        {
            case Sky.Clear when day: Sun(12, 12, 5.2); break;
            case Sky.Clear: dc.DrawGeometry(sun, null, Moon); break;
            case Sky.Partly:
                if (day) Sun(8.2, 8, 3.8);
                else Move(new TranslateTransform(-1, -1), () => dc.DrawGeometry(sun, null, Moon), 0.62);
                Move(new TranslateTransform(4.4, 5.2), () => dc.DrawGeometry(Brushes.White, null, Cloud), 0.8);
                break;
            case Sky.Cloudy: dc.DrawGeometry(Brushes.White, null, Cloud); break;
            default:
                Move(new TranslateTransform(0, -3.4), () => dc.DrawGeometry(Brushes.White, null, Cloud), 1);
                Below();
                break;
        }

        dc.Pop();

        void Sun(double x, double y, double r)
        {
            dc.DrawEllipse(sun, null, new Point(x, y), r, r);
            var pen = new Pen(sun, r * 0.34) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            for (var i = 0; i < 8; i++)
            {
                var (sin, cos) = Math.SinCos(i * Math.PI / 4);
                dc.DrawLine(pen, new Point(x + sin * r * 1.5, y + cos * r * 1.5), new Point(x + sin * r * 1.95, y + cos * r * 1.95));
            }
        }

        void Move(Transform to, Action draw, double size)
        {
            dc.PushTransform(to);
            dc.PushTransform(new ScaleTransform(size, size));
            draw();
            dc.Pop();
            dc.Pop();
        }

        void Below()
        {
            var drop = new Pen(Theme.Brush(Color.FromRgb(0x7F, 0xD4, 0xFF)), 1.7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            for (var i = 0; i < 3; i++)
            {
                var x = 7.5 + i * 4.6;
                if (sky == Sky.Rain) dc.DrawLine(drop, new Point(x + 0.8, 18.4), new Point(x - 0.8, 22));
                else if (sky == Sky.Snow) dc.DrawEllipse(Brushes.White, null, new Point(x, 19 + i % 2 * 2.4), 1.15, 1.15);
                else if (sky == Sky.Fog) dc.DrawLine(new Pen(Theme.Brush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(5 + i, 18 + i * 2.2), new Point(19 + i % 2, 18 + i * 2.2));
            }

            if (sky == Sky.Storm) dc.DrawGeometry(sun, null, Geometry.Parse("M13.4,14.2 L9,19.4 L11.8,19.4 L10.6,23.4 L15.4,17.8 L12.4,17.8 Z"));
        }
    }

    private static Geometry Freeze(Geometry geometry)
    {
        geometry.Freeze();
        return geometry;
    }
}

internal sealed class WeatherWidget : WidgetView
{
    private readonly MacShell _shell;
    private readonly WidgetSize _size;
    private object? _shown;

    public WeatherWidget(MacShell shell, WidgetSize size)
    {
        (_shell, _size) = (shell, size);
        Resources = MacStyle.Resources(true); // Mavi zeminde yazı hep beyazdır.
    }

    public override Brush Fill
    {
        get
        {
            var report = _shell.Weather.Report;
            var (top, bottom) = report is { Day: false } ? (Color.FromRgb(0x0E, 0x17, 0x3A), Color.FromRgb(0x35, 0x44, 0x78))
                : report?.Sky is Sky.Cloudy or Sky.Rain or Sky.Storm or Sky.Fog or Sky.Snow ? (Color.FromRgb(0x52, 0x66, 0x7F), Color.FromRgb(0x86, 0x9A, 0xB0))
                : (Color.FromRgb(0x2A, 0x78, 0xC8), Color.FromRgb(0x62, 0xAE, 0xE8));
            return new LinearGradientBrush(top, bottom, 90);
        }
    }

    public override void Tick()
    {
        var weather = _shell.Weather;
        var shown = (weather.Report, weather.City, weather.Error, Loc.IsTurkish);
        if (shown.Equals(_shown)) return;
        _shown = shown;
        Children.Clear();
        if (weather.Report is not { } report)
        {
            var message = Text(!weather.HasCity ? Loc.T("Şehrini seçmek için tıkla", "Click to choose your city") : weather.Error ?? Loc.T("Okunuyor…", "Loading…"), 13, FontWeights.Medium);
            (message.TextWrapping, message.TextAlignment) = (TextWrapping.Wrap, TextAlignment.Center);
            Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14), Children = { new SkyIcon(Sky.Partly, true) { Width = 40, Height = 40, Margin = new Thickness(0, 0, 0, 8) }, message } });
            return;
        }

        var metric = RegionInfo.CurrentRegion.IsMetric;
        string Degrees(double value) => WeatherReport.Degrees(value, metric);
        var city = Text(weather.City, 14, FontWeights.SemiBold);
        city.MaxWidth = _size == WidgetSize.Small ? 126 : 190;
        Children.Add(Place(city, 16, 13));
        Children.Add(Place(Text(Degrees(report.Temperature), 38, FontWeights.Light), 15, 28));
        var range = Loc.T($"Y:{Degrees(report.High)} D:{Degrees(report.Low)}", $"H:{Degrees(report.High)} L:{Degrees(report.Low)}");
        var icon = new SkyIcon(report.Sky, report.Day) { Width = 24, Height = 24 };
        if (_size == WidgetSize.Small)
        {
            Children.Add(Place(icon, 15, 0, 0, 51, y: VerticalAlignment.Bottom));
            Children.Add(Place(Text(WeatherReport.Name(report.Sky, report.Day), 12.5, FontWeights.SemiBold), 16, 0, 8, 31, y: VerticalAlignment.Bottom));
            Children.Add(Place(Text(range, 12, FontWeights.Medium), 16, 0, 0, 14, y: VerticalAlignment.Bottom));
            return;
        }

        Children.Add(Place(icon, 0, 13, 16, 0, HorizontalAlignment.Right));
        Children.Add(Place(Text(WeatherReport.Name(report.Sky, report.Day), 12.5, FontWeights.SemiBold), 0, 39, 16, 0, HorizontalAlignment.Right));
        Children.Add(Place(Text(range, 12, FontWeights.Medium), 0, 56, 16, 0, HorizontalAlignment.Right));
        var hours = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Height = 62 };
        foreach (var hour in report.Hours)
        {
            var (time, degrees) = (Text(hour.Time.ToString(Loc.IsTurkish ? "HH" : "h tt", Loc.Culture), 11, FontWeights.Medium, "FgDim"), Text(Degrees(hour.Temperature), 12.5, FontWeights.SemiBold));
            (time.HorizontalAlignment, degrees.HorizontalAlignment) = (HorizontalAlignment.Center, HorizontalAlignment.Center);
            hours.Children.Add(new StackPanel { Children = { time, new SkyIcon(hour.Sky, hour.Day) { Width = 20, Height = 20, Margin = new Thickness(0, 4, 0, 3) }, degrees } });
        }

        Children.Add(Place(hours, 8, 0, 8, 10, HorizontalAlignment.Stretch, VerticalAlignment.Bottom));
    }

    public override void Click()
    {
        if (!_shell.Weather.HasCity || _shell.Weather.Error is not null) _shell.Island.OpenSettings(SettingsWindow.MacSection);
    }
}

/// <summary>macOS pil widget'ındaki gibi yuvarlak gösterge.</summary>
internal sealed class WidgetRing : FrameworkElement
{
    private double _value = -1;
    private Color _color;

    public double Thickness { get; init; } = 6;

    public void Set(double value, Color color)
    {
        value = Math.Clamp(value, 0, 1);
        if (Math.Abs(_value - value) < 0.004 && _color == color) return;
        (_value, _color) = (value, color);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var (center, r) = (new Point(ActualWidth / 2, ActualHeight / 2), Math.Min(ActualWidth, ActualHeight) / 2 - Thickness / 2);
        dc.DrawEllipse(null, new Pen(TryFindResource("Surface") as Brush, Thickness), center, r, r);
        if (_value <= 0.005) return;
        var pen = new Pen(Theme.Brush(_color), Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (_value >= 0.995)
        {
            dc.DrawEllipse(null, pen, center, r, r);
            return;
        }

        var (sin, cos) = Math.SinCos(_value * Math.PI * 2);
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(new Point(center.X, center.Y - r), false, false);
            g.ArcTo(new Point(center.X + sin * r, center.Y - cos * r), new Size(r, r), 0, _value > 0.5, SweepDirection.Clockwise, true, false);
        }

        dc.DrawGeometry(null, pen, arc);
    }
}

internal sealed class BatteryWidget : WidgetView
{
    private readonly MacShell _shell;
    private readonly WidgetRing _ring = new() { Width = 72, Height = 72, Thickness = 7 };
    private readonly TextBlock _glyph, _text;

    public BatteryWidget(MacShell shell)
    {
        _shell = shell;
        _glyph = Make.Text("Icon", "\uE7F8", 24);
        _glyph.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        (_glyph.HorizontalAlignment, _glyph.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        _text = Text("", 24, FontWeights.Medium);
        Children.Add(Place(new Grid { Width = 72, Height = 72, Children = { _ring, _glyph } }, 15, 15));
        Children.Add(Place(_text, 16, 0, 8, 12, y: VerticalAlignment.Bottom));
    }

    public override void Tick()
    {
        var power = _shell.Island.Power;
        _ring.Set(power.HasBattery ? power.Ratio : 1, power.HasBattery && !power.PluggedIn && power.Ratio <= 0.2 ? Red : Green);
        _glyph.Text = power.PluggedIn ? "\uE945" : "\uE7F8";
        _text.Text = power.HasBattery ? Loc.Percent(power.Ratio) : Loc.T("Prizde", "Plugged in");
        _text.FontSize = power.HasBattery ? 24 : 17;
    }

    public override void Click() => Shell.Open("ms-settings:powersleep");
}

internal sealed class MediaWidget : WidgetView
{
    private readonly MediaService _media;
    private readonly Border _cover = new() { Width = 126, Height = 126, CornerRadius = new CornerRadius(12) };
    private readonly TextBlock _note, _title, _artist, _play;
    private readonly StackPanel _buttons;
    private ImageSource? _image;

    public MediaWidget(MacShell shell)
    {
        _media = shell.Island.Media;
        _note = Make.Text("Icon", "\uE8D6", 40);
        _note.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        (_note.HorizontalAlignment, _note.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        _cover.SetResourceReference(Border.BackgroundProperty, "Surface");
        _cover.Child = _note;
        Children.Add(Place(_cover, 16, y: VerticalAlignment.Center));
        (_title, _artist) = (Text("", 14.5, FontWeights.SemiBold), Text("", 12.5, brush: "FgDim"));
        (_title.TextWrapping, _title.MaxHeight) = (TextWrapping.Wrap, 40);
        _artist.Margin = new Thickness(0, 2, 0, 0);
        var previous = Button("\uE892", Loc.T("Önceki", "Previous"), _media.Previous, out _);
        var play = Button("\uE768", Loc.T("Oynat veya duraklat", "Play or pause"), _media.PlayPause, out _play);
        var next = Button("\uE893", Loc.T("Sonraki", "Next"), _media.Next, out _);
        _buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-9, 12, 0, 0), Children = { previous, play, next } };
        Children.Add(Place(new StackPanel { Children = { _title, _artist, _buttons } }, 156, 0, 14, 0, HorizontalAlignment.Stretch, VerticalAlignment.Center));
    }

    public override void Tick()
    {
        var state = _media.State;
        _title.Text = state?.Title ?? Loc.T("Çalan bir şey yok", "Not Playing");
        _artist.Text = state?.Artist ?? "";
        _play.Text = state?.Playing == true ? "\uE769" : "\uE768";
        _buttons.Visibility = state is null ? Visibility.Collapsed : Visibility.Visible;
        if (_image == state?.Cover) return;
        _image = state?.Cover;
        if (_image is null) _cover.SetResourceReference(Border.BackgroundProperty, "Surface");
        else _cover.Background = new ImageBrush(_image) { Stretch = Stretch.UniformToFill };
        _note.Visibility = _image is null ? Visibility.Visible : Visibility.Collapsed;
    }

    public override void Click() => _media.OpenSource();

    private static Border Button(string glyph, string name, Action click, out TextBlock icon)
    {
        icon = Make.Text("Icon", glyph, 18);
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        (icon.HorizontalAlignment, icon.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        var button = new Border { Width = 42, Height = 34, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Child = icon };
        AutomationProperties.SetName(button, name);
        button.MouseEnter += (_, _) => button.SetResourceReference(Border.BackgroundProperty, "Surface");
        button.MouseLeave += (_, _) => button.Background = Brushes.Transparent;
        // Düğmeye basmak widget'ı sürüklemeye başlatmasın.
        button.MouseLeftButtonDown += (_, e) => e.Handled = true;
        button.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Safe.Run("Müzik düğmesi", click);
        };
        return button;
    }
}

internal sealed class SystemWidget : WidgetView
{
    private readonly SystemStats _stats = new();
    private readonly WidgetRing[] _rings = new WidgetRing[3];
    private readonly TextBlock[] _values = new TextBlock[3];
    private readonly TextBlock _network;
    private DateTime _at;

    public SystemWidget()
    {
        var names = new[] { Loc.T("İşlemci", "CPU"), Loc.T("Bellek", "Memory"), "Disk" };
        var row = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Height = 100 };
        for (var i = 0; i < 3; i++)
        {
            _rings[i] = new WidgetRing { Width = 66, Height = 66, Thickness = 6 };
            _values[i] = Text("", 15, FontWeights.SemiBold);
            _values[i].HorizontalAlignment = HorizontalAlignment.Center;
            var name = Text(names[i], 12, FontWeights.Medium, "FgDim");
            (name.HorizontalAlignment, name.Margin) = (HorizontalAlignment.Center, new Thickness(0, 6, 0, 0));
            row.Children.Add(new StackPanel { Children = { new Grid { Width = 66, Height = 66, Children = { _rings[i], _values[i] } }, name } });
        }

        Children.Add(Place(row, 10, 16, 10, 0, HorizontalAlignment.Stretch));
        _network = Text("", 11.5, brush: "FgDim");
        Children.Add(Place(_network, 0, 0, 0, 12, HorizontalAlignment.Center, VerticalAlignment.Bottom));
        _stats.Sample(); // İlk örnek yalnızca başlangıç noktasıdır.
    }

    public override void Tick()
    {
        // İki saniyede bir yeter; ilk çizimde rakamlar boş kalmasın.
        if (DateTime.UtcNow - _at < TimeSpan.FromSeconds(1.8)) return;
        _at = DateTime.UtcNow;
        var s = _stats.Sample();
        Set(0, s.Cpu);
        Set(1, s.Memory);
        Set(2, Disk());
        _network.Text = $"↓ {Speed(s.DownBytes)}    ↑ {Speed(s.UpBytes)}";
    }

    internal void Inject(double cpu, double memory, double disk)
    {
        _at = DateTime.MaxValue.AddDays(-1);
        Set(0, cpu);
        Set(1, memory);
        Set(2, disk);
        _network.Text = $"↓ {Speed(2.4e6)}    ↑ {Speed(310e3)}";
    }

    public override void Click() => Shell.Open("taskmgr.exe");

    private void Set(int i, double value)
    {
        _rings[i].Set(value, value >= 0.9 ? Red : value >= 0.7 ? Orange : Green);
        _values[i].Text = Loc.Percent(value);
    }

    private static double Disk()
    {
        try
        {
            var drive = new DriveInfo(IoPath.GetPathRoot(Environment.SystemDirectory)!);
            return 1 - (double)drive.TotalFreeSpace / drive.TotalSize;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static string Speed(double bytes) => bytes >= 1e6 ? (bytes / 1e6).ToString("0.0", Loc.Culture) + " MB/" + Loc.T("sn", "s") : (bytes / 1e3).ToString("0", Loc.Culture) + " KB/" + Loc.T("sn", "s");
}

internal sealed class PhotoWidget : WidgetView
{
    private readonly MacShell _shell;
    private readonly DesktopWidget _widget;
    private string? _shown;
    private BitmapSource? _image;

    public PhotoWidget(MacShell shell, DesktopWidget widget) => (_shell, _widget) = (shell, widget);

    public override Brush? Fill => _image is null ? null : new ImageBrush(_image) { Stretch = Stretch.UniformToFill };

    public override void Tick()
    {
        if (_shown == _widget.Photo) return;
        _shown = _widget.Photo;
        _image = null;
        try
        {
            if (_shown.Length > 0 && File.Exists(_shown))
            {
                using var file = File.OpenRead(_shown);
                _image = Images.Decode(file, 1000);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
        {
            Log.Info("Fotoğraf okunamadı: " + e.GetType().Name);
        }

        Children.Clear();
        if (_image is not null) return;
        var glyph = Make.Text("Icon", "\uE91B", 32);
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var text = Text(Loc.T("Fotoğraf seçmek için tıkla", "Click to choose a photo"), 12.5, brush: "FgDim");
        (text.TextWrapping, text.TextAlignment, text.Margin) = (TextWrapping.Wrap, TextAlignment.Center, new Thickness(0, 8, 0, 0));
        Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14), Children = { glyph, text } });
    }

    public override void Click()
    {
        if (_image is null) Choose();
    }

    public void Choose()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Loc.T("Fotoğraf seç", "Choose a photo"), Filter = Loc.T("Resimler", "Images") + "|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.heic;*.tif;*.tiff" };
        if (dialog.ShowDialog() != true) return;
        _shell.Island.Store.Update(_ => _widget.Photo = dialog.FileName);
    }
}
