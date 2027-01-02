using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DinamikAda.Core;
using DinamikAda.Services;
using DinamikAda.UI;
using DinamikAda.UI.Mac;
using MediaState = DinamikAda.Services.MediaState;

namespace DinamikAda;

/// <summary>
/// Geliştirici araçları. Gerçek ayarlara dokunmaz, örnek verilerle çalışır.
/// --shots KLASÖR [island|mac]: bütün tasarımların ve sekmelerin resmini çizer (README görselleri de böyle üretilir). İki yarısı aynı anda ayrı ayrı çalıştırılabilir.
/// --shots KLASÖR icons: kurulu uygulamaların simgelerini Dock boyunda, üç kat büyütülmüş çizer. Kişisel bilgi içerir, paylaşılmaz.
/// --bench SANİYE RAPOR [software] [motion]: ses dalgası (motion ile açılıp kapanma) sırasında yükü ölçer.
/// --load SANİYE RAPOR: gerçek servislerle çalışır, özellikleri sırayla açıp her birinin yükünü ölçer.
/// --stress SANİYE RAPOR: adayı hızla rastgele durumlara sokar, hata ve kaynak sızıntısı arar.
/// --mac SANİYE KLASÖR [all]: macOS görünümünü gerçek masaüstünde açar, menüleri sırayla gezip ekran resmini kaydeder.
/// </summary>
internal static class DevTools
{
    private const double ShotScale = 2;

    public static bool TryRun(App app, string[] args)
    {
        if (args.Length < 2 || args[0] is not ("--shots" or "--stress" or "--bench" or "--load" or "--mac")) return false;
        AppPaths.Root = Path.Combine(Path.GetTempPath(), "DinamikAda-dev-" + Environment.ProcessId);
        if (args[0] == "--shots")
        {
            var code = 0;
            try
            {
                Directory.CreateDirectory(AppPaths.Root);
                if (args.Contains("icons")) IconShots(args[1]);
                else
                {
                    if (!args.Contains("mac")) IslandShots(args[1]);
                    if (!args.Contains("island")) MacShots(args[1]);
                }
            }
            catch (Exception e)
            {
                File.WriteAllText(Path.Combine(args[1], "hata.txt"), e.ToString());
                code = 1;
            }

            Cleanup();
            app.Shutdown(code);
        }
        else if (args[0] == "--bench")
        {
            Bench(app, int.Parse(args[1], CultureInfo.InvariantCulture), args[2], args.Contains("software"), args.Contains("motion"));
        }
        else if (args[0] == "--mac")
        {
            Mac(app, int.Parse(args[1], CultureInfo.InvariantCulture), args[2], args[3..]);
        }
        else if (args[0] == "--load")
        {
            Load(app, int.Parse(args[1], CultureInfo.InvariantCulture), args[2]);
        }
        else
        {
            Stress(app, int.Parse(args[1], CultureInfo.InvariantCulture), args[2]);
        }

        return true;
    }

    private static void Cleanup() => Safe.Run("Geçici klasör", () => Directory.Delete(AppPaths.Root, true));

    // Örnek veriler

    private static IslandController Demo(Action<Settings>? change = null)
    {
        var store = new SettingsStore(Path.Combine(AppPaths.Root, Guid.NewGuid().ToString("N"), "settings.json"));
        change?.Invoke(store.Current);
        Loc.Apply(store.Current.Language);
        return new IslandController(store);
    }

    private static MediaState Song(bool playing = true)
    {
        var cover = Cover();
        return new MediaState("Gece Vapuru", "Örnek Sanatçı", "Spotify.exe", playing)
        {
            CanNext = true, CanPrevious = true, CanSeek = true, Shuffle = true, Repeat = false,
            Position = TimeSpan.FromSeconds(83), Duration = TimeSpan.FromSeconds(214), At = DateTime.UtcNow,
            Cover = cover, Dominant = Images.Dominant(cover),
        };
    }

