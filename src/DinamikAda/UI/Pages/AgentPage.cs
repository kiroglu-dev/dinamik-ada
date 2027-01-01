using System.Windows;
using System.Windows.Controls;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Pages;

/// <summary>Yapay zekânın süren işi ve kullanıcının bağladığı MCP sunucularının bilgileri.</summary>
public sealed class AgentPage : Grid, IIslandPage
{
    private readonly IslandController _c;
    private readonly ExpandedView _owner;
    private readonly Border _task;
    private readonly TextBlock _taskTitle = Make.Text("TxtBold");
    private readonly TextBlock _taskDetail = Make.Text("TxtDim");
    private readonly TextBlock _taskPercent = Make.Text("TxtBold");
    private readonly LevelBar _taskBar = new() { IsHitTestVisible = false, Height = 10, Thickness = 5, Margin = new Thickness(0, 6, 0, 0) };
    private readonly WrapPanel _names = new() { Margin = new Thickness(0, 0, 0, 2) };
    private readonly WrapPanel _tools = new();
    private readonly StackPanel _lines = new();
    private readonly StackPanel _hint;
    private readonly ScrollViewer _scroll;
    private readonly DockPanel _footer = new() { LastChildFill = false, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _status = Make.Text("TxtDim");
    private readonly Button _watch = new();
    private readonly Button _refresh = new() { Content = Loc.T("Yenile", "Refresh"), Margin = new Thickness(6, 0, 0, 0) };
    private string _selected = "";

    public AgentPage(IslandController controller, ExpandedView owner, IslandWindow window)
    {
        _c = controller;
        _owner = owner;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/DinamikAda;component/UI/PageStyles.xaml", UriKind.Relative) });
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            RowDefinitions.Add(new RowDefinition { Height = height });

        _taskBar.SetResourceReference(LevelBar.TrackProperty, "SurfaceHover");
        _taskBar.Fill = Theme.Brush(IslandController.Blue);
        DockPanel.SetDock(_taskPercent, Dock.Right);
        _task = new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(0, 0, 0, 8),
            Child = new StackPanel { Children = { new DockPanel { Children = { _taskPercent, _taskTitle } }, _taskDetail, _taskBar } },
        };
        _task.SetResourceReference(Border.BackgroundProperty, "Surface");

        var head = new StackPanel { Children = { _names, _tools } };
        SetRow(head, 1);
        _scroll = new ScrollViewer { Content = _lines, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(0, 4, -8, 0) };
        SetRow(_scroll, 2);

        var text = Make.Text("TxtDim", Loc.T("Claude veya ChatGPT uzun bir iş yaparken ilerlemesi burada görünür. Kendi MCP sunucunu ayarlardan ekleyebilirsin.",
            "When Claude or ChatGPT works on something long, its progress appears here. You can add your own MCP server in settings."));
        text.TextWrapping = TextWrapping.Wrap;
        text.TextAlignment = TextAlignment.Center;
        var open = new Button { Content = Loc.T("Ayarları aç", "Open settings"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        open.SetResourceReference(StyleProperty, "PillButton");
        open.Click += (_, _) =>
        {
            _c.OpenSettings();
            window.Collapse();
        };
        _hint = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(40, 0, 40, 0), Children = { text, open } };
        SetRow(_hint, 2);

        foreach (var button in new[] { _refresh, _watch })
        {
            button.SetResourceReference(StyleProperty, "PillButton");
            DockPanel.SetDock(button, Dock.Right);
        }

        _refresh.Click += (_, _) => { if (State is { } s) _c.Connections.Show(s, s.Tool); };
        _watch.ToolTip = Loc.T("Beş dakikada bir bakar, değişince adada haber verir.", "Checks every five minutes and tells you when it changes.");
        _watch.Click += (_, _) => ToggleWatch();
        _status.MaxWidth = 230;
        foreach (var child in new UIElement[] { _status, _refresh, _watch }) _footer.Children.Add(child);
        SetRow(_footer, 3);
        foreach (var child in new UIElement[] { _task, head, _scroll, _hint, _footer }) Children.Add(child);
    }

    public Size IslandSize => new(500, _c.Connections.States.Count > 0 ? (_c.Task is null ? 316 : 360) : _c.Task is null ? 212 : 150);

    private ConnectionState? State =>
        _c.Connections.States.FirstOrDefault(s => s.Config.Id == _selected) ?? _c.Connections.States.FirstOrDefault();

    public void Enter()
    {
        _c.Connections.Changed += Update;
        _c.Ticked += UpdateTask;
        if (State is { Busy: false } state) _c.Connections.Show(state, state.Tool);
        Update();
    }

    public void Leave()
    {
        _c.Connections.Changed -= Update;
        _c.Ticked -= UpdateTask;
    }

    private void UpdateTask()
    {
        var task = _c.Task;
        var visible = task is null ? Visibility.Collapsed : Visibility.Visible;
        var changed = _task.Visibility != visible;
        _task.Visibility = visible;
        if (task is not null)
        {
            _taskTitle.Text = task.Title;
            _taskDetail.Text = task.Detail.Length > 0 ? $"{task.Client}: {task.Detail}" : task.Client;
            _taskPercent.Text = task.Progress is { } p ? Loc.Percent(p) : "";
            _taskBar.Value = task.Progress ?? 0;
            _taskBar.Visibility = task.Progress is null ? Visibility.Collapsed : Visibility.Visible;
        }

        _hint.Visibility = task is null && _c.Connections.States.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (changed) _owner.Resize();
    }

    private void Update()
    {
        UpdateTask();
        var states = _c.Connections.States;
        var state = State;
        _footer.Visibility = _scroll.Visibility = state is null ? Visibility.Collapsed : Visibility.Visible;
        _names.Children.Clear();
        _tools.Children.Clear();
        _lines.Children.Clear();
        if (state is not null)
        {
            if (states.Count > 1)
                foreach (var s in states) _names.Children.Add(Pill(s.Config.Name, s == state, () => { _selected = s.Config.Id; _c.Connections.Show(s, s.Tool); }));
            foreach (var tool in state.Tools.Take(6)) _tools.Children.Add(Pill(tool.Title, tool.Name == state.Tool, () => _c.Connections.Show(state, tool.Name)));

            foreach (var line in state.Lines)
            {
                var text = Make.Text("Txt", line, 12.5);
                text.TextWrapping = TextWrapping.Wrap;
                text.Margin = new Thickness(2, 1, 8, 3);
                _lines.Children.Add(text);
            }

            var watching = state.Config.WatchTool == state.Tool && state.Tool.Length > 0;
            _watch.Content = watching ? Loc.T("İzleniyor", "Watching") : Loc.T("İzle", "Watch");
            _watch.Visibility = state.Tool.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _status.Text = state.Error ?? (state.Busy ? Loc.T("Okunuyor…", "Loading…") : state.Config.Name);
            _status.ToolTip = state.Error;
            _status.Tint(state.Error is null ? null : IslandController.Orange, "FgDim");
        }

        _owner.Resize();
    }

    private void ToggleWatch()
    {
        if (State is not { } state) return;
        var tool = state.Config.WatchTool == state.Tool ? "" : state.Tool;
        _c.Store.Update(s =>
        {
            if (s.Connections.FirstOrDefault(c => c.Id == state.Config.Id) is { } saved) saved.WatchTool = tool;
        });
        Update();
    }

    private static RadioButton Pill(string text, bool selected, Action click)
    {
        var label = Make.Text("Txt", text, 12);
        label.MaxWidth = 150;
        var pill = new RadioButton { Content = label, IsChecked = selected, Focusable = false };
        pill.SetResourceReference(StyleProperty, "Chip");
        pill.Click += (_, _) => Safe.Run("Bağlantı seçimi", click);
        return pill;
    }
}
