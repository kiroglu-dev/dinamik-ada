using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DinamikAda.Core;

namespace DinamikAda.UI.Mac;

internal sealed record MenuEntry(string Text, Action? Run = null)
{
    public static MenuEntry Line { get; } = new("-");

    public string Shortcut { get; init; } = "";
    public bool Checked { get; init; }

    /// <summary>Tıklanamayan, soluk açıklama satırı.</summary>
    public static MenuEntry Note(string text) => new(text);
}

/// <summary>macOS menüsünün içi: mavi vurgulu satırlar, sağda kısayollar, ince ayraçlar.</summary>
internal sealed class MacMenu : StackPanel
{
    private sealed record Row(Border Box, TextBlock Text, TextBlock Shortcut, TextBlock Check, MenuEntry Entry);

    private readonly List<Row> _rows = [];
    private readonly PopupHost _host;
    private int _selected = -1;

    public MacMenu(PopupHost host, IEnumerable<MenuEntry> entries, double minWidth = 190)
    {
        _host = host;
        Margin = new Thickness(4.5);
        MinWidth = minWidth;
        var list = entries.ToList();
        var checks = list.Any(e => e.Checked);
        foreach (var entry in list)
        {
            if (ReferenceEquals(entry, MenuEntry.Line))
            {
                var line = new Border { Height = 1, Margin = new Thickness(10, 5, 10, 5) };
                line.SetResourceReference(Border.BackgroundProperty, "Line");
                Children.Add(line);
                continue;
            }

            Add(entry, checks);
        }

        MouseLeave += (_, _) => Select(-1);
    }

    /// <summary>Sol ve sağ ok menü çubuğunda komşu menüye geçer.</summary>
    public Action<int>? Sideways { get; init; }

    public bool OnKey(int key)
    {
        switch (key)
        {
            case 0x28: Ui.Post(() => Move(1)); return true;
            case 0x26: Ui.Post(() => Move(-1)); return true;
            case 0x25 when Sideways is not null: Ui.Post(() => Sideways(-1)); return true;
            case 0x27 when Sideways is not null: Ui.Post(() => Sideways(1)); return true;
            case 0x0D when _selected >= 0: Ui.Post(() => { if (_selected >= 0) Run(_rows[_selected].Entry); }); return true;
            default: return false;
        }
    }

    private void Add(MenuEntry entry, bool checks)
    {
        var check = MacStyle.Text(entry.Checked ? "✓" : "", 12, FontWeights.SemiBold);
        check.Width = checks ? 15 : 0;
        var text = MacStyle.Text(entry.Text, brush: entry.Run is null ? "FgDim" : "Fg");
        text.MaxWidth = 420;
        var shortcut = MacStyle.Text(entry.Shortcut, brush: "FgDim");
        shortcut.Margin = new Thickness(28, 0, 0, 0);
        DockPanel.SetDock(check, Dock.Left);
        DockPanel.SetDock(shortcut, Dock.Right);
        var box = new Border
        {
            CornerRadius = new CornerRadius(5), Height = 23, Padding = new Thickness(checks ? 5 : 10, 0, 10, 1), Background = Brushes.Transparent,
            Child = new DockPanel { Children = { check, shortcut, text } },
        };
        AutomationProperties.SetName(box, entry.Text);
        Children.Add(box);
        if (entry.Run is null) return;
        var index = _rows.Count;
        _rows.Add(new Row(box, text, shortcut, check, entry));
        box.MouseEnter += (_, _) => Select(index);
        box.MouseLeftButtonUp += (_, _) => Run(entry);
    }

    private void Move(int step)
    {
        if (_rows.Count == 0) return;
        Select(_selected < 0 ? (step > 0 ? 0 : _rows.Count - 1) : (_selected + step + _rows.Count) % _rows.Count);
    }

    private void Select(int index)
    {
        if (_selected == index) return;
        if (_selected >= 0) Paint(_rows[_selected], false);
        _selected = index;
        if (index >= 0) Paint(_rows[index], true);

        static void Paint(Row row, bool on)
        {
            if (on)
            {
                row.Box.Background = Theme.Brush(MacStyle.Blue);
                row.Text.Foreground = row.Shortcut.Foreground = row.Check.Foreground = Brushes.White;
                return;
            }

            row.Box.Background = Brushes.Transparent;
            row.Text.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            row.Check.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            row.Shortcut.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        }
    }

    private void Run(MenuEntry entry)
    {
        _host.Close();
        Ui.Post(() => entry.Run?.Invoke());
    }
}

/// <summary>macOS uyarı kutusu: simge, kalın başlık, açıklama ve alt alta düğmeler.</summary>
internal sealed class MacAlert : StackPanel
{
    public MacAlert(string glyph, string title, string text, params (string Text, bool Primary, Action Click)[] buttons)
    {
        Width = 260;
        Margin = new Thickness(16, 20, 16, 16);
        var icon = Make.Text("Icon", glyph, 36);
        icon.Margin = new Thickness(0, 0, 0, 14);
        Children.Add(icon);
        foreach (var (content, size, weight) in new[] { (title, 13.0, FontWeights.Bold), (text, 11.5, FontWeights.Normal) })
        {
            if (content.Length == 0) continue;
            var block = MacStyle.Text(content, size, weight);
            block.TextWrapping = TextWrapping.Wrap;
            block.TextAlignment = TextAlignment.Center;
            block.Margin = new Thickness(0, 0, 0, 10);
            Children.Add(block);
        }

        foreach (var (label, primary, click) in buttons)
        {
            var caption = MacStyle.Text(label);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            var button = new Border { CornerRadius = new CornerRadius(6), Height = 28, Margin = new Thickness(0, 6, 0, 0), Child = caption };
            if (primary)
            {
                button.Background = Theme.Brush(MacStyle.Blue);
                caption.Foreground = Brushes.White;
            }
            else
            {
                button.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
            }

            button.MouseEnter += (_, _) => button.Opacity = 0.85;
            button.MouseLeave += (_, _) => button.Opacity = 1;
            button.MouseLeftButtonUp += (_, _) => Safe.Run("Uyarı düğmesi", click);
            AutomationProperties.SetName(button, label);
            Children.Add(button);
        }
    }
}
