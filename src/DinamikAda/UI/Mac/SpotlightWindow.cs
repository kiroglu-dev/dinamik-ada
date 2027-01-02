using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Mac;

/// <summary>Arama sonucu.</summary>
/// <param name="Icon">Simgesi okunacak dosya veya uygulama. Boşsa <paramref name="Glyph"/> çizilir.</param>
internal sealed record SearchResult(string Section, string Title, string Detail, string Icon, string Glyph, Action Run)
{
    /// <summary>Dosyalarda Ctrl+Enter klasörü açar.</summary>
    public string FilePath { get; init; } = "";
    public double Score { get; init; }
    public bool IsApp { get; init; }
}

/// <summary>Uygulamaları, ayarları, komutları ve hesapları anında arar. Dosyalar ayrıca, arka planda gelir.</summary>
internal sealed class SearchEngine(MacShell shell)
{
    private sealed record Command(string Name, string Keywords, string Glyph, Action Run, bool IsSetting);

    private List<Command>? _commands;
    private bool _turkish;

    public static string Files => Loc.T("Dosyalar", "Files");

    public List<SearchResult> Find(string query)
    {
        query = query.Trim();
        var results = new List<SearchResult>();
        if (query.Length == 0) return results;
        if (Calculator.Evaluate(query) is { } value)
        {
            var text = Calculator.Format(value, Loc.Culture);
            results.Add(new SearchResult(Loc.T("Hesap Makinesi", "Calculator"), text, Loc.T("Kopyalamak için ↩", "Press ↩ to copy"), "", "\uE8EF", () => Clipboard.SetDataObject(text, true)));
        }

        var found = new List<SearchResult>();
        foreach (var app in shell.Apps.Apps)
        {
            if (TextMatch.Score(query, app.Name) is not (> 0 and var score)) continue;
            found.Add(new SearchResult(Loc.T("Uygulamalar", "Applications"), app.Name, "", app.Icon, "", () => Shell.Open(app.Target)) { Score = score + 2, IsApp = true });
        }

        foreach (var command in Commands())
        {
            // Anahtar sözcükle bulunan, adıyla bulunandan sonra gelir.
            var score = Math.Max(TextMatch.Score(query, command.Name), query.Length < 3 ? 0 : command.Keywords.Split(',').Max(k => TextMatch.Score(query, k)) - 25);
            if (score <= 0) continue;
            found.Add(new SearchResult(command.IsSetting ? Loc.T("Sistem Ayarları", "System Settings") : Loc.T("Komutlar", "Commands"), command.Name, "", "", command.Glyph, command.Run) { Score = score });
        }

        found.Sort((a, b) => b.Score.CompareTo(a.Score));
        if (found.Count > 0)
        {
            results.Add(found[0] with { Section = Loc.T("En İyi Sonuç", "Top Hit") });
            foreach (var group in found.Skip(1).GroupBy(r => r.Section)) results.AddRange(group.Take(group.First().IsApp ? 5 : 3));
        }

        results.Add(new SearchResult(Loc.T("Web", "Web"), Loc.T($"“{query}” için web'de ara", $"Search the web for “{query}”"), "", "", "\uE774",
            () => Shell.Open("https://www.google.com/search?q=" + Uri.EscapeDataString(query))));
        return results;
    }

    public static SearchResult File(string path) => new(Files, Path.GetFileName(path), Short(Path.GetDirectoryName(path) ?? ""), path, "", () => Shell.Open(path)) { FilePath = path };

