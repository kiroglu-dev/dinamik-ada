using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DinamikAda.Core;

namespace DinamikAda.UI.Pages;

public partial class CalendarPage : UserControl, IIslandPage
{
    private readonly IslandController _c;
    private DateTime _month, _selected;

    public CalendarPage(IslandController controller)
    {
        _c = controller;
        InitializeComponent();
        Previous.Click += (_, _) => Go(-1);
        Next.Click += (_, _) => Go(1);
        Month.MouseLeftButtonUp += (_, _) => Today();
        Days.Background = Brushes.Transparent;
        Days.MouseWheel += (_, e) => Go(-Math.Sign(e.Delta));
        Connect.Click += (_, _) => _c.OpenSettings();

        var monday = new DateTime(2024, 1, 1);
        for (var i = 0; i < 7; i++)
        {
            var name = Make.Text("TxtDim", monday.AddDays(i).ToString("ddd", Loc.Culture), 10.5);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            WeekDays.Children.Add(name);
        }
    }

    public Size IslandSize => new(520, 286);

    public void Enter()
    {
        _c.Calendar.Changed += Build;
        _c.Connections.RefreshCalendars();
        Today();
    }

    public void Leave() => _c.Calendar.Changed -= Build;

    private void Today()
    {
        _selected = DateTime.Today;
        _month = new DateTime(_selected.Year, _selected.Month, 1);
        Build();
    }

    private void Go(int months)
    {
        _month = _month.AddMonths(months);
        Build();
    }

    private void Build()
    {
        Month.Text = _month.ToString("MMMM yyyy", Loc.Culture);
        Days.Children.Clear();
        var first = _month.AddDays(-(((int)_month.DayOfWeek + 6) % 7));
        for (var i = 0; i < 42; i++) Days.Children.Add(Day(first.AddDays(i)));
        BuildEvents();
    }

    private Grid Day(DateTime day)
    {
        var today = day == DateTime.Today;
        var back = new System.Windows.Shapes.Ellipse { Width = 25, Height = 25 };
        if (today) back.Fill = Theme.Brush(IslandController.Red);
        else if (day == _selected) back.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "SurfaceHover");

        var text = Make.Text(today ? "TxtBold" : "Txt", day.Day.ToString(), 12);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        if (today) text.Foreground = Brushes.White;
        if (day.Month != _month.Month) text.Opacity = 0.3;

        var cell = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand, Children = { back, text } };
        if (!today && _c.Calendar.On(day).Any())
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 3.5, Height = 3.5, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Accent");
            cell.Children.Add(dot);
        }

        cell.MouseLeftButtonUp += (_, _) =>
        {
            _selected = day;
            Build();
        };
        return cell;
    }

    private void BuildEvents()
    {
        DayTitle.Text = _selected.ToString(Loc.IsTurkish ? "d MMMM dddd" : "dddd, MMMM d", Loc.Culture);
        Connect.Visibility = _c.Calendar.HasSource ? Visibility.Collapsed : Visibility.Visible;
        Events.Children.Clear();
        if (_c.Calendar.Error is { } error) Events.Children.Add(Note(error));
        var any = false;
        foreach (var e in _c.Calendar.On(_selected))
        {
            any = true;
            Events.Children.Add(Row(e));
        }

        if (any || _c.Calendar.Error is not null) return;
        Events.Children.Add(Note(_c.Calendar.HasSource
            ? Loc.T("Bu gün boş.", "Nothing on this day.")
            : Loc.T("Etkinliklerini görmek için takvim bağlantını ekle.", "Add your calendar link to see events.")));
    }

    private static TextBlock Note(string text)
    {
        var note = Make.Text("TxtDim", text);
        note.TextWrapping = TextWrapping.Wrap;
        return note;
    }

    private static Grid Row(CalendarEvent e)
    {
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left };
        bar.SetResourceReference(Border.BackgroundProperty, "Accent");
        var time = e.AllDay ? Loc.T("Tüm gün", "All day") : e.End > e.Start ? $"{e.Start:HH:mm} - {e.End:HH:mm}" : $"{e.Start:HH:mm}";
        if (e.Location.Length > 0) time += "  " + e.Location;
        var texts = new StackPanel
        {
            Margin = new Thickness(11, 0, 0, 0),
            Children =
            {
                Make.Text("TxtBold", e.Title.Length > 0 ? e.Title : Loc.T("(Başlıksız)", "(No title)"), 12.5),
                Make.Text("TxtDim", time, 11),
            },
        };
        return new Grid { Margin = new Thickness(0, 0, 6, 9), Children = { bar, texts } };
    }
}
