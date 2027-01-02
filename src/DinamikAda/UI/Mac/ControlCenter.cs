using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Mac;

/// <summary>macOS'taki kalın kaydırıcı: beyaz dolgu, içinde simge, ucunda yuvarlak tutamak.</summary>
internal sealed class MacSlider : FrameworkElement
{
    private const double Thick = 22;
    private static readonly Typeface Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private double _value;
    private string _glyph = "";

    public MacSlider(string name)
    {
        Height = Thick;
        AutomationProperties.SetName(this, name);
    }

    public bool Dark { get; init; }
    public bool IsDragging { get; private set; }
    public event Action<double>? Changing;

    /// <summary>Kullanıcı sürüklerken dışarıdan gelen değer tutamağı geri çekmez.</summary>
    public void Set(double value, string glyph)
    {
        if (IsDragging) value = _value;
        if (_value == value && _glyph == glyph) return;
        (_value, _glyph) = (value, glyph);
        InvalidateVisual();
    }

    /// <summary>Tutamağın ortası, çubuğun iki ucunda yarım daire kadar içeride kalır.</summary>
    internal static double ValueAt(double x, double width) => width <= Thick ? 0 : Math.Clamp((x - Thick / 2) / (width - Thick), 0, 1);

    protected override void OnRender(DrawingContext dc)
    {
        const double r = Thick / 2;
        var box = new Rect(0, 0, ActualWidth, Thick);
        var x = r + Math.Clamp(_value, 0, 1) * Math.Max(0, ActualWidth - Thick);
        dc.DrawRoundedRectangle(Theme.Brush(Dark ? Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1C, 0, 0, 0)), null, box, r, r);
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(0, 0, x + r, Thick), r, r);
        dc.DrawEllipse(Theme.Brush(Color.FromArgb(0x1A, 0, 0, 0)), null, new Point(x, r + 0.4), r, r);
        dc.DrawEllipse(Brushes.White, new Pen(Theme.Brush(Color.FromArgb(0x30, 0, 0, 0)), 0.6), new Point(x, r), r - 0.3, r - 0.3);
        if (_glyph.Length == 0) return;
        var text = new FormattedText(_glyph, Loc.Culture, FlowDirection.LeftToRight, Icons, 12, Theme.Brush(Color.FromArgb(0x8C, 0, 0, 0)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(r - text.Width / 2 + 0.5, r - text.Height / 2));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!CaptureMouse()) return;
        IsDragging = true;
        Move(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsDragging) Move(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => IsDragging = false;

    private void Move(MouseEventArgs e)
    {
        _value = ValueAt(e.GetPosition(this).X, ActualWidth);
        InvalidateVisual();
        Changing?.Invoke(_value);
    }
}

/// <summary>Menü çubuğundan açılan Denetim Merkezi.</summary>
internal sealed class ControlCenter : Grid
{
    private const double Gap = 10;

    /// <summary>Yuvarlak düğme, yanında ad ve durum.</summary>
    private sealed class Tile : DockPanel
    {
        private readonly Border _circle;
        private readonly TextBlock _icon, _state;