    private static string Short(string folder)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return folder.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + folder[home.Length..] : folder;
    }

    private List<Command> Commands()
    {
        if (_commands is not null && _turkish == Loc.IsTurkish) return _commands;
        _turkish = Loc.IsTurkish;
        Command Setting(string tr, string en, string keywords, string glyph, string page) => new(Loc.T(tr, en), keywords, glyph, () => Shell.Open("ms-settings:" + page), true);
        Command Action(string tr, string en, string keywords, string glyph, Action run) => new(Loc.T(tr, en), keywords, glyph, run, false);
        return _commands =
        [
            Setting("Ekran", "Display", "çözünürlük,resolution,parlaklık,ölçek,monitor", "\uE7F4", "display"),
            Setting("Ses", "Sound", "hoparlör,mikrofon,speaker,volume", "\uE995", "sound"),
            Setting("Bluetooth", "Bluetooth", "kulaklık,cihaz,device", "\uE702", "bluetooth"),
            Setting("Wi‑Fi", "Wi‑Fi", "wifi,internet,kablosuz,wireless", "\uE701", "network-wifi"),
            Setting("Ağ", "Network", "internet,vpn,ethernet,proxy", "\uE968", "network"),
            Setting("Pil ve Güç", "Battery & Power", "şarj,uyku,energy,sleep", "\uE83F", "powersleep"),
            Setting("Bildirimler", "Notifications", "rahatsız etme,odak,focus", "\uEA8F", "notifications"),
            Setting("Duvar Kâğıdı", "Wallpaper", "arka plan,background", "\uE771", "personalization-background"),
            Setting("Görünüm ve Renkler", "Appearance & Colors", "tema,theme,koyu,dark", "\uE790", "colors"),
            Setting("Uygulamalar", "Installed Apps", "kaldır,program,uninstall", "\uE71D", "appsfeatures"),
            Setting("Varsayılan Uygulamalar", "Default Apps", "tarayıcı,browser", "\uECAA", "defaultapps"),
            Setting("Depolama", "Storage", "disk,alan,space", "\uEDA2", "storagesense"),
            Setting("Yazılım Güncelleme", "Software Update", "windows update,güncelle", "\uE777", "windowsupdate"),
            Setting("Fare", "Mouse", "imleç,cursor,pointer", "\uE962", "mousetouchpad"),
            Setting("İzleme Dörtgeni", "Trackpad", "touchpad,dokunmatik", "\uEFA5", "devices-touchpad"),
            Setting("Klavye", "Keyboard", "tuş,typing,dil", "\uE765", "typing"),
            Setting("Yazıcılar", "Printers", "tarayıcı,scanner,print", "\uE749", "printers"),
            Setting("Dil ve Bölge", "Language & Region", "türkçe,ingilizce,english", "\uF2B7", "regionlanguage"),
            Setting("Tarih ve Saat", "Date & Time", "saat dilimi,timezone", "\uE787", "dateandtime"),
            Setting("Gizlilik", "Privacy", "izin,kamera,konum,permission", "\uE72E", "privacy"),
            Setting("Kullanıcılar", "Users", "hesap,parola,account", "\uE77B", "yourinfo"),
            Setting("Erişilebilirlik", "Accessibility", "büyüteç,ekran okuyucu,magnifier", "\uE776", "easeofaccess"),
            Setting("Hakkında", "About", "sistem,bilgisayar,ram,işlemci", "\uE946", "about"),
            Action("Uygulama Ekranı", "Launchpad", "launchpad,uygulamalar,apps", "\uE71D", () => shell.OpenLaunchpad()),
            Action("Widget'ları Düzenle", "Edit Widgets", "widget,masaüstü,desktop", "\uE74C", shell.OpenWidgets),
            Action("Ekranı Kilitle", "Lock Screen", "kilit,lock", "\uE72E", () => Desktop.LockWorkStation()),
            Action("Uyku", "Sleep", "suspend,uyut", "\uE708", () => Desktop.SetSuspendState(false, false, false)),
            Action(MacStyle.IsDark ? "Açık Görünüme Geç" : "Koyu Görünüme Geç", MacStyle.IsDark ? "Switch to Light Mode" : "Switch to Dark Mode", "tema,theme,dark,light,koyu,açık", "\uE793", () =>
            {
                WindowsTheme.SetDark(!MacStyle.IsDark);
                _commands = null;
            }),
            Action("Çöp Sepetini Boşalt…", "Empty Trash…", "geri dönüşüm,recycle", "\uE74D", RecycleBin.Empty),
            Action("Dinamik Ada Ayarları", "Dynamic Island Settings", "ayar,settings,dock,menü", "\uE713", shell.OpenSettings),
        ];
    }

    /// <summary>Açık/koyu komutunun adı her açılışta güncel olsun.</summary>
    public void Reset() => _commands = null;
}

/// <summary>Ekranın ortasındaki arama kutusu.</summary>
internal sealed class SpotlightWindow : OverlayWindow
{
    private const double BodyWidth = 640, Edge = 40, MaxList = 424;

    private readonly SearchEngine _engine;
    private readonly TextBox _box;
    private readonly TextBlock _hint;
    private readonly StackPanel _list = new() { Margin = new Thickness(8, 0, 8, 8) };
    private readonly ScrollViewer _scroll;
    private readonly Border _glass, _line;
    private readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly List<(Border Row, SearchResult Result)> _rows = [];
    private List<SearchResult> _instant = [], _files = [];
    private int _selected = -1, _version;