    private static BitmapSource Cover()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xFF, 0x7A, 0x59), Color.FromRgb(0x6A, 0x2C, 0x91), 60), null, new Rect(0, 0, 256, 256));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0xA3)), null, new Point(128, 120), 58, 58);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xC0, 0x2B, 0x12, 0x4C)), null, new Rect(0, 150, 256, 106));
        }

        return Bitmap(visual, 256, 256, 1);
    }

    private static RenderTargetBitmap Bitmap(Visual visual, double w, double h, double scale)
    {
        var bitmap = new RenderTargetBitmap((int)(w * scale), (int)(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static readonly double[] WaveShape = [0.45, 0.9, 0.65, 1, 0.55, 0.35];

    // Ekran görüntüleri

    private static void IslandShots(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var mode in Enum.GetValues<IslandMode>())
        {
            Save(folder, $"mode-{mode}".ToLowerInvariant(),
                Shot(s => s.Mode = mode, (_, _) => { }),
                Shot(s => s.Mode = mode, (c, _) => { c.Media.Inject(Song()); c.Timer.StartCountdown(TimeSpan.FromMinutes(12)); }),
                Shot(s => s.Mode = mode, (c, _) => c.Show(Volume())),
                Shot(s => s.Mode = mode, (c, w) => { c.Media.Inject(Song()); w.Open(IslandTab.Home); }));
        }

        foreach (var theme in Enum.GetValues<IslandTheme>())
            Save(folder, $"theme-{theme}".ToLowerInvariant(),
                Shot(s => s.Theme = theme, (c, _) => c.Media.Inject(Song())),
                Shot(s => s.Theme = theme, (c, w) => { c.Media.Inject(Song()); w.Open(IslandTab.Home); }));

        Save(folder, "huds",
            Shot(null, (c, _) => c.Show(new Hud(HudKind.Power, "p", Loc.T("Şarj oluyor", "Charging")) { Glyph = "\uE945", Trailing = Loc.Percent(0.84), Tint = IslandController.Green })),
            Shot(null, (c, _) => c.Show(new Hud(HudKind.Device, "b", "Kulaklık") { Subtitle = Loc.T("Bağlandı", "Connected"), Glyph = "\uE702", Level = 0.7, Trailing = Loc.Percent(0.7), Tint = IslandController.Blue })),
            Shot(null, (c, _) => c.Show(new Hud(HudKind.Notification, "n", "Ayşe") { Subtitle = "Toplantıyı yarım saat ileri alabilir miyiz? Yoldayım, biraz gecikeceğim ama sunum hazır.", Trailing = "Mesajlar", Glyph = "\uE8BD" })),
            Shot(null, (c, _) => c.Show(new Hud(HudKind.Track, "t", "Gece Vapuru") { Subtitle = "Örnek Sanatçı", Image = Cover() })),
            Shot(null, (c, _) => c.Show(new Hud(HudKind.Alarm, "a", Loc.T("Süre doldu", "Time's up")) { Subtitle = Loc.T("Zamanlayıcı bitti", "Timer finished"), Glyph = "\uE823", Tint = IslandController.Orange })));

        Save(folder, "tab-home", Shot(null, (c, w) => { c.Media.Inject(Song()); w.Open(IslandTab.Home); }));
        Save(folder, "tab-clock", Shot(null, (_, w) => w.Open(IslandTab.Home)));
        Save(folder, "tab-shelf", Shot(null, (_, w) => w.Open(IslandTab.Shelf)), Shot(null, (c, w) =>
        {
            var files = new[] { "Sunum.pptx", "Bütçe 2027.xlsx", "Fotoğraf.png", "Notlar.txt" }.Select(n => Path.Combine(AppPaths.Root, n)).ToArray();
            foreach (var file in files) File.WriteAllText(file, "örnek");
            c.Shelf.Add(files);
            w.Open(IslandTab.Shelf);
        }));
        Save(folder, "tab-timer", Shot(null, (_, w) => w.Open(IslandTab.Timer)),
            Shot(null, (c, w) => { c.Timer.StartPomodoro(); w.Open(IslandTab.Timer); }));
        Save(folder, "tab-calendar", Shot(null, (c, w) =>
        {
            var today = DateTime.Today;
            c.Calendar.Inject([
                new CalendarEvent("Ekip toplantısı", today.AddHours(10), today.AddHours(11), false, "Çevrim içi"),
                new CalendarEvent("Öğle yemeği", today.AddHours(12.5), today.AddHours(13.5), false, ""),
                new CalendarEvent("Diş hekimi", today.AddDays(3).AddHours(16), today.AddDays(3).AddHours(17), false, ""),
            ]);
            w.Open(IslandTab.Calendar);
        }));
        Save(folder, "tab-system", Shot(null, (c, w) => { c.Power.Apply(true, true, 84); w.Open(IslandTab.System); }));

        Save(folder, "tab-clipboard", Shot(null, (_, w) => w.Open(IslandTab.Clipboard)), Shot(null, (c, w) =>
        {
            FillClipboard(c);
            w.Open(IslandTab.Clipboard);
        }));
        Save(folder, "tab-agent",
            Shot(s => s.AgentEnabled = true, (c, w) => w.Open(IslandTab.Agent)),
            Shot(s => s.AgentEnabled = true, (c, w) => { c.SetTask("Claude", DemoTask()); w.Open(IslandTab.Agent); }),
            Shot(s => s.AgentEnabled = true, (c, w) => { DemoConnection(c); w.Open(IslandTab.Agent); }),
            Shot(s => s.AgentEnabled = true, (c, w) => { DemoConnection(c); c.SetTask("Claude", DemoTask()); w.Open(IslandTab.Agent); }));
        Save(folder, "agent",
            Shot(null, (c, _) => c.SetTask("Claude", DemoTask())),
            Shot(s => s.Mode = IslandMode.Notch, (c, _) => c.SetTask("Claude", DemoTask())),
            Shot(null, (c, _) => { c.Media.Inject(Song()); c.SetTask("Claude", DemoTask()); }),
            Shot(null, (c, _) => c.Show(new Hud(HudKind.Notification, "a", "Testler bitti") { Subtitle = "52 testin hepsi geçti.", Trailing = "Claude", Glyph = "\uE73E", Tint = IslandController.Green })),
            Shot(null, (c, _) => c.Show(new Hud(HudKind.Clip, "clip", Loc.T("Kopyalandı", "Copied")) { Subtitle = "https://example.com/rapor", Glyph = IslandController.ClipGlyph(ClipKind.Link) })));
        Save(folder, "question",
            Shot(null, (c, _) => Ask(c, "Testler geçti. Değişiklikleri gönderelim mi?", "main dalına 3 commit gönderilecek.")),
            Shot(s => s.Mode = IslandMode.Notch, (c, _) => Ask(c, "Hangi sürümü hazırlayayım?", "", "Küçük", "Büyük", "Vazgeç")));
        Save(folder, "question-limits",
            Shot(s => s.Roundness = 1.6, (c, _) => Ask(c, string.Join(" ", Enumerable.Repeat("En uzun soru", 15)), string.Join(" ", Enumerable.Repeat("uzun açıklama", 21)), "Yirmi dört harfli seçenek", "Hayır")),
            Shot(s => s.Theme = IslandTheme.Light, (c, _) => Ask(c, "Devam edeyim mi?", "")));
        Save(folder, "notch-width", Shot(s => (s.Mode, s.NotchExtra) = (IslandMode.Notch, 0), (_, _) => { }),
            Shot(s => s.Mode = IslandMode.Notch, (_, _) => { }), Shot(s => (s.Mode, s.NotchExtra) = (IslandMode.Notch, 100), (c, _) => c.Media.Inject(Song())),
            Shot(s => (s.Mode, s.NotchExtra, s.Roundness) = (IslandMode.Notch, 100, 1.6), (c, _) => c.Show(new Hud(HudKind.Notification, "n", "En geniş bildirim") { Subtitle = "Pencereye sığmalı", Trailing = "Deneme", Glyph = "\uE8BD" })));

    }

    private static void IconShots(string folder)
    {
        const int size = 42, columns = 14, cell = size + 8, zoom = 3;
        Directory.CreateDirectory(folder);
        var catalog = new AppCatalog();
        catalog.Refresh();
        void Wait(Func<bool> done)
        {
            for (var until = Environment.TickCount64 + 20000; !done() && Environment.TickCount64 < until; Thread.Sleep(20)) Settle(null);
        }

        Wait(() => catalog.Apps.Count > 0);
        var icons = new ImageSource?[catalog.Apps.Count];
        var left = icons.Length;
        for (var i = 0; i < icons.Length; i++)
        {
            var at = i;
            IconService.Load(catalog.Apps[i].Icon, image => { icons[at] = image; left--; });
        }

        Wait(() => left == 0);
        var (w, h) = (columns * cell, (icons.Length + columns - 1) / columns * cell);
        var sheet = new DrawingVisual();
        using (var dc = sheet.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x50, 0x40, 0x70), Color.FromRgb(0xD8, 0xD8, 0xE0), 0), null, new Rect(0, 0, w, h));
            for (var i = 0; i < icons.Length; i++)
                if (icons[i] is BitmapSource icon) dc.DrawImage(IconService.Sharp(icon, size), new Rect(i % columns * cell + 4, i / columns * cell + 4, size, size));
        }

        var big = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(big, BitmapScalingMode.NearestNeighbor);
        using (var dc = big.RenderOpen()) dc.DrawImage(Bitmap(sheet, w, h, 1), new Rect(0, 0, w * zoom, h * zoom));
        Save(folder, "icons", Bitmap(big, w * zoom, h * zoom, 1));
    }

    private static void MacShots(string folder)
    {
        foreach (var dark in new[] { true, false })
        {
            MacStyle.ForceDark = dark;
            Save(folder, dark ? "mac-dark" : "mac-light", MacShot(dark));
        }

        Save(folder, "bar", [.. new[] { true, false }.SelectMany(dark => new Action<Settings>[]
        {
            s => { },
            s => s.Bar.Use(BarStyle.Glass),
            s => s.Bar.Use(BarStyle.Black),
            s => { s.Bar.Use(BarStyle.Island); s.Theme = IslandTheme.Graphite; },
            s => { s.Bar.Use(BarStyle.Island); s.Theme = IslandTheme.Light; },
            s => { s.Bar.Tint = 0.5; s.Bar.Line = true; s.Bar.InkShadow = true; s.Bar.Scale = 1.25; s.MenuBarHeight = 40; s.NotchOffset = 0; },
            s => (s.Bar.Tone, s.Bar.Tint) = (BarTone.Light, 0.15),
            s => (s.Bar.Tone, s.Bar.Tint) = (BarTone.Accent, 0.6),
            s => { (s.MenuBarHeight, s.NotchOffset, s.NotchFlare, s.Opacity) = (28, 6, 0, 0.4); (s.Bar.Menus, s.Bar.Search, s.Bar.Weekday, s.Bar.Seconds, s.Bar.Scale) = (false, false, false, true, 0.85); },
        }.Select(change => BarShot(dark, change)))]);

        foreach (var dark in new[] { true, false })
        {
            MacStyle.ForceDark = dark;
            Save(folder, dark ? "search-dark" : "search-light", SearchShot("da", @"C:\Ornek\Dava dosyası.docx", @"C:\Ornek\Danışman listesi.xlsx"), SearchShot("(1.250,5 + 200) * %20"));
        }

        foreach (var dark in new[] { true, false })
        {
            MacStyle.ForceDark = dark;
            Save(folder, dark ? "widgets-dark" : "widgets-light", WidgetShot());
        }

        MacStyle.ForceDark = true;
        Save(folder, "launchpad", LaunchpadShot(1440, 810, ""), LaunchpadShot(1024, 640, "ha"));
        MacStyle.ForceDark = null;
        for (var i = 0; i < 8; i++) SettingsShot(folder, i);
        SetupShot(folder, "setup-full", MacSetup.Full);
        SetupShot(folder, "setup-custom", new MacSetup(true, false, false, true, false));
        SetupShot(folder, "setup-island", MacSetup.IslandOnly);
    }

    // macOS görünümü

    private static readonly MonitorInfo DemoMonitor = new(-1, 0, 0, 1440, 810, true, 1);

    /// <summary>Üst bar ve çentik, farklı ayarlarla.</summary>
    private static BitmapSource BarShot(bool dark, Action<Settings> change)
    {
        var controller = Demo(s =>
        {
            s.SetMenuBar(true);
            change(s);
        });
        controller.Power.Apply(true, false, 84);
        controller.Media.Inject(Song());
        var shell = controller.Mac;
        shell.Network.Inject(NetworkKind.Wifi, "Ev", 3);
        shell.ActiveApp.Inject(new AppInfo("explorer", Loc.T("Dosya Gezgini", "File Explorer"), @"C:\Windows\explorer.exe", false), 0);
        Brush wall = dark
            ? new LinearGradientBrush(Color.FromRgb(0x1B, 0x2A, 0x6B), Color.FromRgb(0xB0, 0x4A, 0x9A), 35)
            : new LinearGradientBrush(Color.FromRgb(0xCF, 0xE6, 0xFF), Color.FromRgb(0xFF, 0xD9, 0xC4), 35);
        var bar = new MenuBarWindow(shell, DemoMonitor);
        bar.Wall(Backdrop.FromBrush(DemoMonitor, wall));
        (bar.Root.Width, bar.Root.Height) = (DemoMonitor.Width, controller.Settings.MenuBarHeight);
        Settle(bar.Root);
        var island = controller.StartPreview();
        controller.Refresh();
        Settle(island.Root);
        island.FinishTransitions();
        bar.Avoid(island.Span);
        Settle(island.Root);
        const int height = 58;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, DemoMonitor.Width, height)));
            dc.DrawRectangle(wall, null, new Rect(0, 0, DemoMonitor.Width, DemoMonitor.Height));
            dc.DrawImage(Bitmap(bar.Root, bar.Root.Width, bar.Root.Height, ShotScale), new Rect(0, 0, bar.Root.Width, bar.Root.Height));
            dc.DrawImage(Bitmap(island.Root, island.Root.Width, island.Root.Height, ShotScale), new Rect((DemoMonitor.Width - island.Root.Width) / 2, 0, island.Root.Width, island.Root.Height));
        }

        controller.Dispose();
        return Bitmap(visual, DemoMonitor.Width, height, ShotScale);
    }

    private static BitmapSource MacShot(bool dark)
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var controller = Demo(s =>
        {
            s.SetMenuBar(true);
            s.DockPins = [.. new[] { "notepad.exe", "mspaint.exe", "calc.exe", "cmd.exe", "taskmgr.exe", "control.exe", "perfmon.exe", "charmap.exe" }
                .Select(n => Path.Combine(system, n)).Where(File.Exists).Select(p => new DockPin { Key = p, Target = p, Name = AppInfo.NameOf(p) })];
        });
        controller.Power.Apply(true, false, 84);
        controller.Audio.Inject(0.6);
        controller.Brightness.Inject(0.75);
        var shell = controller.Mac;
        shell.Network.Inject(NetworkKind.Wifi, "Ev", 3);
        shell.Radios.Inject(true, true);
        controller.Media.Inject(Song());
        shell.ActiveApp.Inject(new AppInfo("explorer", Loc.T("Dosya Gezgini", "File Explorer"), @"C:\Windows\explorer.exe", false), 0);
        Brush wall = dark
            ? new LinearGradientBrush(Color.FromRgb(0x1B, 0x2A, 0x6B), Color.FromRgb(0xB0, 0x4A, 0x9A), 35)
            : new LinearGradientBrush(Color.FromRgb(0xCF, 0xE6, 0xFF), Color.FromRgb(0xFF, 0xD9, 0xC4), 35);
        var backdrop = Backdrop.FromBrush(DemoMonitor, wall);

        var bar = new MenuBarWindow(shell, DemoMonitor);
        bar.Wall(backdrop);
        (bar.Root.Width, bar.Root.Height) = (DemoMonitor.Width, controller.Settings.MenuBarHeight);
        Settle(bar.Root);

        var island = controller.StartPreview();
        controller.Refresh();
        Settle(island.Root);
        island.FinishTransitions();
        Settle(island.Root);

        var dock = new DockWindow(shell, DemoMonitor);
        dock.View.Density = ShotScale;
        var (dockX, dockY) = ((DemoMonitor.Width - dock.View.Width) / 2, DemoMonitor.Height - dock.View.Height);
        dock.View.Glass = area => backdrop.Brush(new Rect(area.X + dockX, area.Y + dockY, area.Width, area.Height));
        dock.Wall(backdrop);
        (dock.Root.Width, dock.Root.Height) = (dock.View.Width, dock.View.Height);
        dock.Apply([(new AppInfo(@"C:\Windows\explorer.exe", "", @"C:\Windows\explorer.exe", false), [1]), (new AppInfo(Path.Combine(system, "notepad.exe"), "", "", false), [2])]);
        for (var i = 0; i < 20 && dock.View.Items.Any(x => x.Icon is null && x.Kind != DockKind.Line); i++) Settle(dock.Root);
        Settle(dock.Root);
        dock.Snap(-120);
        Settle(dock.Root);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(wall, null, new Rect(0, 0, DemoMonitor.Width, DemoMonitor.Height));
            Draw(dc, bar.Root, 0, 0);
            Draw(dc, island.Root, (DemoMonitor.Width - island.Root.Width) / 2, 0);
            Draw(dc, dock.Root, dockX, dockY);
            Popup(dc, new MacMenu(shell.Popups, shell.Menus.System()), 8, controller.Settings.MenuBarHeight);
            Popup(dc, new ControlCenter(shell), 1440 - 352, controller.Settings.MenuBarHeight + 6, 18);
        }

        var shot = Bitmap(visual, DemoMonitor.Width, DemoMonitor.Height, ShotScale);
        controller.Dispose();
        return shot;

        void Popup(DrawingContext dc, FrameworkElement content, double x, double y, double radius = 10)
        {
            var popup = new MacPopup(content, DemoMonitor, backdrop, dark, radius);
            popup.Layout(_ => new Point(x, y));
            (popup.Root.Width, popup.Root.Height) = (popup.Width, popup.Height);
            Settle(popup.Root);
            Draw(dc, popup.Root, x - MacPopup.Shadow, y - MacPopup.Shadow);
        }

        static void Draw(DrawingContext dc, FrameworkElement root, double x, double y) =>
            dc.DrawImage(Bitmap(root, root.Width, root.Height, ShotScale), new Rect(x, y, root.Width, root.Height));
    }

    private static BitmapSource SearchShot(string query, params string[] files)
    {
        var controller = Demo();
        var shell = controller.Mac;
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        shell.Apps.Inject(new[] { ("notepad.exe", "Not Defteri"), ("calc.exe", "Hesap Makinesi"), ("dfrgui.exe", "Disk Birleştirme"), ("mstsc.exe", "Uzak Masaüstü"), ("charmap.exe", "Dağıtım Haritası") }
            .Select(a => new AppEntry(Path.Combine(system, a.Item1), a.Item2, Path.Combine(system, a.Item1))));
        var monitor = new MonitorInfo(-1, 0, 0, 760, 560, true, 1);
        Brush wall = MacStyle.IsDark
            ? new LinearGradientBrush(Color.FromRgb(0x1B, 0x2A, 0x6B), Color.FromRgb(0xB0, 0x4A, 0x9A), 35)
            : new LinearGradientBrush(Color.FromRgb(0xCF, 0xE6, 0xFF), Color.FromRgb(0xFF, 0xD9, 0xC4), 35);
        var window = new SpotlightWindow(shell, monitor, Backdrop.FromBrush(monitor, wall));
        window.Type(query, files);
        var root = (FrameworkElement)window.Content;
        (root.Width, root.Height) = (760, 560);
        for (var i = 0; i < 12; i++) Settle(root);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(wall, null, new Rect(0, 0, 760, 560));
            dc.DrawImage(Bitmap(root, 760, 560, ShotScale), new Rect(0, 0, 760, 560));
        }

        controller.Dispose();
        return Bitmap(visual, 760, 560, ShotScale);
    }

    private static BitmapSource WidgetShot()
    {
        var controller = Demo();
        var shell = controller.Mac;
        controller.Power.Apply(true, false, 84);
        controller.Media.Inject(Song());
        var today = DateTime.Today;
        controller.Calendar.Inject([
            new CalendarEvent("Ekip toplantısı", DateTime.Now.AddHours(1), DateTime.Now.AddHours(2), false, ""),
            new CalendarEvent("Öğle yemeği", today.AddDays(1).AddHours(12.5), today.AddDays(1).AddHours(13.5), false, ""),
            new CalendarEvent("Diş hekimi", today.AddDays(3).AddHours(16), today.AddDays(3).AddHours(17), false, ""),
            new CalendarEvent("Tatil", today.AddDays(5), today.AddDays(6), true, ""),
        ]);
        var skies = new[] { Sky.Clear, Sky.Partly, Sky.Rain, Sky.Snow, Sky.Storm, Sky.Fog };
        shell.Weather.Inject("Ankara", new WeatherReport(18.4, Sky.Partly, true, 21, 9, [.. skies.Select((sky, i) => new WeatherHour(today.AddHours(14 + i), 18 - i, sky, i != 1))]));
        var widgets = new DesktopWidget[]
        {
            new() { Kind = WidgetKind.Clock }, new() { Kind = WidgetKind.Month, Column = 1 }, new() { Kind = WidgetKind.Battery, Column = 2 }, new() { Kind = WidgetKind.Weather, Column = 3 },
            new() { Kind = WidgetKind.Media, Size = WidgetSize.Medium, Row = 1 }, new() { Kind = WidgetKind.System, Size = WidgetSize.Medium, Row = 2 },
            new() { Kind = WidgetKind.Agenda, Size = WidgetSize.Medium, Row = 1, Column = 2 }, new() { Kind = WidgetKind.Weather, Size = WidgetSize.Medium, Row = 2, Column = 2 },
            new() { Kind = WidgetKind.Month, Size = WidgetSize.Large, Row = 0, Column = 4 }, new() { Kind = WidgetKind.Photo, Size = WidgetSize.Small, Row = 2, Column = 4 }, new() { Kind = WidgetKind.Agenda, Size = WidgetSize.Large, Row = 0, Column = 6 },
        };
        const int width = 1410, height = 570;
        var monitor = new MonitorInfo(-1, 0, 0, width, height, true, 1);
        var wall = MacStyle.IsDark ? new LinearGradientBrush(Color.FromRgb(0x1B, 0x2A, 0x6B), Color.FromRgb(0xB0, 0x4A, 0x9A), 35) : new LinearGradientBrush(Color.FromRgb(0xCF, 0xE6, 0xFF), Color.FromRgb(0xFF, 0xD9, 0xC4), 35);
        var backdrop = Backdrop.FromBrush(monitor, wall);
        var grid = new WidgetGrid(width, height);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(wall, null, new Rect(0, 0, width, height));
            foreach (var widget in widgets)
            {
                var bounds = grid.Bounds(WidgetGrid.Of(widget));
                var window = new WidgetWindow(shell.Widgets, widget, 1);
                (window.View as SystemWidget)?.Inject(0.23, 0.61, 0.78);
                window.Glass(backdrop.Brush(bounds));
                bounds.Inflate(WidgetWindow.Edge, WidgetWindow.Edge);
                (window.Root.Width, window.Root.Height) = (bounds.Width, bounds.Height);
                Settle(window.Root);
                dc.DrawImage(Bitmap(window.Root, bounds.Width, bounds.Height, ShotScale), bounds);
            }
        }

        controller.Dispose();
        return Bitmap(visual, width, height, ShotScale);
    }

    private static BitmapSource LaunchpadShot(int width, int height, string query)
    {
        var controller = Demo();
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var icons = new[] { "notepad.exe", "calc.exe", "mspaint.exe", "cmd.exe", "taskmgr.exe", "charmap.exe", "perfmon.exe", "mstsc.exe" };
        var names = new[] { "Ayarlar", "Dağıtım Haritası", "Fotoğraflar", "Hava Durumu", "Hesap Makinesi", "Microsoft Office Araçları", "Müzik", "Not Defteri", "Posta", "Takvim", "Terminal" };
        controller.Mac.Apps.Inject(Enumerable.Range(0, 48).Select(i => new AppEntry(Path.Combine(system, icons[i % icons.Length]) + (i < icons.Length ? "" : "?" + i), names[i % names.Length], "")
            { Icon = Path.Combine(system, icons[i % icons.Length]) }));
        var monitor = new MonitorInfo(-1, 0, 0, width, height, true, 1);
        var window = new LaunchpadWindow(controller.Mac, monitor, Backdrop.FromBrush(monitor, new LinearGradientBrush(Color.FromRgb(0x1B, 0x2A, 0x6B), Color.FromRgb(0xB0, 0x4A, 0x9A), 35)), 76);
        window.Type(query);
        var root = (FrameworkElement)window.Content;
        window.Content = null;
        root.Resources = MacStyle.Resources(true);
        (root.Width, root.Height) = (width, height);
        for (var i = 0; i < 20; i++) Settle(root);
        controller.Dispose();
        return Bitmap(root, width, height, ShotScale);
    }

    /// <param name="only">Verilirse yalnızca adı bunlarla başlayan adımlar çalışır ki ekran gereksiz yere meşgul edilmesin.</param>
    private static void Mac(App app, int seconds, string folder, string[] only)
    {
        Directory.CreateDirectory(folder);
        var controller = Demo(s =>
        {
            s.SetMenuBar(true);
            s.MacDock = true;
        });
        controller.Start();
        var steps = new List<(string Name, Action Run)> { ("bar", () => { }) };
        for (var i = 0; i < 6; i++)
        {
            var index = i;
            steps.Add(("menu-" + i, () => controller.Mac.Bars[0].PressAt(index)));
        }

        // Tuşlar gerçekten gönderilir: menü açıkken öndeki uygulamaya değil menüye gitmeli.
        steps.Add(("down", () => Press(0x28, 0x28)));
        steps.Add(("escape", () => Press(0x1B)));
        steps.Add(("closed", () => { if (controller.Mac.Popups.IsOpen) Log.Error("Esc menüyü kapatmadı"); }));
        var dock = controller.Mac.Dock!;
        steps.Add(("controls", () => controller.Mac.Bars[0].PressControls()));
        steps.Add(("controls-ready", () =>
        {
            // Aynı durumu yeniden yazmak bağlantıyı kesmeden Windows'un izin verip vermediğini gösterir.
            var radios = controller.Mac.Radios;
            Log.Info($"Alıcılar: Wi-Fi {radios.Wifi}, Bluetooth {radios.Bluetooth}");
            if (radios.Wifi is { } wifi) radios.SetWifi(wifi);
            if (radios.Bluetooth is { } bluetooth) radios.SetBluetooth(bluetooth);
        }));
        steps.Add(("controls-closed", controller.Mac.Popups.Close));
        steps.Add(("search", controller.Mac.OpenSearch));
        steps.Add(("search-typed", () => (controller.Mac.Overlay as SpotlightWindow)?.Type("not")));
        steps.Add(("search-wait", () => { }));
        steps.Add(("search-files", () => Log.Info($"Arama: {(controller.Mac.Overlay as SpotlightWindow)?.Count} satır, {controller.Mac.Apps.Apps.Count} uygulama, odak {controller.Mac.Overlay?.IsActive}")));
        steps.Add(("island", () => controller.OpenTab(IslandTab.Home)));
        steps.Add(("island-open", () => { if (controller.Mac.Overlay is not null) Log.Error("Ada açılınca arama kapanmadı"); }));
        steps.Add(("island-popup", () => controller.Mac.Bars[0].PressControls()));
        steps.Add(("island-closed", () => { if (controller.Windows.Any(w => w.IsExpanded)) Log.Error("Menü açılınca ada kapanmadı"); controller.Mac.Popups.Close(); }));
        void DockTheme(bool? dark)
        {
            // Windows teması değişmez, yalnızca bizim pencereler öyleymiş gibi davranır.
            MacStyle.ForceDark = dark;
            controller.Mac.RefreshWall();
        }

        steps.Add(("dock-theme-light", () => DockTheme(false)));
        steps.Add(("dock-theme-light-wait", () => { }));
        steps.Add(("dock-theme-dark", () => DockTheme(true)));
        for (var i = 0; i < 6; i++) steps.Add(("dock-theme-dark-wait", () => { }));
        steps.Add(("dock-theme-back", () =>
        {
            if (dock.View.Items.Any(i => i.Kind != DockKind.Line && i.Icon is null)) Log.Error("Tema değişince simge kayboldu");
            else Log.Info("Tema değişince simgeler yerinde");
            DockTheme(null);
        }));
        steps.Add(("dock-edge", () =>
        {
            dock.Leave();
            var (plate, y) = (dock.View.Plate, dock.View.Plate.Top + dock.View.PlateHeight / 2);
            foreach (var (name, x, top, over) in new[]
                     {
                         ("sağ gölge", plate.Right + 7, y, false), ("sol gölge", plate.Left - 7, y, false), ("üst gölge", plate.Left + plate.Width / 2, plate.Top - 7, false),
                         ("sağ kenar", plate.Right - 2, y, true), ("sağ kenardan gölgeye", plate.Right + 7, y, false), ("sol kenar", plate.Left + 2, y, true),
                     })
                if (dock.Touch(new Point(x, top)) != over) Log.Error($"Dock kenarı: {name}");
            dock.Leave();
            Log.Info("Dock kenarları denendi");
        }));
        steps.Add(("dock", () => dock.Point(3)));
        steps.Add(("dock-hover", () => dock.OpenMenuAt(3)));
        steps.Add(("dock-menu", () => { controller.Mac.Popups.Close(); dock.Leave(); }));
        steps.Add(("dock-hide", () => controller.Store.Update(s => s.DockAutoHide = true)));
        steps.Add(("dock-wait", () => { }));
        steps.Add(("dock-check", () =>
        {
            Native.GetCursorPos(out var p);
            var near = dock.View.PointFromScreen(new Point(p.X, p.Y));
            Log.Info($"Gizli Dock: kayma {dock.View.Slide:0}, yükseklik {dock.View.PlateHeight:0}, imleç {near.X:0};{near.Y:0}, pencere {dock.View.ActualWidth:0}x{dock.View.ActualHeight:0}");
        }));
        steps.Add(("dock-hidden", () => controller.Store.Update(s => s.DockAutoHide = false)));
        steps.Add(("dock-back", () => { }));
        steps.Add(("launchpad-open", () => controller.Mac.OpenLaunchpad(dock.Monitor)));
        steps.Add(("launchpad-wait", () => { }));
        steps.Add(("launchpad-ready", () =>
        {
            if (controller.Mac.Overlay is not LaunchpadWindow pad) Log.Info("Uygulama ekranı açık değil (kullanıcı kapatmış olabilir)");
            else
            {
                Log.Info($"Uygulama ekranı: {pad.Count} uygulama, {pad.PageCount} sayfa, odak {pad.IsActive}");
                pad.OpenMenuAt(0);
            }
        }));
        steps.Add(("launchpad-menu", () =>
        {
            if (controller.Mac.Popups.IsOpen && controller.Mac.Overlay is null) Log.Error("Menü uygulama ekranını kapattı");
            controller.Mac.Popups.Close();
            (controller.Mac.Overlay as LaunchpadWindow)?.Type("not");
        }));
        steps.Add(("launchpad-search", controller.Mac.OpenSearch));
        steps.Add(("launchpad-to-search", () =>
        {
            Log.Info($"Uygulama ekranından aramaya: {controller.Mac.Overlay?.GetType().Name ?? "kapalı"}, odak {controller.Mac.Overlay?.IsActive}");
            if (controller.Mac.Overlay is LaunchpadWindow) Log.Error("Arama açılınca uygulama ekranı kapanmadı");
            controller.Mac.CloseSurfaces();
        }));
        steps.Add(("launchpad-closed", () => { if (controller.Mac.Bars.Any(b => b.Visibility != Visibility.Visible) && controller.FullscreenMonitor == 0) Log.Error("Menü çubuğu geri gelmedi"); }));
        steps.Add(("widgets-on", () => controller.Store.Update(s => (s.MacWidgets, s.WeatherCity) = (true, "Berlin"))));
        steps.Add(("widgets-gallery", controller.Mac.OpenWidgets));
        steps.Add(("widgets-add", () => controller.Mac.Widgets.Add(WidgetKind.Weather, WidgetSize.Medium)));
        steps.Add(("widgets-wait", () => { }));
        steps.Add(("widgets-wait2", () => { }));
        steps.Add(("widgets-size", () => controller.Store.Update(s => s.Widgets![1].Size = WidgetSize.Large)));
        steps.Add(("widgets-sized", () =>
        {
            Log.Info($"Widget: {controller.Mac.Widgets.Windows.Count} pencere, galeri {controller.Mac.Overlay?.GetType().Name ?? "kapalı"}, hava {controller.Mac.Weather.City} {controller.Mac.Weather.Report?.Temperature} {controller.Mac.Weather.Error}");
            controller.Mac.CloseSurfaces();
        }));
        steps.Add(("widgets-below", () =>
        {
            if (controller.Mac.Widgets.Windows.Any(w => w.Raised)) Log.Error("Galeri kapanınca widget'lar alta inmedi");
            if (controller.Mac.Widgets.Windows.Any(w => Desktop.IsBehindDesktop(w.Handle))) Log.Error("Widget masaüstünün arkasında kaldı");
            Desktop.Send(0x5B, 'D');
        }));
        foreach (var i in new[] { 1, 2, 3 }) steps.Add(("widgets-desktop" + i, () => { }));
        steps.Add(("widgets-restore", () =>
        {
            Log.Info($"Masaüstü gösterilirken öne çıkan: {controller.Mac.Widgets.Windows.Count(w => w.Raised)}, arkada kalan: {controller.Mac.Widgets.Windows.Count(w => Desktop.IsBehindDesktop(w.Handle))}, öndeki: {Native.ClassName(Native.GetForegroundWindow())}");
            Desktop.Send(0x5B, 'D');
        }));
        foreach (var i in new[] { 1, 2, 3 }) steps.Add(("widgets-back" + i, () => { }));
        steps.Add(("widgets-off", () =>
        {
            Log.Info($"Geri dönünce önde kalan: {controller.Mac.Widgets.Windows.Count(w => w.Raised)}");
            controller.Store.Update(s => s.MacWidgets = false);
            if (controller.Mac.Widgets.IsActive) Log.Error("Widget'lar kapanmadı");
        }));
        steps.Add(("bar-clear", () => controller.Store.Update(s => s.Bar.Use(BarStyle.Clear))));
        steps.Add(("bar-glass", () => controller.Store.Update(s => s.Bar.Use(BarStyle.Glass))));
        steps.Add(("bar-black", () => controller.Store.Update(s => s.Bar.Use(BarStyle.Black))));
        steps.Add(("bar-items", () => controller.Store.Update(s =>
        {
            s.Bar.Use(BarStyle.Clear);
            (s.Bar.Seconds, s.Bar.Menus, s.Bar.Scale, s.MenuBarHeight, s.NotchOffset) = (true, false, 1.2, 38, 0);
        })));
        steps.Add(("bar-hit", () =>
        {
            // Saydam zemine tıklama alttaki pencereye geçmemeli.
            var b = controller.Mac.Bars[0];
            if (Native.WindowAt(b.Area.Left + (b.Area.Right - b.Area.Left) * 3 / 10, b.Area.Top + 3) != b.Handle) Log.Error("Saydam bar tıklamayı geçiriyor");
            else Log.Info("Saydam bar tıklamayı alıyor");
            controller.Store.Update(s => s.ResetBar());
        }));
        steps.Add(("bar-reset", () => { }));
        // Menüden ve köşeden ikişer kez: pencereler iner, sonra geri gelir.
        void Front(string when) => Log.Info($"{when}: masaüstü önde {Desktop.IsDesktop(Native.GetForegroundWindow())}, {Native.ClassName(Native.GetForegroundWindow())}");
        var corner = Native.Monitors().First(m => m.Primary);
        steps.Add(("desktop-widgets", () => controller.Store.Update(s => s.MacWidgets = true)));
        steps.Add(("desktop-before", () => { Front("Önce"); controller.Mac.ToggleDesktop(); }));
        steps.Add(("desktop-wait1", () => Log.Info($"Yarım saniye sonra öndeki widget: {controller.Mac.Widgets.Windows.Count(w => w.Raised)} / {controller.Mac.Widgets.Windows.Count}")));
        steps.Add(("desktop-shown", () => { Front("Komuttan sonra"); controller.Mac.ToggleDesktop(); }));
        steps.Add(("desktop-wait2", () => { }));
        steps.Add(("desktop-corner", () =>
        {
            Front("Komutla dönünce");
            controller.Store.Update(s => s.DesktopCorner = true);
            controller.Mac.Corner.Inject((corner.X + corner.Width - 1, corner.Y + corner.Height - 1));
        }));
        steps.Add(("desktop-wait3", () => { }));
        steps.Add(("desktop-wait4", () => { }));
        steps.Add(("desktop-away", () => { Front("Köşeden sonra"); controller.Mac.Corner.Inject((corner.X + 400, corner.Y + 400)); }));
        steps.Add(("desktop-again", () => controller.Mac.Corner.Inject((corner.X + corner.Width - 1, corner.Y + corner.Height - 1))));
        steps.Add(("desktop-wait5", () => { }));
        steps.Add(("desktop-wait6", () => { }));
        steps.Add(("desktop-end", () => { Front("Köşeyle dönünce"); controller.Store.Update(s => (s.DesktopCorner, s.MacWidgets) = (false, false)); }));
        SetupWindow? setup = null;
        steps.Add(("setup-open", () =>
        {
            setup = new SetupWindow(controller) { ShowActivated = false };
            setup.Show();
        }));
        steps.Add(("setup-full", () =>
        {
            setup!.Finish(); // "Kur" düğmesinin yaptığı iş.
            if (MacSetup.From(controller.Settings) != MacSetup.Full) Log.Error("Kurulum seçimleri uygulanmadı");
        }));
        steps.Add(("setup-all", () => { }));
        steps.Add(("setup-off", () =>
        {
            if (!controller.Mac.Widgets.IsActive || !controller.Mac.IsActive) Log.Error("Tam kurulum bütün parçaları açmadı");
            controller.Store.Update(MacSetup.IslandOnly.ApplyTo);
            if (controller.Mac.Widgets.IsActive || controller.Mac.IsActive) Log.Error("Kapatınca macOS parçaları kaldı");
        }));
        if (only.Length > 0) steps.RemoveAll(s => !only.Any(s.Name.StartsWith));
        // Kullanıcı araya girip menüyü kapattıysa tuş başka uygulamaya gitmesin.
        void Press(params ushort[] keys)
        {
            foreach (var key in keys) if (controller.Mac.Popups.IsOpen) Desktop.Send(key);
        }

        var step = 0;
        var screen = controller.Mac.Bars[0].Monitor;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        timer.Tick += (_, _) => Safe.Run("macOS denemesi", () =>
        {
            timer.Interval = TimeSpan.FromMilliseconds(450);
            if (step > 0) ScreenShot(steps[step - 1].Name.StartsWith("dock") || steps[step - 1].Name.StartsWith("launchpad") ? dock.Monitor : screen, Path.Combine(folder, $"{step:00}-{steps[step - 1].Name}.png"));
            if (step < steps.Count)
            {
                steps[step++].Run();
                return;
            }

            timer.Stop();
            var end = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            end.Tick += (_, _) =>
            {
                end.Stop();
                controller.Dispose();
                if (File.Exists(AppPaths.LogFile)) File.Copy(AppPaths.LogFile, Path.Combine(folder, "log.txt"), true);
                Cleanup();
                app.Shutdown();
            };
            end.Start();
        });
        timer.Start();
    }

    private static void ScreenShot(MonitorInfo m, string file)
    {
        using var bitmap = new System.Drawing.Bitmap(m.Width, m.Height);
        using (var g = System.Drawing.Graphics.FromImage(bitmap)) g.CopyFromScreen(m.X, m.Y, 0, 0, bitmap.Size);
        bitmap.Save(file, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static AgentTask DemoTask() => new("Claude", "Testler çalışıyor", "34 / 52 test", 0.65, DateTime.UtcNow);

    private static AgentQuestion Ask(IslandController c, string text, string detail, params string[] options)
    {
        var question = new AgentQuestion("Claude", text, detail, options.Length > 0 ? options : [Loc.T("Evet", "Yes"), Loc.T("Hayır", "No")], DateTime.UtcNow.AddSeconds(50));
        Safe.Forget("Örnek soru", () => c.AskAsync(question, CancellationToken.None));
        return question;
    }

    private static void FillClipboard(IslandController c)
    {
        var at = DateTime.Today.AddHours(14);
        var image = ClipboardService.ImageEntry(ClipboardService.Encode(Cover()))!;
        var pinned = ClipHistory.FromText("Merhaba, teklif ektedir. İyi çalışmalar.")!;
        pinned.Pinned = true;
        foreach (var entry in new[] { pinned, image, ClipHistory.FromText("#FF7A59")!, new ClipEntry(ClipKind.Files, @"C:\Belgeler\Sunum.pptx"), ClipHistory.FromText("https://example.com/rapor")!, ClipHistory.FromText("dotnet test -c Release")! })
            c.Clipboard.Inject(entry, at = at.AddMinutes(3));
    }

    private static void DemoConnection(IslandController c) => c.Connections.Inject(new ConnectionState(new McpConnection { Name = "Panelim", WatchTool = "panel_overview" })
    {
        Tools = [new("panel_overview", "Genel bakış", "", true, false), new("list_tasks", "Görevler", "", true, false), new("list_orders", "Siparişler", "", true, false)],
        Tool = "panel_overview",
        Lines = McpText.Lines("""{"onayBekleyen":3,"açıkGörev":12,"sayfalar":[{"ad":"Müşteriler","kayit":48},{"ad":"Projeler","kayit":17},{"ad":"Siparişler","kayit":203}]}"""),
    });

    private static Hud Volume() => new(HudKind.Level, "volume", "Ses") { Glyph = "\uE994", Level = 0.6, Trailing = Loc.Percent(0.6) };

    private static RenderTargetBitmap Shot(Action<Settings>? settings, Action<IslandController, IslandWindow> setup)
    {
        var controller = Demo(settings);
        controller.Power.Apply(true, false, 84);
        controller.Audio.Inject(0.6);
        controller.Brightness.Inject(0.75);
        var window = controller.StartPreview();
        setup(controller, window);
        controller.Refresh();
        controller.EmitWave(WaveShape);
        Settle(window.Root);
        window.FinishTransitions();
        Settle(window.Root);

        var bounds = window.ShapeBounds;
        var height = Math.Max(70, bounds.Bottom + 26);
        const double width = 620;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x4F, 0x74, 0xE8), Color.FromRgb(0xB5, 0x62, 0xCF), 25), null, new Rect(0, 0, width, height));
            var x = (width - window.Root.Width) / 2;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
            dc.DrawImage(Bitmap(window.Root, window.Root.Width, window.Root.Height, ShotScale), new Rect(x, 0, window.Root.Width, window.Root.Height));
            dc.Pop();
        }

        var shot = Bitmap(visual, width, height, ShotScale);
        controller.Dispose();
        return shot;
    }

    private static void SettingsShot(string folder, int section)
    {
        var controller = Demo();
        var connection = new McpConnection { Name = "Panelim", AddressSecret = Secret.Protect("https://example.com/mcp") };
        controller.Settings.Connections.Add(connection);
        controller.Connections.Inject(new ConnectionState(connection) { CalendarTool = new("list_events", "Takvim", "", true, false, []) });
        WindowShot(folder, $"settings-{section}", controller, new SettingsWindow(controller, section) { Height = 900 });
    }

    private static void SetupShot(string folder, string name, MacSetup setup)
    {
        var controller = Demo();
        var window = new SetupWindow(controller);
        window.Choose(setup);
        WindowShot(folder, name, controller, window);
    }

    private static void WindowShot(string folder, string name, IslandController controller, Window window)
    {
        (window.ShowActivated, window.ShowInTaskbar, window.WindowStartupLocation, window.Left, window.Top) = (false, false, WindowStartupLocation.Manual, -20000, -20000);
        window.Show();
        var content = (FrameworkElement)window.Content;
        for (var i = 0; i < 3; i++) Settle(null);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var box = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
            dc.DrawRectangle(window.Background, null, box);
            dc.DrawImage(Bitmap(content, box.Width, box.Height, 1.5), box);
        }

        Write(folder, name, Bitmap(visual, content.ActualWidth, content.ActualHeight, 1.5));
        window.Close();
        controller.Dispose();
    }

    /// <summary>Yerleşimi ve bekleyen arayüz işlerini tamamlar.</summary>
    private static void Settle(FrameworkElement? root)
    {
        for (var i = 0; i < 3; i++)
        {
            if (root is not null)
            {
                root.Measure(new Size(root.Width, root.Height));
                root.Arrange(new Rect(0, 0, root.Width, root.Height));
                root.UpdateLayout();
            }

            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(40) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }

    private static void Save(string folder, string name, params BitmapSource[] shots)
    {
        var width = shots.Max(s => s.Width);
        var visual = new DrawingVisual();
        double y = 0;
        using (var dc = visual.RenderOpen())
        {
            foreach (var shot in shots)
            {
                dc.DrawImage(shot, new Rect(0, y, shot.Width, shot.Height));
                y += shot.Height + 6;
            }
        }

        Write(folder, name, Bitmap(visual, width, y - 6, ShotScale));
    }

    private static void Write(string folder, string name, BitmapSource image)
    {
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
    }

    // Başarım

    private static void Bench(App app, int seconds, string report, bool software, bool motion)
    {
        var controller = Demo(s => s.HardwareRendering = !software);
        // Kullanıcının tam ekran izlediği ekranın üstüne çıkma.
        var busy = Native.FullscreenMonitor();
        var monitors = Native.Monitors();
        var window = controller.StartPreview(monitors.FirstOrDefault(m => m.Handle != busy) ?? monitors[0]);
        controller.Media.Inject(Song());
        window.Show();
        controller.Refresh();

        var random = new Random(1);
        var process = Process.GetCurrentProcess();
        var clock = Stopwatch.StartNew();
        TimeSpan? start = null;
        var (frames, slow, last) = (0, 0, TimeSpan.Zero);
        var toggled = TimeSpan.Zero;
        if (motion)
        {
            CompositionTarget.Rendering += (_, e) =>
            {
                var at = ((RenderingEventArgs)e).RenderingTime;
                if (at == last) return;
                frames++;
                if ((at - last).TotalMilliseconds > 25) slow++;
                last = at;
            };
        }

        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        timer.Tick += (_, _) =>
        {
            if (motion && clock.Elapsed - toggled > TimeSpan.FromMilliseconds(700))
            {
                toggled = clock.Elapsed;
                if (window.IsBusy) window.Collapse();
                else window.Open(IslandTab.Home);
            }

            controller.EmitWave([.. Enumerable.Range(0, 6).Select(_ => random.NextDouble())]);
            if (start is null && clock.Elapsed.TotalSeconds > 2) start = Environment.CpuUsage.TotalTime;
            if (clock.Elapsed.TotalSeconds < seconds + 2) return;
            timer.Stop();
            process.Refresh();
            var cpu = (Environment.CpuUsage.TotalTime - start!.Value).TotalSeconds / seconds * 100;
            File.WriteAllText(report, string.Create(CultureInfo.InvariantCulture, $"cpu {cpu:0.0}% (tek çekirdek), bellek {process.PrivateMemorySize64 / 1048576} MB, kare/sn {frames / clock.Elapsed.TotalSeconds:0}, 25 ms üstü kare {slow}"));
            controller.Dispose();
            Cleanup();
            app.Shutdown();
        };
        timer.Start();
    }

    private static void Load(App app, int seconds, string report)
    {
        var controller = Demo();
        controller.Start();
        var changes = 0;
        controller.Media.Changed += () => changes++;
        var stages = new (string Name, Action<Settings> Change)[]
        {
            ("ısınma", s => (s.VisualizerEnabled, s.MediaEnabled, s.BluetoothHud, s.PrivacyDots) = (false, false, false, false)),
            ("hepsi kapalı", _ => { }),
            ("+ gizlilik noktası", s => s.PrivacyDots = true),
            ("+ bluetooth", s => s.BluetoothHud = true),
            ("+ müzik", s => s.MediaEnabled = true),
            ("+ ses dalgası", s => s.VisualizerEnabled = true),
            ("hepsi açık, tekrar", _ => { }),
        };
        var lines = new List<string>();
        var index = -1;
        var cpu = TimeSpan.Zero;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            if (index >= 0)
            {
                var used = (Environment.CpuUsage.TotalTime - cpu).TotalSeconds / seconds * 100;
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"{stages[index].Name}: cpu {used:0.0}%, müzik olayı {changes}, çalıyor {controller.Media.State?.Playing}, ekranda {controller.Windows.Any(w => w.IsOnScreen)}, fare üstünde {controller.Windows.Any(w => w.IsBusy)}"));
            }

            if (++index == stages.Length)
            {
                timer.Stop();
                File.WriteAllLines(report, lines);
                controller.Dispose();
                Cleanup();
                app.Shutdown();
                return;
            }

            controller.Store.Update(stages[index].Change);
            (cpu, changes) = (Environment.CpuUsage.TotalTime, 0);
            timer.Interval = TimeSpan.FromSeconds(seconds);
        };
        timer.Start();
    }

    // Dayanıklılık

    private static void Stress(App app, int seconds, string report)
    {
        var controller = Demo(s => { s.TimerSound = false; s.MirrorEnabled = false; s.HideInFullscreen = false; });
        var store = controller.Store;
        var random = new Random(42);
        var process = Process.GetCurrentProcess();
        var clock = Stopwatch.StartNew();
        var steps = 0;
        string? baseline = null;
        controller.Start();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) =>
        {
            steps++;
            // Isınma bittikten sonraki değerler karşılaştırma noktasıdır.
            if (baseline is null && clock.Elapsed.TotalSeconds > seconds * 0.4) baseline = Measure();
            if (clock.Elapsed.TotalSeconds > seconds)
            {
                timer.Stop();
                File.WriteAllText(report, $"adım: {steps}\nhata: {Log.ErrorCount}\nönce: {baseline}\nsonra: {Measure()}\n"
                    + (File.Exists(AppPaths.LogFile) ? File.ReadAllText(AppPaths.LogFile) : ""));
                controller.Dispose();
                Cleanup();
                app.Shutdown();
                return;
            }

            Step();
        };
        timer.Start();
        return;

        string Measure()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            process.Refresh();
            return string.Create(CultureInfo.InvariantCulture, $"yönetilen {GC.GetTotalMemory(true) / 1048576.0:0.0} MB, özel {process.PrivateMemorySize64 / 1048576} MB, tutamaç {process.HandleCount}, iş parçacığı {process.Threads.Count}");
        }

        void Step()
        {
            if (controller.Windows.Count == 0) return;
            var window = controller.Windows[random.Next(controller.Windows.Count)];
            switch (random.Next(21))
            {
                case 0: controller.Show(Volume() with { Level = random.NextDouble() }); break;
                case 1: controller.Show(new Hud((HudKind)random.Next(7), "k" + random.Next(4), "Deneme") { Subtitle = "Uzun bir açıklama metni", Duration = TimeSpan.FromMilliseconds(300) }); break;
                case 2 or 3: window.Open((IslandTab)random.Next(8)); break;
                case 4 or 5: window.Collapse(); break;
                case 6: controller.Media.Inject(Song(random.Next(2) == 0)); break;
                case 7: controller.Media.Inject(null); break;
                case 8: controller.Timer.StartCountdown(TimeSpan.FromMilliseconds(random.Next(50, 900))); break;
                case 9: controller.Timer.StartPomodoro(); break;
                case 10: controller.Timer.TogglePause(); break;
                case 11: controller.Timer.Stop(); break;
                case 12:
                    store.Update(s =>
                    {
                        s.Mode = (IslandMode)random.Next(5);
                        s.Theme = (IslandTheme)random.Next(6);
                        s.Motion = (MotionStyle)random.Next(3);
                        s.Place = (HorizontalPlace)random.Next(3);
                        s.AutoHideIdle = random.Next(4) == 0;
                        s.NotchExtra = random.Next(101);
                        s.AgentEnabled = random.Next(2) == 0;
                        s.ClipboardEnabled = random.Next(8) != 0;
                    });
                    break;
                case 19 or 20:
                    store.Update(s =>
                    {
                        s.MacWidgets = random.Next(5) != 0;
                        s.WidgetScale = random.Next(6) == 0 ? 0.8 + random.NextDouble() * 0.6 : s.WidgetScale;
                        var kind = (WidgetKind)random.Next(8);
                        var sizes = DesktopWidget.Sizes(kind);
                        (s.Widgets ??= []).Add(new DesktopWidget { Kind = kind, Size = sizes[random.Next(sizes.Length)], Column = random.Next(9), Row = random.Next(5) });
                        while (s.Widgets.Count > 8) s.Widgets.RemoveAt(random.Next(s.Widgets.Count));
                    });
                    break;
                case 14: controller.SetTask("Claude", random.Next(3) == 0 ? null : DemoTask() with { Progress = random.Next(2) == 0 ? null : random.NextDouble() }); break;
                case 15: FillClipboard(controller); break;
                case 17 when controller.Question is null: Ask(controller, "Devam edeyim mi?", random.Next(2) == 0 ? "" : "Uzun bir açıklama metni"); break;
                case 17 or 18: controller.Question?.Choose(random.Next(3) - 1); break;
                case 16: controller.Clipboard.Clear(); break;
                case 13 when random.Next(6) == 0:
                    store.Update(s =>
                    {
                        s.Monitor = (MonitorMode)random.Next(3);
                        s.Scale = 0.8 + random.NextDouble() * 0.6;
                    });
                    break;
            }
        }
    }
}