        public Tile(string glyph, string name, Action press, Action? open = null)
        {
            _icon = Make.Text("Icon", glyph, 14);
            (_icon.HorizontalAlignment, _icon.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
            _circle = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Child = _icon, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            _state = MacStyle.Text("", 11, brush: "FgDim");
            var title = MacStyle.Text(name, 13, FontWeights.SemiBold);
            SetDock(_circle, System.Windows.Controls.Dock.Left);
            Background = Brushes.Transparent;
            Children.Add(_circle);
            Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, _state } });
            AutomationProperties.SetName(this, name);
            MouseEnter += (_, _) => _circle.Opacity = 0.85;
            MouseLeave += (_, _) => _circle.Opacity = 1;
            MouseLeftButtonUp += (_, e) =>
            {
                // macOS'taki gibi: daire açıp kapatır, ad ayrıntılara götürür.
                var onCircle = open is null || _circle.IsMouseOver;
                e.Handled = true;
                Safe.Run("Denetim Merkezi", onCircle ? press : open!);
            };
            Set(false, "");
        }

        public void Set(bool on, string state)
        {
            if (on) _circle.Background = Theme.Brush(MacStyle.Blue);
            else _circle.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
            if (on) _icon.Foreground = Brushes.White;
            else _icon.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            _state.Text = state;
            _state.Visibility = state.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private readonly MacShell _shell;
    private readonly Tile _wifi, _bluetooth;
    private readonly MacSlider _light, _sound;
    private readonly Border _lightCard;
    private readonly TextBlock _output = MacStyle.Text("", 11, brush: "FgDim"), _song = MacStyle.Text("", 13, FontWeights.SemiBold), _artist = MacStyle.Text("", 11, brush: "FgDim");
    private readonly TextBlock _play;
    private readonly Border _cover, _next;
    private readonly TextBlock _note = Make.Text("Icon", "\uE8D6", 18);

    public ControlCenter(MacShell shell)
    {
        _shell = shell;
        var island = shell.Island;
        var dark = MacStyle.IsDark;
        Width = 320;
        Margin = new Thickness(12);
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
        ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < 4; i++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Bağlantılar
        _wifi = new Tile("\uE701", "Wi‑Fi", () => Toggle(shell.Radios.Wifi, shell.Radios.SetWifi, "ms-settings:network-wifi"), () => Go("ms-availablenetworks:"));
        _bluetooth = new Tile("\uE702", "Bluetooth", () => Toggle(shell.Radios.Bluetooth, shell.Radios.SetBluetooth, "ms-settings:bluetooth"), () => Go("ms-settings:bluetooth"));
        var share = new Tile("\uE72D", Loc.T("Paylaşım", "Sharing"), () => Go("ms-settings:crossdevice"));
        share.Set(false, Loc.T("Yakındaki cihazlar", "Nearby devices"));
        var links = new System.Windows.Controls.Primitives.UniformGrid { Columns = 1, Margin = new Thickness(11, 7, 8, 7), Children = { _wifi, _bluetooth, share } };
        Put(Card(links, 148), 0, 0);

        // Odak, tema ve yansıtma
        var focus = new Tile("\uE708", Loc.T("Odak", "Focus"), () => Go("ms-settings:quiethours")) { Margin = new Thickness(11, 0, 8, 0) };
        var small = new Grid();
        small.ColumnDefinitions.Add(new ColumnDefinition());
        small.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
        small.ColumnDefinitions.Add(new ColumnDefinition());
        small.Children.Add(Square("\uE793", Loc.T("Koyu\nGörünüm", "Dark\nMode"), dark, () =>
        {
            shell.Popups.Close();
            WindowsTheme.SetDark(!dark);
        }));
        var mirror = Square("\uE7F4", Loc.T("Ekran\nYansıtma", "Screen\nMirroring"), false, () =>
        {
            shell.Popups.Close();
            Desktop.Send(0x5B, 'K');
        });
        SetColumn(mirror, 2);
        small.Children.Add(mirror);
        Put(new StackPanel { Children = { Card(focus, 69), new Border { Height = Gap }, small } }, 0, 2);

        // Parlaklık ve ses
        _light = new MacSlider(Loc.T("Parlaklık", "Brightness")) { Dark = dark };
        _light.Changing += island.Brightness.Set;
        _lightCard = Slider(Loc.T("Ekran", "Display"), _light, null);
        Put(_lightCard, 1, 0, 3);
        _sound = new MacSlider(Loc.T("Ses", "Volume")) { Dark = dark };
        _sound.Changing += island.Audio.SetVolume;
        _output.MaxWidth = 190;
        Put(Slider(Loc.T("Ses", "Sound"), _sound, _output), 2, 0, 3);

        // Çalan
        _note.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        (_note.HorizontalAlignment, _note.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        _cover = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 10, 0), Child = _note };
        _cover.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
        var playButton = Button("\uE768", Loc.T("Oynat veya duraklat", "Play or pause"), 17, island.Media.PlayPause);
        _play = (TextBlock)playButton.Child;
        _next = Button("\uE893", Loc.T("Sonraki", "Next"), 15, island.Media.Next);
        var playing = new DockPanel { Margin = new Thickness(11, 0, 8, 0) };
        foreach (var (item, side) in new (UIElement, Dock)[] { (_cover, System.Windows.Controls.Dock.Left), (_next, System.Windows.Controls.Dock.Right), (playButton, System.Windows.Controls.Dock.Right) })
        {
            DockPanel.SetDock(item, side);
            playing.Children.Add(item);
        }

        playing.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _song, _artist } });
        Put(Card(playing, 62), 3, 0, 3);

        Loaded += (_, _) => Listen(true);
        Unloaded += (_, _) => Listen(false);
        Update();
    }

    private void Listen(bool on)
    {
        var island = _shell.Island;
        if (on)
        {
            _shell.Radios.Changed += Update;
            _shell.Network.Changed += Update;
            island.Audio.Changed += Update;
            island.Brightness.Changed += Update;
            island.Media.Changed += Update;
            _shell.Radios.Refresh();
            return;
        }

        _shell.Radios.Changed -= Update;
        _shell.Network.Changed -= Update;
        island.Audio.Changed -= Update;
        island.Brightness.Changed -= Update;
        island.Media.Changed -= Update;
    }

    private void Update()
    {
        var (on, off) = (Loc.T("Açık", "On"), Loc.T("Kapalı", "Off"));
        var (radios, network, island) = (_shell.Radios, _shell.Network, _shell.Island);
        var connected = network.Kind == NetworkKind.Wifi;
        var wifi = radios.Wifi ?? connected;
        _wifi.Set(wifi, !wifi ? off : connected && network.Name.Length > 0 ? network.Name : on);
        _bluetooth.Set(radios.Bluetooth == true, radios.Bluetooth switch { true => on, false => off, _ => Loc.T("Kullanılamıyor", "Unavailable") });

        _lightCard.Visibility = island.Brightness.Supported ? Visibility.Visible : Visibility.Collapsed;
        _light.Set(island.Brightness.Level, "\uE706");
        var audio = island.Audio;
        _sound.Set(audio.Muted ? 0 : audio.Volume, IslandController.VolumeGlyph(audio.Volume, audio.Muted));
        _output.Text = audio.OutputName;

        var song = island.Media.State;
        _song.Text = song?.Title ?? Loc.T("Çalmıyor", "Not Playing");
        _artist.Text = song?.Artist ?? "";
        _artist.Visibility = _artist.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _play.Text = song?.Playing == true ? "\uE769" : "\uE768";
        _play.Opacity = song is null ? 0.35 : 1;
        _next.Opacity = song?.CanNext == true ? 1 : 0.35;
        _note.Visibility = song?.Cover is null ? Visibility.Visible : Visibility.Collapsed;
        if (song?.Cover is { } cover) _cover.Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
        else _cover.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
    }

    /// <summary>Windows izin vermiyorsa düğme ilgili ayar sayfasını açar.</summary>
    private void Toggle(bool? state, Action<bool> set, string settings)
    {
        if (state is { } on) set(!on);
        else Go(settings);
    }

    private void Go(string target)
    {
        _shell.Popups.Close();
        Shell.Open(target);
    }

    private void Put(FrameworkElement item, int row, int column, int span = 1)
    {
        if (row > 0) item.Margin = new Thickness(0, Gap, 0, 0);
        SetRow(item, row);
        SetColumn(item, column);
        SetColumnSpan(item, span);
        Children.Add(item);
    }

    private static Border Card(UIElement content, double height = double.NaN)
    {
        var card = new Border { CornerRadius = new CornerRadius(12), Height = height, Child = content, BorderThickness = new Thickness(0.5) };
        card.SetResourceReference(Border.BackgroundProperty, "Card");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        return card;
    }

    private static Border Slider(string name, MacSlider slider, TextBlock? detail)
    {
        var title = MacStyle.Text(name, 13, FontWeights.SemiBold);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
        if (detail is not null)
        {
            DockPanel.SetDock(detail, System.Windows.Controls.Dock.Right);
            head.Children.Add(detail);
        }

        head.Children.Add(title);
        return Card(new StackPanel { Margin = new Thickness(11, 8, 11, 11), Children = { head, slider } });
    }

    private static Border Square(string glyph, string name, bool on, Action press)
    {
        var icon = Make.Text("Icon", glyph, 17);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var label = MacStyle.Text(name, 10.5);
        (label.TextAlignment, label.LineHeight, label.Margin) = (TextAlignment.Center, 12.5, new Thickness(0, 5, 0, 0));
        var card = Card(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { icon, label } }, 69);
        if (on)
        {
            card.Background = Brushes.White;
            icon.Foreground = label.Foreground = Theme.Brush(Color.FromRgb(0x1D, 0x1D, 0x1F));
        }
        else
        {
            icon.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        }

        AutomationProperties.SetName(card, name.Replace('\n', ' '));
        card.MouseEnter += (_, _) => card.Opacity = 0.85;
        card.MouseLeave += (_, _) => card.Opacity = 1;
        card.MouseLeftButtonUp += (_, _) => Safe.Run("Denetim Merkezi", press);
        return card;
    }

    private static Border Button(string glyph, string name, double size, Action press)
    {
        var icon = Make.Text("Icon", glyph, size);
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        (icon.HorizontalAlignment, icon.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        var button = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = Brushes.Transparent, Child = icon, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, name);
        button.MouseEnter += (_, _) => button.SetResourceReference(Border.BackgroundProperty, "Surface");
        button.MouseLeave += (_, _) => button.Background = Brushes.Transparent;
        button.MouseLeftButtonUp += (_, _) => Safe.Run("Müzik düğmesi", press);
        return button;
    }
}
