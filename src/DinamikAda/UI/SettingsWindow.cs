using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI;

/// <summary>Ayarlar ekranı. Her değişiklik anında adaya uygulanır, ayrı bir "kaydet" adımı yoktur.</summary>
public sealed class SettingsWindow : Window
{
    private readonly IslandController _c;
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(28, 22, 20, 24), Focusable = false };
    private readonly StackPanel _menu = new() { Margin = new Thickness(12, 18, 12, 12) };
    private readonly DispatcherTimer _commit = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private Action<Settings>? _pending;
    private StackPanel _page = new();
    private int _section;

    public SettingsWindow(IslandController controller, int section = 0)
    {
        _c = controller;
        _section = section;
        Title = Loc.T("Dinamik Ada Ayarları", "Dynamic Island Settings");
        Width = 860;
        Height = 660;
        MinWidth = 720;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Theme.Brush(Color.FromRgb(0x17, 0x17, 0x1A));
        UseLayoutRounding = true;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/DinamikAda;component/Assets/icon.ico"));
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/DinamikAda;component/UI/Styles.xaml", UriKind.Relative) });
        Resources["Accent"] = Theme.Brush(Theme.SystemAccent());

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(204) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(new Border { Background = Theme.Brush(Color.FromRgb(0x10, 0x10, 0x12)), Child = _menu });
        Grid.SetColumn(_scroll, 1);
        grid.Children.Add(_scroll);
        Content = grid;

        _commit.Tick += (_, _) => Flush();
        _c.Notifications.AccessChanged += OnAccess;
        _c.Connections.Changed += OnConnections;
        Closed += (_, _) =>
        {
            Flush();
            _c.Notifications.AccessChanged -= OnAccess;
            _c.Connections.Changed -= OnConnections;
        };
        SourceInitialized += (_, _) => DarkTitleBar();
        Build();
    }

    private Settings S => _c.Settings;

    private void Build()
    {
        _menu.Children.Clear();
        var sections = new (string Glyph, string Name, Action Build)[]
        {
            ("\uE790", Loc.T("Tasarım", "Design"), BuildDesign),
            ("\uE7C9", Loc.T("Davranış", "Behavior"), BuildBehavior),
            ("\uE74C", Loc.T("Özellikler", "Features"), BuildModules),
            ("\uE787", Loc.T("Takvim ve süre", "Calendar & timer"), BuildTime),
            ("\uE99A", Loc.T("Yapay zekâ", "AI"), BuildAgents),
            ("\uE7F4", Loc.T("macOS görünümü", "macOS look"), BuildMac),
            ("\uE75B", Loc.T("Üst bar ve çentik", "Menu bar & notch"), BuildBar),
            ("\uE946", Loc.T("Hakkında", "About"), BuildAbout),
        };
        for (var i = 0; i < sections.Length; i++)
        {
            var index = i;
            var icon = Make.Text("Icon", sections[i].Glyph, 15);
            var name = Make.Text("Txt", sections[i].Name, 14);
            name.Margin = new Thickness(12, 0, 0, 0);
            var button = new RadioButton
            {
                GroupName = "sections",
                IsChecked = i == _section,
                Content = new StackPanel { Orientation = Orientation.Horizontal, Width = 148, Height = 24, Children = { icon, name } },
                Margin = new Thickness(0, 0, 0, 4),
            };
            button.SetResourceReference(StyleProperty, "Chip");
            button.Background = Brushes.Transparent;
            AutomationProperties.SetName(button, sections[i].Name);
            button.Click += (_, _) =>
            {
                _section = index;
                ShowSection(sections[index].Name, sections[index].Build);
            };
            _menu.Children.Add(button);
        }

        ShowSection(sections[_section].Name, sections[_section].Build);
    }

    public void Go(int section)
    {
        _section = section;
        Build();
    }

    private void ShowSection(string title, Action build)
    {
        Flush();
        _page = new StackPanel { MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Stretch };
        var heading = Make.Text("TxtBold", title, 22);
        heading.Margin = new Thickness(0, 0, 0, 14);
        _page.Children.Add(heading);
        build();
        _scroll.Content = _page;
        _scroll.ScrollToTop();
    }

    // Bölümler

    private void BuildDesign()
    {
        Header(Loc.T("Ada biçimi", "Island shape"));
        var modes = new WrapPanel();
        foreach (var (mode, name, about) in new[]
                 {
                     (IslandMode.Island, Loc.T("Ada", "Island"), Loc.T("iPhone'daki gibi havada duran kapsül", "Floating capsule, like on iPhone")),
                     (IslandMode.Notch, Loc.T("Çentik", "Notch"), Loc.T("MacBook'taki gibi kenara yapışık", "Attached to the edge, like on MacBook")),
                     (IslandMode.Drop, Loc.T("Damla", "Drop"), Loc.T("Kenardan akan geniş kıvrımlar", "Wide curves flowing from the edge")),
                     (IslandMode.Line, Loc.T("Çizgi", "Line"), Loc.T("Boşta incecik, gerekince büyür", "Hair-thin when idle, grows when needed")),
                     (IslandMode.Card, Loc.T("Kart", "Card"), Loc.T("Windows 11 tarzı az yuvarlak köşe", "Gently rounded, Windows 11 style")),
                 })
        {
            var title = Make.Text("TxtBold", name);
            title.Margin = new Thickness(2, 7, 0, 0);
            var text = Make.Text("TxtDim", about, 11);
            text.TextWrapping = TextWrapping.Wrap;
            text.Height = 32;
            text.Margin = new Thickness(2, 1, 0, 0);
            var card = new RadioButton
            {
                GroupName = "mode",
                IsChecked = S.Mode == mode,
                Content = new StackPanel { Width = 158, Children = { new ModePreview { Mode = mode, Height = 64 }, title, text } },
            };
            card.SetResourceReference(StyleProperty, "Chip");
            AutomationProperties.SetName(card, name);
            card.Click += (_, _) => Set(s => s.Mode = mode);
            modes.Children.Add(card);
        }

        _page.Children.Add(modes);

        Choice(Loc.T("Renk teması", "Color theme"), null, S.Theme, (s, v) => s.Theme = v,
            (IslandTheme.Black, Loc.T("Siyah", "Black")), (IslandTheme.Graphite, Loc.T("Grafit", "Graphite")),
            (IslandTheme.Light, Loc.T("Açık", "Light")), (IslandTheme.Glass, Loc.T("Saydam", "Translucent")),
            (IslandTheme.Accent, Loc.T("Windows rengi", "Windows accent")), (IslandTheme.Album, Loc.T("Albüm kapağı", "Album art")));
        Choice(Loc.T("Boştayken göster", "Show when idle"), null, S.Idle, (s, v) => s.Idle = v,
            (IdleContent.Clock, Loc.T("Saat", "Clock")), (IdleContent.ClockDate, Loc.T("Tarih ve saat", "Date and time")),
            (IdleContent.Battery, Loc.T("Pil", "Battery")), (IdleContent.Empty, Loc.T("Boş", "Nothing")));
        Choice(Loc.T("Animasyon", "Animation"), null, S.Motion, (s, v) => s.Motion = v,
            (MotionStyle.Lively, Loc.T("Canlı", "Lively")), (MotionStyle.Smooth, Loc.T("Yumuşak", "Smooth")),
            (MotionStyle.Reduced, Loc.T("Kapalı", "Off")));

        Header(Loc.T("Ölçüler", "Sizing"));
        Range(Loc.T("Boyut", "Size"), 0.8, 1.4, S.Scale, 0.05, v => Loc.Percent2(v), (s, v) => s.Scale = v);
        Range(Loc.T("Boştaki genişlik", "Idle width"), 80, 260, S.IdleWidth, 2, Pixels, (s, v) => s.IdleWidth = v);
        Range(Loc.T("Çentik yan payı", "Notch side width"), 0, 100, S.NotchExtra, 2, Pixels, (s, v) => s.NotchExtra = v,
            Loc.T("Yalnızca Çentik biçiminde, sağa ve sola bu kadar ekler.", "Notch shape only. Adds this much on the left and on the right."));
        Range(Loc.T("Üst boşluk", "Top gap"), 0, 40, S.TopGap, 1, Pixels, (s, v) => s.TopGap = v,
            Loc.T("Çentik ve Damla kenara yapışıktır, bunu kullanmaz.", "Notch and Drop are attached to the edge and ignore this."));
        Range(Loc.T("Köşe yuvarlaklığı", "Corner roundness"), 0.4, 1.6, S.Roundness, 0.05, v => Loc.Percent2(v), (s, v) => s.Roundness = v);
        Range(Loc.T("Opaklık", "Opacity"), 0.2, 1, S.Opacity, 0.05, v => Loc.Percent2(v), (s, v) => s.Opacity = v);
        Toggle(Loc.T("Gölge", "Shadow"), null, S.Shadow, (s, v) => s.Shadow = v);
        Toggle(Loc.T("İnce kenarlık", "Thin border"), Loc.T("Koyu duvar kağıdında adayı belirginleştirir.", "Makes the island stand out on dark wallpapers."), S.Border, (s, v) => s.Border = v);
    }

    private void BuildBehavior()
    {
        Choice(Loc.T("Ada nasıl açılsın?", "How should it open?"), null, S.Trigger, (s, v) => s.Trigger = v,
            (ExpandTrigger.Hover, Loc.T("Üzerine gelince", "On hover")), (ExpandTrigger.Click, Loc.T("Tıklayınca", "On click")));
        Range(Loc.T("Açılma gecikmesi", "Hover delay"), 0, 1000, S.HoverDelayMs, 20, v => $"{v:0} ms", (s, v) => s.HoverDelayMs = (int)v,
            Loc.T("Yanlışlıkla açılıyorsa artır.", "Increase this if it opens by accident."));
        Choice(Loc.T("Konum", "Position"), null, S.Place, (s, v) => s.Place = v,
            (HorizontalPlace.Left, Loc.T("Sol", "Left")), (HorizontalPlace.Center, Loc.T("Orta", "Center")), (HorizontalPlace.Right, Loc.T("Sağ", "Right")));
        Choice(Loc.T("Ekran", "Display"), null, S.Monitor, (s, v) => s.Monitor = v,
            (MonitorMode.Primary, Loc.T("Ana ekran", "Main display")), (MonitorMode.Cursor, Loc.T("Farenin olduğu ekran", "Display with the cursor")),
            (MonitorMode.All, Loc.T("Bütün ekranlar", "All displays")));

        Header(Loc.T("Görünürlük", "Visibility"));
        Toggle(Loc.T("Tam ekranda gizle", "Hide in full screen"), Loc.T("Oyun, film ve sunum sırasında ada kaybolur.", "Hides during games, movies and presentations."), S.HideInFullscreen, (s, v) => s.HideInFullscreen = v);
        Toggle(Loc.T("Boştayken gizle", "Hide when idle"), Loc.T("Fareyi ekranın üst kenarına götürünce geri gelir.", "Move the mouse to the top edge to bring it back."), S.AutoHideIdle, (s, v) => s.AutoHideIdle = v);
        Toggle(Loc.T("Tekerlekle ses ayarı", "Scroll to change volume"), Loc.T("Kapalı adanın üzerinde fare tekerleğini çevir.", "Scroll over the closed island."), S.ScrollVolume, (s, v) => s.ScrollVolume = v);

        Header(Loc.T("Genel", "General"));
        var startup = Switch(StartupManager.IsEnabled, Loc.T("Windows ile başlat", "Start with Windows"));
        startup.Click += (_, _) => Safe.Run("Otomatik başlatma", () =>
        {
            StartupManager.Set(startup.IsChecked == true);
            startup.IsChecked = StartupManager.IsEnabled;
        });
        Row(Loc.T("Windows ile başlat", "Start with Windows"), null, startup);
        Choice(Loc.T("Dil", "Language"), null, S.Language, (s, v) =>
            {
                s.Language = v;
                Ui.Post(() =>
                {
                    Title = Loc.T("Dinamik Ada Ayarları", "Dynamic Island Settings");
                    Build();
                });
            },
            (AppLanguage.Auto, Loc.T("Windows dili", "Windows language")), (AppLanguage.Turkish, "Türkçe"), (AppLanguage.English, "English"));
        Toggle(Loc.T("Ekran kartıyla çiz", "Draw with the graphics card"), Loc.T("Yalnızca çok yüksek çözünürlükte animasyon takılıyorsa aç. Yeniden başlatınca geçerli olur.", "Turn on only if animations stutter at very high resolutions. Takes effect after a restart."), S.HardwareRendering, (s, v) => s.HardwareRendering = v);
    }

    private void BuildModules()
    {
        Header(Loc.T("Müzik", "Music"));
        Toggle(Loc.T("Müzik denetimi", "Media controls"), Loc.T("Spotify, tarayıcı, VLC ve diğer oynatıcılar.", "Spotify, browsers, VLC and other players."), S.MediaEnabled, (s, v) => s.MediaEnabled = v);
        Toggle(Loc.T("Şarkı değişince göster", "Show track changes"), null, S.TrackChangeHud, (s, v) => s.TrackChangeHud = v);
        Toggle(Loc.T("Canlı ses dalgası", "Live audio waves"), Loc.T("Hoparlör çıkışını yalnızca müzik çalarken dinler, hiçbir şeyi kaydetmez.", "Listens to speaker output only while music plays. Nothing is recorded."), S.VisualizerEnabled, (s, v) => s.VisualizerEnabled = v);

        Header(Loc.T("Sistem göstergeleri", "System indicators"));
        Toggle(Loc.T("Ses düzeyi", "Volume"), null, S.VolumeHud, (s, v) => s.VolumeHud = v);
        Toggle(Loc.T("Parlaklık", "Brightness"), Loc.T("Dizüstü ekranlarında çalışır.", "Works on laptop displays."), S.BrightnessHud, (s, v) => s.BrightnessHud = v);
        Toggle(Loc.T("Windows göstergesini gizle", "Hide the Windows indicator"), Loc.T("Ses ve parlaklık değişince alttaki Windows penceresi yerine yalnızca ada görünür.", "Shows only the island, not the Windows flyout, when volume or brightness changes."), S.HideSystemOsd, (s, v) => s.HideSystemOsd = v);
        Toggle(Loc.T("Şarj ve düşük pil", "Charging and low battery"), null, S.PowerHud, (s, v) => s.PowerHud = v);
        Toggle(Loc.T("Bluetooth aygıtları", "Bluetooth devices"), Loc.T("Aygıt bildiriyorsa pil düzeyini de gösterir.", "Also shows the battery level if the device reports it."), S.BluetoothHud, (s, v) => s.BluetoothHud = v);
        Toggle(Loc.T("Kamera ve mikrofon noktası", "Camera and microphone dot"), Loc.T("Yeşil: kamera, turuncu: mikrofon kullanımda.", "Green: camera in use, orange: microphone in use."), S.PrivacyDots, (s, v) => s.PrivacyDots = v);

        Header(Loc.T("Bildirimler", "Notifications"));
        Toggle(Loc.T("Bildirimleri adada göster", "Show notifications in the island"),
            Loc.T("Windows kendi bildirimini de göstermeye devam eder. İstemezsen Rahatsız Etmeyin'i aç.", "Windows still shows its own banner. Turn on Do Not Disturb to avoid duplicates."),
            S.Notifications, (s, v) => s.Notifications = v);
        if (S.Notifications && _c.Notifications.Denied)
        {
            var open = Button(Loc.T("Windows ayarını aç", "Open Windows settings"), () => Shell.Open("ms-settings:privacy-notifications"));
            Row(Loc.T("Bildirim izni kapalı", "Notification access is off"), Loc.T("İzin verdikten sonra yukarıdaki anahtarı kapatıp aç.", "After allowing it, turn the switch above off and on."), open);
        }

        Toggle(Loc.T("Bildirim içeriğini göster", "Show notification content"), Loc.T("Kapalıyken yalnızca uygulama adı görünür.", "When off, only the app name is shown."), S.NotificationContent, (s, v) => s.NotificationContent = v);

        Header(Loc.T("Kopyalananlar", "Clipboard"));
        Toggle(Loc.T("Kopyalananları listele", "Keep a list of copied items"), Loc.T("Metin, bağlantı, renk, resim ve dosya. Liste bellekte durur, bilgisayar kapanınca silinir. Parola yöneticilerinin gizlediği içerik alınmaz.", "Text, links, colors, images and files. The list stays in memory and is gone when the app closes. Content hidden by password managers is skipped."), S.ClipboardEnabled, (s, v) => s.ClipboardEnabled = v);
        Toggle(Loc.T("Kopyalayınca göster", "Show when something is copied"), Loc.T("Ekranını paylaşıyorsan kapatmak isteyebilirsin.", "You may want this off while sharing your screen."), S.ClipboardHud, (s, v) => s.ClipboardHud = v);

        Header(Loc.T("Dosya rafı ve ayna", "File shelf and mirror"));
        Toggle(Loc.T("Dosya rafı", "File shelf"), Loc.T("Dosyayı adaya sürükle, başka pencerede geri al.", "Drag files to the island and pick them up elsewhere."), S.ShelfEnabled, (s, v) => s.ShelfEnabled = v);
        Toggle(Loc.T("Taşıyınca raftan çıkar", "Remove after dragging out"), null, S.ShelfRemoveAfterDrag, (s, v) => s.ShelfRemoveAfterDrag = v);
        Toggle(Loc.T("Kamera aynası", "Camera mirror"), Loc.T("Kamera yalnızca ayna sekmesi açıkken çalışır.", "The camera runs only while the mirror tab is open."), S.MirrorEnabled, (s, v) => s.MirrorEnabled = v);
    }

    private void BuildTime()
    {
        Header(Loc.T("Takvim", "Calendar"));
        var about = Make.Text("TxtDim", Loc.T(
            "Takviminin iCal (.ics) bağlantısını veya dosya yolunu yapıştır. Google Takvim'de: Ayarlar > takvimin > \"iCal biçiminde gizli adres\". Bağlantı bu bilgisayarda şifreli saklanır.",
            "Paste your calendar's iCal (.ics) link or file path. In Google Calendar: Settings > your calendar > \"Secret address in iCal format\". The link is stored encrypted on this PC."));
        about.TextWrapping = TextWrapping.Wrap;
        about.Margin = new Thickness(0, 0, 0, 10);
        _page.Children.Add(about);

        var box = new TextBox
        {
            Text = S.CalendarSource, FontSize = 13, Padding = new Thickness(10, 8, 10, 8), BorderThickness = new Thickness(0),
            Background = Brushes.Transparent, Foreground = Brushes.White, CaretBrush = Brushes.White,
        };
        AutomationProperties.SetName(box, Loc.T("Takvim bağlantısı", "Calendar link"));
        var frame = new Border { CornerRadius = new CornerRadius(8), Child = box, Margin = new Thickness(0, 0, 0, 10) };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        _page.Children.Add(frame);
        var status = Make.Text("TxtDim");
        status.Margin = new Thickness(12, 0, 0, 0);
        void Report() => status.Text = _c.Calendar.Error
            ?? (_c.Calendar.HasSource && _c.Calendar.Events.Count > 0 ? Loc.T($"{_c.Calendar.Events.Count} etkinlik okundu", $"{_c.Calendar.Events.Count} events loaded") : "");
        Report();
        _c.Calendar.Changed += Report;
        status.Unloaded += (_, _) => _c.Calendar.Changed -= Report;
        var save = Button(Loc.T("Bağla", "Connect"), () => _c.Store.Update(s => s.CalendarSource = box.Text));
        _page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { save, status } });

        Header("Pomodoro");
        string Minutes(double v) => Loc.T($"{v:0} dk", $"{v:0} min");
        Range(Loc.T("Odaklanma", "Focus"), 5, 90, S.PomodoroWork, 5, Minutes, (s, v) => s.PomodoroWork = (int)v);
        Range(Loc.T("Kısa mola", "Short break"), 1, 30, S.PomodoroBreak, 1, Minutes, (s, v) => s.PomodoroBreak = (int)v);
        Range(Loc.T("Uzun mola", "Long break"), 5, 60, S.PomodoroLongBreak, 5, Minutes, (s, v) => s.PomodoroLongBreak = (int)v,
            Loc.T("Her dört odaklanma turundan sonra.", "After every fourth focus round."));
        Toggle(Loc.T("Süre dolunca ses çal", "Play a sound when time's up"), null, S.TimerSound, (s, v) => s.TimerSound = v);
    }

    private void BuildAgents()
    {
        Header(Loc.T("Claude ve ChatGPT", "Claude and ChatGPT"));
        Note(Loc.T("Bağladığın uygulama adada mesaj ve iş ilerlemesi gösterebilir, düğmeli soru sorabilir, listene metin gönderebilir, zamanlayıcıyı ve müziği yönetebilir. Çalan şarkıyı, zamanlayıcıyı ve pili görür; kopyaladıklarını, dosyalarını, takvimini ve bildirimlerini göremez.",
            "A connected app can show messages and task progress, ask questions with buttons, send text to your list, and control the timer and music. It can see the current track, timer and battery, but not your clipboard, files, calendar or notifications."));
        AgentRow(AgentApp.ClaudeDesktop, "Claude", Loc.T("Masaüstü uygulaması. Bağladıktan sonra Claude'u kapatıp aç.", "Desktop app. Restart Claude after connecting."));
        AgentRow(AgentApp.ClaudeCode, "Claude Code", Loc.T("Yeni açılan oturumlarda görünür.", "Appears in new sessions."));
        AgentRow(AgentApp.ChatGpt, "ChatGPT", Loc.T("Masaüstü uygulaması ve Codex. Bağladıktan sonra kapatıp aç. Tarayıcıdaki ChatGPT bu bilgisayara ulaşamaz.", "Desktop app and Codex. Restart it after connecting. ChatGPT in the browser can't reach this PC."));
        Toggle(Loc.T("Adayı kullanmalarına izin ver", "Let them use the island"), Loc.T("Kapatırsan bağlı uygulamalar adaya hiçbir şey yazamaz.", "When off, connected apps can't write anything to the island."), S.AgentEnabled, (s, v) => s.AgentEnabled = v);

        Header(Loc.T("MCP sunucuların", "Your MCP servers"));
        Note(Loc.T("Kendi panelin gibi bir MCP sunucusunu ekle, bilgileri adada görünsün. Takvimi varsa etkinlikleri Takvim sekmesine kendiliğinden gelir. Ada yalnızca okuyan araçları çalıştırır. Adres ve anahtar bu bilgisayarda şifreli saklanır.",
            "Add an MCP server, such as your own dashboard, to see its information in the island. If it has a calendar, its events appear in the Calendar tab automatically. The island only runs read-only tools. The address and key are stored encrypted on this PC."));
        foreach (var connection in S.Connections)
        {
            var state = _c.Connections.States.FirstOrDefault(s => s.Config.Id == connection.Id);
            var about = connection.Address?.Host ?? Loc.T("Adres okunamadı, silip yeniden ekle.", "Couldn't read the address. Remove it and add it again.");
            if (state?.Error is { } error) about += Loc.T(". Son hata: ", ". Last error: ") + error;
            Row(connection.Name, about, Button(Loc.T("Kaldır", "Remove"), () =>
            {
                Set(s => s.Connections.RemoveAll(c => c.Id == connection.Id));
                Build();
            }));
            if (state?.HasCalendar != true && connection.SyncCalendar) continue;
            Toggle(Loc.T($"{connection.Name} takvimini eşle", $"Sync the {connection.Name} calendar"),
                Loc.T("Etkinlikler Takvim sekmesinde görünür, 15 dakikada bir yenilenir. Ada takvimi değiştirmez.", "Events appear in the Calendar tab and refresh every 15 minutes. The island never changes the calendar."),
                connection.SyncCalendar, (s, v) =>
                {
                    if (s.Connections.FirstOrDefault(c => c.Id == connection.Id) is { } saved) saved.SyncCalendar = v;
                });
        }

        if (S.Connections.Count < McpConnection.Limit) ConnectionForm();
    }

    private void AgentRow(AgentApp app, string name, string about)
    {
        var exe = Environment.ProcessPath ?? "";
        var installed = AgentSetup.IsInstalled(app);
        var connected = installed && AgentSetup.IsConnected(app, exe);
        var button = Button(connected ? Loc.T("Bağlantıyı kes", "Disconnect") : Loc.T("Bağla", "Connect"), () => { });
        button.IsEnabled = installed;
        button.Click += (_, _) => Safe.Forget("Yapay zekâ bağlantısı", async () =>
        {
            button.IsEnabled = false;
            try
            {
                if (connected) await AgentSetup.DisconnectAsync(app);
                else
                {
                    await AgentSetup.ConnectAsync(app, exe);
                    Set(s => s.AgentEnabled = true);
                }
            }
            catch (Exception e)
            {
                Log.Error("Yapay zekâ bağlantısı: " + app, e);
                MessageBox.Show(this, Loc.T($"{name} ayarı değiştirilemedi. Ayar dosyası bozuk veya kullanımda olabilir; dosyaya dokunulmadı.", $"Couldn't change the {name} settings. The file may be invalid or in use; it was left as it was."), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            if (_section == AgentSection) Build();
        });
        Row(name, !installed ? Loc.T("Bu bilgisayarda bulunamadı.", "Not found on this PC.") : connected ? Loc.T("Bağlı. ", "Connected. ") + about : about, button);
    }

    private void ConnectionForm()
    {
        var name = Field(Loc.T("Ad", "Name"), new TextBox { MaxLength = 30 });
        var address = Field(Loc.T("MCP adresi (https://…)", "MCP address (https://…)"), new TextBox());
        var token = Field(Loc.T("Anahtar (adreste yoksa)", "Key (if not part of the address)"), new PasswordBox());
        var status = Make.Text("TxtDim");
        status.TextWrapping = TextWrapping.Wrap;
        status.Margin = new Thickness(12, 0, 0, 0);
        status.MaxWidth = 440;
        var add = Button(Loc.T("Dene ve ekle", "Test and add"), () => { });
        add.Click += (_, _) => Safe.Forget("MCP ekleme", async () =>
        {
            if (McpClient.ParseAddress(address.Text) is not { } uri)
            {
                status.Text = Loc.T("Adres https:// ile başlamalı.", "The address must start with https://.");
                return;
            }

            add.IsEnabled = false;
            status.Text = Loc.T("Deneniyor…", "Testing…");
            try
            {
                var count = await ConnectionService.TestAsync(uri, token.Password.Trim());
                if (count == 0)
                {
                    status.Text = Loc.T("Bağlandı ama adada gösterilebilecek, yalnızca okuyan bir araç bulunamadı.", "Connected, but it has no read-only tool the island can show.");
                    return;
                }

                var title = name.Text.Trim().Length > 0 ? name.Text.Trim() : uri.Host;
                Set(s => s.Connections.Add(new McpConnection { Name = title, AddressSecret = Secret.Protect(uri.AbsoluteUri), TokenSecret = Secret.Protect(token.Password.Trim()) }));
                if (_section == AgentSection) Build();
            }
            catch (McpException e)
            {
                status.Text = e.Message;
            }
            finally
            {
                add.IsEnabled = true;
            }
        });
        _page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), Children = { add, status } });
    }

    private T Field<T>(string label, T box) where T : Control
    {
        (box.FontSize, box.Padding, box.BorderThickness) = (13, new Thickness(8, 6, 8, 6), new Thickness(0));
        (box.Background, box.Foreground) = (Brushes.Transparent, Brushes.White);
        if (box is TextBox text) text.CaretBrush = Brushes.White;
        if (box is PasswordBox password) password.CaretBrush = Brushes.White;
        AutomationProperties.SetName(box, label);
        var title = Make.Text("TxtDim", label);
        title.Width = 190;
        title.Margin = new Thickness(12, 0, 8, 0);
        var frame = new Border { CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 4), Child = new DockPanel { Children = { title, box } } };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        _page.Children.Add(frame);
        return box;
    }

    private void Note(string text)
    {
        var about = Make.Text("TxtDim", text);
        about.TextWrapping = TextWrapping.Wrap;
        about.Margin = new Thickness(0, 0, 0, 10);
        _page.Children.Add(about);
    }

    private void BuildMac()
    {
        Note(Loc.T("Masaüstünü macOS gibi gösterir. Her parça ayrı açılıp kapanır, kapatınca Windows eski haline döner.",
            "Makes the desktop look like macOS. Each part can be turned on separately, and Windows goes back to normal when you turn it off."));
        Row(Loc.T("Kurulum ekranı", "Setup screen"), Loc.T("Parçaları tek yerden, önizlemeyle seç.", "Choose the parts in one place, with a preview."),
            Button(Loc.T("Aç", "Open"), () =>
            {
                Close(); // Seçimler değişince bu sayfa eski kalırdı.
                _c.OpenSetup();
            }));
        Header(Loc.T("Menü çubuğu", "Menu bar"));
        Toggle(Loc.T("Menü çubuğunu göster", "Show the menu bar"),
            Loc.T("Bütün ekranların üstünde durur. Ada, MacBook çentiği olur. Menülerdeki komutlar öndeki uygulamaya kısayol olarak gönderilir.",
                "Sits at the top of every display and turns the island into a MacBook notch. Menu commands are sent to the front app as shortcuts."),
            S.MacMenuBar, (s, v) => s.SetMenuBar(v));
        Row(Loc.T("Görünüm ve öğeler", "Look and items"), Loc.T("Saydamlık, renk, boy, simgeler, saat ve çentik.", "Transparency, color, size, icons, clock and notch."),
            Button(Loc.T("Aç", "Open"), () => Go(BarSection)));

        Header(Loc.T("Arama", "Search"));
        Toggle(Loc.T("Kendi arama ekranını kullan", "Use the built-in search"),
            Loc.T("Menü çubuğundaki büyüteç uygulamaları, dosyaları, ayarları, hesapları ve web'i arar. Kapalıyken Windows aramasını açar.",
                "The magnifier in the menu bar searches apps, files, settings, calculations and the web. When off, it opens Windows search."),
            S.MacSearch, (s, v) => s.MacSearch = v);
        Choice(Loc.T("Kısayol", "Shortcut"),
            _c.Mac.SearchKeyTaken ? Loc.T("Bu kısayolu başka bir uygulama kullanıyor, diğerini seç.", "Another app uses this shortcut. Pick the other one.") : Loc.T("Her uygulamadan aramayı açar.", "Opens search from any app."),
            S.SearchKey, (s, v) => s.SearchKey = v, (SearchKey.Off, Loc.T("Kapalı", "Off")), (SearchKey.AltSpace, "Alt + " + Loc.T("Boşluk", "Space")), (SearchKey.CtrlSpace, "Ctrl + " + Loc.T("Boşluk", "Space")));

        Header(Loc.T("Uygulama ekranı", "Launchpad"));
        Toggle(Loc.T("Kendi uygulama ekranını kullan", "Use the built-in Launchpad"),
            Loc.T("Dock'taki uygulamalar simgesi bütün uygulamaları tam ekranda sayfa sayfa gösterir. Kapalıyken Başlat menüsünü açar.",
                "The apps icon in the Dock shows every app full screen, page by page. When off, it opens the Start menu."),
            S.MacLaunchpad, (s, v) => s.MacLaunchpad = v);
        if (S.LaunchpadHidden.Count > 0)
            Row(Loc.T("Gizlenen uygulamalar", "Hidden apps"), Loc.T($"{S.LaunchpadHidden.Count} uygulama gizli.", $"{S.LaunchpadHidden.Count} hidden."),
                Button(Loc.T("Hepsini göster", "Show all"), () =>
                {
                    Set(s => s.LaunchpadHidden = []);
                    Build();
                }));

        Header("Dock");
        Toggle(Loc.T("Dock'u göster", "Show the Dock"),
            Loc.T("Ana ekranın altında durur. İlk açılışta görev çubuğuna sabitlediğin uygulamaları alır; simgeleri sürükleyerek sıralayabilirsin.",
                "Sits at the bottom of the main display. It starts with the apps pinned to your taskbar; drag icons to reorder them."),
            S.MacDock, (s, v) => s.MacDock = v);
        Toggle(Loc.T("Windows görev çubuğunu gizle", "Hide the Windows taskbar"),
            Loc.T("Dock kapanınca, uygulamadan çıkınca veya uygulama çökünce görev çubuğu kendiliğinden geri gelir.",
                "The taskbar comes back by itself when the Dock is turned off, or when the app quits or crashes."),
            S.HideTaskbar, (s, v) => s.HideTaskbar = v);
        Range(Loc.T("Simge boyu", "Icon size"), 32, 80, S.DockSize, 2, Pixels, (s, v) => s.DockSize = v);
        Range(Loc.T("Büyütme", "Magnification"), 1, 2, S.DockMagnify, 0.1, v => v <= 1 ? Loc.T("Kapalı", "Off") : v.ToString("0.0", Loc.Culture) + "x", (s, v) => s.DockMagnify = v);
        Toggle(Loc.T("Otomatik gizle", "Hide automatically"), Loc.T("Fareyi ekranın en altına götürünce açılır.", "Move the pointer to the bottom edge to bring it back."), S.DockAutoHide, (s, v) => s.DockAutoHide = v);

        Header(Loc.T("Masaüstünü göster", "Show desktop"));
        Toggle(Loc.T("Sıcak köşe", "Hot corner"),
            Loc.T("Fareyi ekranın sağ alt köşesine götürünce pencereler iner, yeniden götürünce geri gelir. Aynı iş için Windows + D tuşları ve sistem menüsündeki komut her zaman çalışır.",
                "Move the pointer to the bottom-right corner to hide all windows, and again to bring them back. Windows + D and the system menu command always work too."),
            S.DesktopCorner, (s, v) => s.DesktopCorner = v);
        BuildWidgets();
    }

    private void BuildBar()
    {
        var bar = S.Bar;
        if (!S.MacMenuBar)
            Row(Loc.T("Üst bar kapalı", "The menu bar is off"), Loc.T("Aşağıdaki bar ayarları açınca geçerli olur.", "The bar options below apply once it is on."),
                Button(Loc.T("Üst barı aç", "Turn on"), () =>
                {
                    Set(s => s.SetMenuBar(true));
                    Refresh();
                }));

        Choice(Loc.T("Zemin", "Background"), null, bar.Style, (s, v) =>
            {
                s.Bar.Use(v);
                Ui.Post(Refresh); // Koyuluk kaydırıcısı yeni değeri göstersin.
            },
            (BarStyle.Clear, Loc.T("Saydam", "Transparent")), (BarStyle.Glass, Loc.T("Buzlu cam", "Frosted glass")),
            (BarStyle.Black, Loc.T("Siyah", "Black")), (BarStyle.Island, Loc.T("Çentikle aynı", "Same as the notch")));
        if (bar.Style is BarStyle.Clear or BarStyle.Glass)
        {
            Range(Loc.T("Renk yoğunluğu", "Tint strength"), 0, 1, bar.Tint, 0.02, v => Loc.Percent2(v), (s, v) => s.Bar.Tint = v,
                Loc.T("Sıfırda renk katılmaz, duvar kâğıdı olduğu gibi görünür.", "At zero no color is added and the wallpaper shows through."));
            Choice(Loc.T("Zemine katılan renk", "Tint color"), null, bar.Tone, (s, v) =>
                {
                    s.Bar.Tone = v;
                    if (s.Bar.Tint < 0.02) s.Bar.Tint = BarSettings.GlassTint; // Renk seçip bir şey görmemek şaşırtırdı.
                    Ui.Post(Refresh);
                },
                (BarTone.Auto, Loc.T("Duvar kâğıdına göre", "Match wallpaper")), (BarTone.Dark, Loc.T("Koyu", "Dark")), (BarTone.Light, Loc.T("Açık", "Light")), (BarTone.Accent, Loc.T("Windows rengi", "Windows accent")));
        }

        Header(Loc.T("Ayrıntılar", "Details"));
        Toggle(Loc.T("Pencere ekranı kaplayınca siyah yap", "Turn black when a window is maximized"), Loc.T("Bar ve çentik tek parça görünür, pencere küçülünce eski haline döner.", "The bar blends with a black notch and returns when the window is restored."), bar.BlackWhenMaximized, (s, v) => s.Bar.BlackWhenMaximized = v);
        Toggle(Loc.T("Alt çizgi", "Bottom line"), null, bar.Line, (s, v) => s.Bar.Line = v);

        Choice(Loc.T("Yazı ve simge rengi", "Text and icon color"), null, bar.Ink, (s, v) => s.Bar.Ink = v,
            (BarInk.Auto, Loc.T("Zemine göre", "Match background")), (BarInk.White, Loc.T("Beyaz", "White")), (BarInk.Black, Loc.T("Siyah", "Black")));
        Toggle(Loc.T("Yazı gölgesi", "Text shadow"), Loc.T("Karışık bir duvar kâğıdında okumayı kolaylaştırır.", "Helps reading over a busy wallpaper."), bar.InkShadow, (s, v) => s.Bar.InkShadow = v);

        Header(Loc.T("Boyut", "Size"));
        Range(Loc.T("Bar yüksekliği", "Bar height"), 28, 40, S.MenuBarHeight, 1, Pixels, (s, v) => s.MenuBarHeight = v);
        Range(Loc.T("Yazı ve simge boyu", "Text and icon size"), 0.85, 1.25, bar.Scale, 0.05, v => Loc.Percent2(v), (s, v) => s.Bar.Scale = v);
        Toggle(Loc.T("Bütün ekranlarda göster", "Show on all displays"), null, bar.AllDisplays, (s, v) => s.Bar.AllDisplays = v);

        Header(Loc.T("Çentik", "Notch"));
        if (S.MacMenuBar)
            Range(Loc.T("Bara göre boy", "Height against the bar"), -8, 6, S.NotchOffset, 1, v => v == 0 ? Loc.T("Aynı", "Same") : $"{v:+0;-0} px", (s, v) => s.NotchOffset = v,
                Loc.T("Eksi değerde bardan kısa, artı değerde uzun olur.", "Below zero it is shorter than the bar, above zero taller."));
        Range(Loc.T("Boştaki genişlik", "Idle width"), 80, 260, S.IdleWidth, 2, Pixels, (s, v) => s.IdleWidth = v);
        Range(Loc.T("Yan pay", "Side width"), 0, 100, S.NotchExtra, 2, Pixels, (s, v) => s.NotchExtra = v);
        Range(Loc.T("Alt köşe yuvarlaklığı", "Bottom corner roundness"), 0.4, 1.6, S.Roundness, 0.05, v => Loc.Percent2(v), (s, v) => s.Roundness = v);
        Range(Loc.T("Üst kıvrım", "Top curve"), 0, 1.5, S.NotchFlare, 0.05, v => Loc.Percent2(v), (s, v) => s.NotchFlare = v, Loc.T("Çentiğin ekranın kenarına aktığı yer.", "Where the notch flows into the screen edge."));
        Range(Loc.T("Opaklık", "Opacity"), 0.2, 1, S.Opacity, 0.05, v => Loc.Percent2(v), (s, v) => s.Opacity = v);
        Choice(Loc.T("Çentik rengi", "Notch color"), null, S.Theme, (s, v) => s.Theme = v,
            (IslandTheme.Black, Loc.T("Siyah", "Black")), (IslandTheme.Graphite, Loc.T("Grafit", "Graphite")),
            (IslandTheme.Light, Loc.T("Açık", "Light")), (IslandTheme.Glass, Loc.T("Saydam", "Translucent")),
            (IslandTheme.Accent, Loc.T("Windows rengi", "Windows accent")), (IslandTheme.Album, Loc.T("Albüm kapağı", "Album art")));
        Choice(Loc.T("Çentik boştayken", "When the notch is idle"), null, S.Idle, (s, v) => s.Idle = v,
            (IdleContent.Empty, Loc.T("Boş", "Nothing")), (IdleContent.Clock, Loc.T("Saat", "Clock")),
            (IdleContent.ClockDate, Loc.T("Tarih ve saat", "Date and time")), (IdleContent.Battery, Loc.T("Pil", "Battery")));
        Toggle(Loc.T("Boştayken çentiği gizle", "Hide the notch when idle"), Loc.T("Yalnızca bar kalır. Fareyi üst kenarın ortasına götürünce veya bir şey çalınca geri gelir.", "Only the bar stays. Move the mouse to the middle of the top edge, or play something, to bring it back."), S.AutoHideIdle, (s, v) => s.AutoHideIdle = v);

        Header(Loc.T("Bardaki öğeler", "Items in the bar"));
        Toggle(Loc.T("Uygulama menüleri", "App menus"), Loc.T("Dosya, Düzen, Görüntü… Kapalıyken yalnızca uygulamanın adı kalır.", "File, Edit, View… When off, only the app name stays."), bar.Menus, (s, v) => s.Bar.Menus = v);
        Toggle(Loc.T("Pil", "Battery"), null, bar.Battery, (s, v) => s.Bar.Battery = v);
        Toggle(Loc.T("Pil yüzdesi", "Battery percentage"), null, S.MenuBarBatteryPercent, (s, v) => s.MenuBarBatteryPercent = v);
        Toggle(Loc.T("Ağ", "Network"), null, bar.Network, (s, v) => s.Bar.Network = v);
        Toggle(Loc.T("Arama", "Search"), null, bar.Search, (s, v) => s.Bar.Search = v);
        Toggle(Loc.T("Denetim Merkezi", "Control Center"), null, bar.Controls, (s, v) => s.Bar.Controls = v);
        Toggle(Loc.T("Bildirim alanı oku", "System tray arrow"), Loc.T("Görev çubuğu gizliyken tepsideki simgelere buradan ulaşılır.", "Opens the tray icons while the taskbar is hidden."), bar.Tray, (s, v) => s.Bar.Tray = v);

        Header(Loc.T("Saat", "Clock"));
        Toggle(Loc.T("Tarih", "Date"), null, bar.Date, (s, v) => s.Bar.Date = v);
        Toggle(Loc.T("Gün adı", "Day of the week"), null, bar.Weekday, (s, v) => s.Bar.Weekday = v);
        Toggle(Loc.T("Saniye", "Seconds"), null, bar.Seconds, (s, v) => s.Bar.Seconds = v);
        Choice(Loc.T("Saat biçimi", "Time format"), null, bar.Hours, (s, v) => s.Bar.Hours = v,
            (ClockHours.Auto, Loc.T("Dile göre", "By language")), (ClockHours.H24, Loc.T("24 saat", "24-hour")), (ClockHours.H12, Loc.T("12 saat", "12-hour")));

        Header(Loc.T("Başa dön", "Start over"));
        Row(Loc.T("Bu sayfayı sıfırla", "Reset this page"), Loc.T("Yalnızca bar ve çentik görünümü varsayılana döner.", "Only the bar and notch look go back to their defaults."),
            Button(Loc.T("Sıfırla", "Reset"), () =>
            {
                Set(s => s.ResetBar());
                Refresh();
            }));
    }

    /// <summary>Sayfayı bulunduğu yerde yeniden çizer.</summary>
    private void Refresh()
    {
        var at = _scroll.VerticalOffset;
        Build();
        _scroll.UpdateLayout();
        _scroll.ScrollToVerticalOffset(at);
    }

    private void BuildWidgets()
    {
        Header(Loc.T("Masaüstü widget'ları", "Desktop widgets"));
        Toggle(Loc.T("Widget'ları göster", "Show widgets"),
            Loc.T("Ana ekranın masaüstünde, pencerelerin altında durur. Sürükleyerek taşınır, sağ tıkla boyu değişir veya kaldırılır.",
                "They sit on the main display's desktop, under your windows. Drag to move, right-click to resize or remove."),
            S.MacWidgets, (s, v) => s.MacWidgets = v);
        Row(Loc.T("Widget ekle veya kaldır", "Add or remove widgets"), Loc.T("Saat, takvim, hava durumu, pil, müzik, sistem ve fotoğraf.", "Clock, calendar, weather, battery, music, system and photo."),
            Button(Loc.T("Galeriyi aç", "Open gallery"), () =>
            {
                WindowState = WindowState.Minimized; // Masaüstü görünsün.
                _c.Mac.OpenWidgets();
            }));
        Range(Loc.T("Widget boyu", "Widget size"), 0.8, 1.4, S.WidgetScale, 0.05, v => Loc.Percent2(v), (s, v) => s.WidgetScale = v);
        var city = new TextBox
        {
            Text = S.WeatherCity, FontSize = 13, Width = 180, Padding = new Thickness(10, 6, 10, 6), BorderThickness = new Thickness(0), MaxLength = 80,
            Background = Brushes.Transparent, Foreground = Brushes.White, CaretBrush = Brushes.White, VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(city, Loc.T("Şehir", "City"));
        void Save()
        {
            if (city.Text.Trim() != S.WeatherCity) Set(s => s.WeatherCity = city.Text.Trim());
        }

        city.LostKeyboardFocus += (_, _) => Save();
        city.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Save();
        };
        var frame = new Border { CornerRadius = new CornerRadius(8), Child = city };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        Row(Loc.T("Hava durumu şehri", "Weather city"), Loc.T("Yalnızca hava widget'ı açıkken, yazdığın şehir adı Open-Meteo.com'a sorulur. Konumun okunmaz.", "Only while the weather widget is on, the city you type is sent to Open-Meteo.com. Your location is not read."), frame);
    }

    private void BuildAbout()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
        Row("Dinamik Ada " + version, Loc.T("Windows 11 için açık kaynak dinamik ada.", "An open-source dynamic island for Windows 11."), null);
        Row(Loc.T("Günlük dosyası", "Log file"), Loc.T("Sorun bildirirken bu dosyayı ekleyebilirsin.", "You can attach this when reporting a problem."),
            Button(Loc.T("Klasörü aç", "Open folder"), () =>
            {
                Directory.CreateDirectory(AppPaths.Root);
                Shell.Open(AppPaths.Root);
            }));
        Row(Loc.T("Ayarları sıfırla", "Reset settings"), Loc.T("Takvim ve MCP bağlantıları dahil bütün seçimler başa döner. Raf ve sabitlenenler silinmez.", "Restores every option, including calendar and MCP links. The shelf and pinned items are kept."),
            Button(Loc.T("Sıfırla", "Reset"), () =>
            {
                if (MessageBox.Show(this, Loc.T("Bütün ayarlar varsayılana dönsün mü?", "Restore all settings to their defaults?"), Title,
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                _c.Store.Reset();
                Build();
            }));
        Row(Loc.T("Uygulamadan çık", "Quit"), null, Button(Loc.T("Çık", "Quit"), () => Application.Current.Shutdown()));
    }

    // Satır parçaları

    private void Set(Action<Settings> change) => _c.Store.Update(change);

    /// <summary>Kaydırıcı sürüklenirken her piksel için diske yazılmasın.</summary>
    private void SetSoon(Action<Settings> change)
    {
        _pending = change;
        if (!_commit.IsEnabled) _commit.Start();
    }

    private void Flush()
    {
        _commit.Stop();
        if (_pending is not { } change) return;
        _pending = null;
        Set(change);
    }

    private void OnAccess()
    {
        if (_section == 2) Build();
    }

    internal const int MacSection = 5, BarSection = 6;
    private const int AgentSection = 4;
    private string _errors = "";

    /// <summary>Yalnızca hata durumu değişince yenilenir; yoksa kullanıcının yazdığı alanlar silinirdi.</summary>
    private void OnConnections()
    {
        var errors = string.Join("|", _c.Connections.States.Select(s => s.Config.Id + s.Error + s.HasCalendar));
        if (errors == _errors) return;
        _errors = errors;
        if (_section == AgentSection && !IsKeyboardFocusWithin) Build();
    }

    private void Header(string text)
    {
        var header = Make.Text("TxtDim", text, 13);
        header.Margin = new Thickness(0, _page.Children.Count > 1 ? 22 : 4, 0, 8);
        _page.Children.Add(header);
    }

    private void Row(string title, string? about, UIElement? control)
    {
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0), Children = { Make.Text("Txt", title, 14) } };
        if (about is not null)
        {
            var note = Make.Text("TxtDim", about);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 2, 0, 0);
            texts.Children.Add(note);
        }

        var grid = new Grid { MinHeight = 32 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(texts);
        if (control is not null)
        {
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }

        var box = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(0, 0, 0, 4), Child = grid };
        box.Background = Theme.Brush(Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF));
        _page.Children.Add(box);
    }

    private static CheckBox Switch(bool value, string name)
    {
        var box = new CheckBox { IsChecked = value };
        box.SetResourceReference(StyleProperty, "Switch");
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static Button Button(string text, Action click)
    {
        var button = new Button { Content = text, Focusable = true };
        button.SetResourceReference(StyleProperty, "PillButton");
        button.Click += (_, _) => Safe.Run("Ayar düğmesi", click);
        return button;
    }

    private void Toggle(string title, string? about, bool value, Action<Settings, bool> set)
    {
        var box = Switch(value, title);
        box.Click += (_, _) => Set(s => set(s, box.IsChecked == true));
        Row(title, about, box);
    }

    private void Choice<T>(string title, string? about, T value, Action<Settings, T> set, params (T Value, string Name)[] options) where T : struct, Enum
    {
        Header(title);
        var panel = new WrapPanel();
        foreach (var (option, name) in options)
        {
            var chip = new RadioButton { Content = name, GroupName = typeof(T).Name, IsChecked = option.Equals(value) };
            chip.SetResourceReference(StyleProperty, "Chip");
            chip.Click += (_, _) => Set(s => set(s, option));
            panel.Children.Add(chip);
        }

        _page.Children.Add(panel);
    }

    private void Range(string title, double min, double max, double value, double step, Func<double, string> format,
        Action<Settings, double> set, string? about = null)
    {
        var label = Make.Text("Txt", format(value));
        label.Width = 58;
        label.TextAlignment = TextAlignment.Right;
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, Width = 210, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step * 4 };
        slider.SetResourceReference(StyleProperty, "SettingSlider");
        AutomationProperties.SetName(slider, title);
        slider.ValueChanged += (_, e) =>
        {
            label.Text = format(e.NewValue);
            SetSoon(s => set(s, e.NewValue));
        };
        // Fare tekerleği sayfayı kaydırsın, değeri değiştirmesin.
        Row(title, about, new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { slider, label } });
    }

    private static string Pixels(double v) => $"{v:0} px";

    private void DarkTitleBar()
    {
        var on = 1;
        _ = DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle, 20, ref on, sizeof(int));
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
