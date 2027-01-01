using System.Windows;
using System.Windows.Controls;
using DinamikAda.Core;

namespace DinamikAda.UI;

/// <summary>Yapay zekânın sorusu ve yanıt düğmeleri. Yalnızca düğmeye tıklamak yanıt sayılır.</summary>
public sealed class QuestionView : Grid, IDisposable
{
    private const double BaseWidth = 440;

    /// <summary>Soru, kullanıcı tam o noktaya tıklarken belirebilir; ilk anlardaki tıklama yanıt sayılmaz.</summary>
    private static readonly TimeSpan ClickGuard = TimeSpan.FromMilliseconds(700);

    private readonly IslandController _c;
    private readonly TextBlock _client = Make.Text("TxtDim");
    private readonly TextBlock _left = Make.Text("TxtDim");
    private readonly TextBlock _text = Make.Text("TxtBold", size: 14);
    private readonly TextBlock _detail = Make.Text("TxtDim");
    private readonly Grid _buttons = new() { Margin = new Thickness(-4, 12, -4, 0) };
    private readonly StackPanel _panel;
    private AgentQuestion? _question;
    private DateTime _since;

    public QuestionView(IslandController controller)
    {
        _c = controller;
        Width = BaseWidth;
        var icon = Make.Text("Icon", "\uE99A", 15);
        icon.Tint(IslandController.Blue);
        _client.Margin = new Thickness(8, 0, 0, 0);
        _left.Margin = new Thickness(8, 0, 4, 0);
        var close = new Button { Content = "\uE711", Width = 24, Height = 24, FontSize = 10, ToolTip = Loc.T("Yanıtlamadan kapat", "Close without answering") };
        close.SetResourceReference(StyleProperty, "IconButton");
        System.Windows.Automation.AutomationProperties.SetName(close, (string)close.ToolTip);
        close.Click += (_, _) => Choose(null);
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(_left, Dock.Right);
        var head = new DockPanel { Children = { close, _left, icon, _client } };

        foreach (var block in new[] { _text, _detail })
        {
            block.TextWrapping = TextWrapping.Wrap;
            block.TextTrimming = TextTrimming.None;
        }

        _text.Margin = new Thickness(0, 6, 0, 0);
        _detail.Margin = new Thickness(0, 4, 0, 0);
        _panel = new StackPanel { Margin = new Thickness(22, 12, 18, 16), VerticalAlignment = VerticalAlignment.Top, Children = { head, _text, _detail, _buttons } };
        Children.Add(_panel);
        _c.Second += Tick;
    }

    public void Dispose() => _c.Second -= Tick;

    /// <summary>Soru ekranda değilken null verilir; yeniden göründüğünde tıklama koruması baştan başlar.</summary>
    public void Show(AgentQuestion? question)
    {
        if (ReferenceEquals(question, _question)) return;
        _question = question;
        if (question is null) return;
        _since = DateTime.UtcNow;
        _client.Text = Loc.T($"{question.Client} soruyor", $"{question.Client} is asking");
        _text.Text = question.Text;
        _detail.Text = question.Detail;
        _detail.Visibility = question.Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _buttons.Children.Clear();
        _buttons.ColumnDefinitions.Clear();
        for (var i = 0; i < question.Options.Count; i++)
        {
            var index = i;
            // Hiçbir seçenek öne çıkarılmaz; karar kullanıcının.
            var button = new Button { Content = question.Options[i], Height = 32, FontSize = 13, Margin = new Thickness(4, 0, 4, 0), Padding = new Thickness(6, 0, 6, 0) };
            button.SetResourceReference(StyleProperty, "PillButton");
            System.Windows.Automation.AutomationProperties.SetName(button, question.Options[i]);
            button.Click += (_, _) => Choose(index);
            _buttons.ColumnDefinitions.Add(new ColumnDefinition());
            SetColumn(button, i);
            _buttons.Children.Add(button);
        }

        Tick();
        Width = BaseWidth + _c.Settings.SideExtra;
        _panel.Measure(new Size(Width, double.PositiveInfinity));
        Height = Math.Ceiling(_panel.DesiredSize.Height);
    }

    private void Tick()
    {
        if (_question is not { } question) return;
        var left = question.Deadline - DateTime.UtcNow;
        _left.Text = TimerEngine.Format(left > TimeSpan.Zero ? left : TimeSpan.Zero, true);
    }

    private void Choose(int? option)
    {
        if (_question is not { } question || DateTime.UtcNow - _since < ClickGuard) return;
        question.Choose(option);
    }
}
