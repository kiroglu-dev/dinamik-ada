using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Pages;

/// <summary>Son kopyalananlar. Satıra tıklamak öğeyi yeniden panoya koyar.</summary>
public sealed class ClipboardPage : Grid, IIslandPage
{
    private readonly IslandController _c;
    private readonly ExpandedView _owner;
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _empty;
    private readonly DockPanel _footer = new() { LastChildFill = false, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _count = Make.Text("TxtDim");
    private ClipEntry? _copied;

    public ClipboardPage(IslandController controller, ExpandedView owner)
    {
        _c = controller;
        _owner = owner;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/DinamikAda;component/UI/PageStyles.xaml", UriKind.Relative) });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(-4, 0, -8, 0) };
        var icon = Make.Text("Icon", "\uE8C8", 22);
        icon.Tint(null, "FgDim");
        var hint = Make.Text("TxtDim", Loc.T("Kopyaladıkların burada görünür", "Things you copy appear here"));
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.Margin = new Thickness(0, 8, 0, 0);
        _empty = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { icon, hint } };

        var clear = new Button { Content = Loc.T("Temizle", "Clear"), ToolTip = Loc.T("Sabitlenenler kalır", "Pinned items stay") };
        clear.SetResourceReference(StyleProperty, "PillButton");
        clear.Click += (_, _) => _c.Clipboard.Clear();
        DockPanel.SetDock(clear, Dock.Right);
        _footer.Children.Add(_count);
        _footer.Children.Add(clear);
        SetRow(_footer, 1);
        foreach (var child in new UIElement[] { _scroll, _empty, _footer }) Children.Add(child);
    }

    public Size IslandSize => new(480, _c.Clipboard.Items.Count > 2 ? 316 : 212);

    public void Enter()
    {
        _copied = null;
        _c.Clipboard.Changed += Update;
        _scroll.ScrollToTop();
        Update();
    }

    public void Leave()
    {
        _c.Clipboard.Changed -= Update;
        _list.Children.Clear();
    }

    private void Update()
    {
        var items = _c.Clipboard.Items;
        _list.Children.Clear();
        foreach (var item in items) _list.Children.Add(Row(item));
        _empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _footer.Visibility = _scroll.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _count.Text = Loc.T($"{items.Count} öğe, yeniden kopyalamak için tıkla", items.Count == 1 ? "1 item, click to copy again" : $"{items.Count} items, click to copy again");
        _owner.Resize();
    }

    private Border Row(ClipEntry item)
    {
        var art = new Make.Art(28, 7) { Margin = new Thickness(0, 0, 10, 0) };
        var color = item.Kind == ClipKind.Color ? ParseColor(item.Text.Trim()) : null;
        art.Set(item.Thumbnail, IslandController.ClipGlyph(item.Kind), color);

        var text = Make.Text("Txt", item.Preview);
        var copied = ReferenceEquals(item, _copied);
        var time = Make.Text("TxtDim", copied ? Loc.T("Kopyalandı", "Copied") : item.Pinned ? "" : item.At.ToString("HH:mm", Loc.Culture), 11);
        if (copied) time.Tint(IslandController.Green);
        time.Margin = new Thickness(8, 0, 4, 0);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
        if (item.Kind == ClipKind.Link) buttons.Children.Add(Icon("\uE8A7", Loc.T("Tarayıcıda aç", "Open in browser"), () => Shell.Open(item.Text.Trim())));
        if (item.Kind == ClipKind.Files && item.Files is [var file]) buttons.Children.Add(Icon("\uE8DA", Loc.T("Klasöründe göster", "Show in folder"), () => Shell.Reveal(file)));
        var pin = Icon(item.Pinned ? "\uE77A" : "\uE718", item.Pinned ? Loc.T("Sabitlemeyi kaldır", "Unpin") : Loc.T("Sabitle", "Pin"), () => _c.Clipboard.TogglePin(item));
        if (item.Kind is not (ClipKind.Image or ClipKind.Files) || item.Pinned) buttons.Children.Add(pin);
        buttons.Children.Add(Icon("\uE711", Loc.T("Listeden sil", "Delete"), () => _c.Clipboard.Remove(item)));

        var mark = Make.Text("Icon", "\uE840", 11);
        mark.Tint(null, "FgDim");
        mark.Margin = new Thickness(6, 0, 4, 0);
        mark.Visibility = item.Pinned ? Visibility.Visible : Visibility.Collapsed;

        var panel = new DockPanel();
        foreach (var right in new FrameworkElement[] { buttons, mark, time }) DockPanel.SetDock(right, Dock.Right);
        foreach (var child in new UIElement[] { art, buttons, mark, time, text }) panel.Children.Add(child);

        var row = new Border { Height = 40, CornerRadius = new CornerRadius(10), Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 0, 4, 2), Cursor = System.Windows.Input.Cursors.Hand, Background = Brushes.Transparent, Child = panel };
        row.MouseEnter += (_, _) =>
        {
            row.SetResourceReference(Border.BackgroundProperty, "Surface");
            buttons.Visibility = Visibility.Visible;
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = Brushes.Transparent;
            buttons.Visibility = Visibility.Collapsed;
        };
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _copied = item;
            if (!_c.Clipboard.Copy(item)) _copied = null;
        };
        return row;
    }

    private static Button Icon(string glyph, string tip, Action click)
    {
        var button = new Button { Content = glyph, ToolTip = tip, Width = 26, Height = 26, FontSize = 12 };
        button.SetResourceReference(StyleProperty, "IconButton");
        System.Windows.Automation.AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => Safe.Run("Pano düğmesi", click);
        return button;
    }

    private static Color? ParseColor(string text)
    {
        // CSS'te saydamlık sondadır (#RRGGBBAA), WPF'te baştadır. Simge için yalnızca renk yeter.
        try { return (Color)ColorConverter.ConvertFromString(text.Length == 9 ? text[..7] : text); }
        catch (FormatException) { return null; }
    }
}