    public SpotlightWindow(MacShell shell, MonitorInfo monitor, Backdrop backdrop) : base(shell, monitor, backdrop)
    {
        Title = Loc.T("Ara", "Search");
        _engine = shell.Search;
        _engine.Reset();

        _box = new TextBox
        {
            FontFamily = MacStyle.Font, FontSize = 22, FontWeight = FontWeights.Light, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 200, FocusVisualStyle = null,
        };
        _box.SetResourceReference(ForegroundProperty, "Fg");
        _box.SetResourceReference(TextBox.CaretBrushProperty, "Fg");
        AutomationProperties.SetName(_box, Title);
        _box.TextChanged += (_, _) => Safe.Run("Arama", OnText);
        _hint = MacStyle.Text(Loc.T("Ara", "Search"), 22, FontWeights.Light, "FgDim");
        (_hint.IsHitTestVisible, _hint.Margin) = (false, new Thickness(4, 0, 0, 0));
        var icon = Make.Text("Icon", "\uE721", 19);
        icon.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        (icon.Margin, icon.VerticalAlignment) = (new Thickness(18, 2, 12, 0), VerticalAlignment.Center);
        DockPanel.SetDock(icon, Dock.Left);
        var head = new DockPanel { Height = 56, Background = Brushes.Transparent, Children = { icon, new Grid { Children = { _hint, _box } } } };

        _line = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 6), Visibility = Visibility.Collapsed };
        _line.SetResourceReference(Border.BackgroundProperty, "Line");
        _scroll = new ScrollViewer { Content = _list, MaxHeight = MaxList, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };

        var corner = new CornerRadius(14);
        _glass = new Border { CornerRadius = corner };
        var body = new Border
        {
            CornerRadius = corner, Background = MacStyle.Tint(Dark), BorderBrush = MacStyle.OuterLine(Dark), BorderThickness = new Thickness(0.5),
            Child = new Border
            {
                CornerRadius = new CornerRadius(13.5), BorderBrush = MacStyle.InnerLine(Dark), BorderThickness = new Thickness(0.5),
                Child = new StackPanel { Children = { head, _line, _scroll } },
            },
        };
        Root = new Grid
        {
            Margin = new Thickness(Edge), Width = BodyWidth, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new Border { CornerRadius = corner, Background = Brushes.Black, Margin = new Thickness(1), Effect = new DropShadowEffect { BlurRadius = 36, ShadowDepth = 10, Direction = 270, Opacity = Dark ? 0.6 : 0.35, RenderingBias = RenderingBias.Performance } },
                _glass, body,
            },
        };
        Content = new Grid { Children = { Root } };
        Root.SizeChanged += (_, _) => PaintGlass();
        _wait.Tick += (_, _) =>
        {
            _wait.Stop();
            FindFiles();
        };
        Closed += (_, _) =>
        {
            _wait.Stop();
            shell.Apps.Changed -= OnText;
        };
        shell.Apps.Changed += OnText;
        shell.Apps.Refresh();
    }

    public Grid Root { get; }

    protected override IInputElement FocusTarget => _box;

    protected override Int32Rect Bounds
    {
        get
        {
            var (w, h) = ((BodyWidth + Edge * 2) * Monitor.Scale, (56 + 7 + MaxList + 8 + Edge * 2) * Monitor.Scale);
            return new Int32Rect((int)(Monitor.X + (Monitor.Width - w) / 2), (int)(Monitor.Y + Monitor.Height * 0.2 - Edge * Monitor.Scale), (int)w, (int)h);
        }
    }

    internal void Type(string text, IEnumerable<string>? files = null)
    {
        _box.Text = text;
        if (files is null) return;
        _wait.Stop();
        _files = [.. files.Select(SearchEngine.File)];
        Fill();
    }

    internal int Count => _rows.Count;

    private void PaintGlass()
    {
        var (w, h) = (Root.ActualWidth * Monitor.Scale, Root.ActualHeight * Monitor.Scale);
        var b = Bounds;
        _glass.Background = Backdrop.Brush(new Rect(b.X + Edge * Monitor.Scale, b.Y + Edge * Monitor.Scale, w, h));
    }

    private void OnText()
    {
        var query = _box.Text;
        _hint.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _version++;
        _instant = _engine.Find(query);
        if (query.Trim().Length < 2) _files = [];
        Fill();
        _wait.Stop();
        if (query.Trim().Length >= 2) _wait.Start();
    }

    private void FindFiles()
    {
        var (version, query) = (_version, _box.Text.Trim());
        Safe.Forget("Dosya arama", async () =>
        {
            var files = await FileIndex.FindAsync(query, 6);
            Ui.Post(() =>
            {
                if (version != _version) return; // Bu arada başka bir şey yazıldı.
                _files = [.. files.Select(SearchEngine.File)];
                Fill();
            });
        });
    }

    private void Fill()
    {
        var chosen = _selected > 0 && _selected < _rows.Count ? _rows[_selected].Result.Title : null;
        _rows.Clear();
        _list.Children.Clear();
        var section = "";
        // Web araması her zaman en sonda durur.
        foreach (var result in _instant.SkipLast(1).Concat(_files).Concat(_instant.TakeLast(1)))
        {
            if (result.Section != section)
            {
                section = result.Section;
                var header = MacStyle.Text(section, 11, FontWeights.SemiBold, "FgDim");
                header.Margin = new Thickness(10, _rows.Count == 0 ? 2 : 8, 0, 3);
                _list.Children.Add(header);
            }

            Add(result);
        }

        _line.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _list.Margin = new Thickness(8, 0, 8, _rows.Count > 0 ? 8 : 0);
        _selected = -1;
        // Dosyalar sonradan gelince kullanıcının seçtiği satır kaymasın.
        Select(chosen is null ? 0 : Math.Max(0, _rows.FindIndex(r => r.Result.Title == chosen)));
    }

    private void Add(SearchResult result)
    {
        FrameworkElement icon;
        if (result.Icon.Length > 0)
        {
            var image = new Image { Width = 26, Height = 26 };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            // Simgesi okunamayan dosyada boşluk kalmasın.
            var blank = Make.Text("Icon", "\uE8A5", 17);
            blank.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
            (blank.HorizontalAlignment, blank.VerticalAlignment, blank.Visibility) = (HorizontalAlignment.Center, VerticalAlignment.Center, Visibility.Collapsed);
            IconService.Load(result.Icon, source =>
            {
                image.Source = source;
                blank.Visibility = source is null ? Visibility.Visible : Visibility.Collapsed;
            }, result.IsApp);
            icon = new Grid { Width = 26, Children = { blank, image } };
        }
        else
        {
            var glyph = Make.Text("Icon", result.Glyph, 14);
            (glyph.HorizontalAlignment, glyph.VerticalAlignment, glyph.Foreground) = (HorizontalAlignment.Center, VerticalAlignment.Center, Brushes.White);
            icon = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(6), Background = Theme.Brush(Color.FromRgb(0x8E, 0x8E, 0x93)), Child = glyph, Margin = new Thickness(1) };
        }

        icon.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(icon, Dock.Left);
        var title = MacStyle.Text(result.Title, 14);
        var panel = new DockPanel { Children = { icon } };
        if (result.Detail.Length > 0)
        {
            var detail = MacStyle.Text(result.Detail, 11.5, brush: "FgDim");
            (detail.MaxWidth, detail.Margin) = (250, new Thickness(12, 0, 0, 0));
            DockPanel.SetDock(detail, Dock.Right);
            panel.Children.Add(detail);
        }

        panel.Children.Add(title);
        var row = new Border { Height = 36, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 0, 12, 0), Background = Brushes.Transparent, Child = panel };
        AutomationProperties.SetName(row, result.Title);
        var index = _rows.Count;
        // Liste yenilenince imlecin altına denk gelen satır kendiliğinden seçilmesin, fare gerçekten oynamalı.
        row.MouseMove += (_, _) => Select(index, false);
        row.MouseLeftButtonUp += (_, _) => Run(result, false);
        _rows.Add((row, result));
        _list.Children.Add(row);
    }

    private void Select(int index, bool scroll = true)
    {
        if (index == _selected || index >= _rows.Count) return;
        if (_selected >= 0) Paint(_rows[_selected].Row, false);
        _selected = index;
        if (index < 0) return;
        Paint(_rows[index].Row, true);
        if (index == 0) _scroll.ScrollToTop();
        else if (scroll) _rows[index].Row.BringIntoView();

        static void Paint(Border row, bool on)
        {
            row.Background = on ? Theme.Brush(MacStyle.Blue) : Brushes.Transparent;
            foreach (var text in ((DockPanel)row.Child).Children.OfType<TextBlock>())
            {
                if (on) text.Foreground = Brushes.White;
                else text.SetResourceReference(TextBlock.ForegroundProperty, text.FontSize < 13 ? "FgDim" : "Fg");
            }
        }
    }

    protected override void OnKey(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up or Key.Tab when _rows.Count > 0:
                var back = e.Key == Key.Up || (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.Shift);
                Select((_selected + (back ? -1 : 1) + _rows.Count) % _rows.Count);
                e.Handled = true;
                break;
            case Key.Enter when _selected >= 0:
                Run(_rows[_selected].Result, Keyboard.Modifiers == ModifierKeys.Control);
                e.Handled = true;
                break;
            case Key.Escape when _box.Text.Length > 0: // macOS gibi: ilk Esc yazıyı siler, ikincisi kapatır.
                _box.Clear();
                e.Handled = true;
                break;
            default:
                base.OnKey(e);
                break;
        }
    }

    private void Run(SearchResult result, bool reveal) => Leave(reveal && result.FilePath.Length > 0 ? () => DinamikAda.Services.Shell.Reveal(result.FilePath) : result.Run);
}
