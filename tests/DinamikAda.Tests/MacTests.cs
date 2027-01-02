using System.Windows;
using DinamikAda.Core;
using DinamikAda.Services;
using Xunit;

namespace DinamikAda.Tests;

public class MacTests
{
    private static byte[] Fill(int width, int height, Func<int, int, byte> value)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                for (var c = 0; c < 4; c++) pixels[(y * width + x) * 4 + c] = value(x, y);
        return pixels;
    }

    [Fact]
    public void Blur_keeps_a_flat_color_and_makes_it_opaque()
    {
        var result = Blur.Apply(Fill(9, 5, (_, _) => 120), 9, 5, 3);
        for (var i = 0; i < result.Length; i++) Assert.Equal(i % 4 == 3 ? 255 : 120, result[i]);
    }

    [Fact]
    public void Blur_softens_an_edge_without_touching_the_source()
    {
        var source = Fill(20, 4, (x, _) => (byte)(x < 10 ? 0 : 200));
        var copy = (byte[])source.Clone();
        var result = Blur.Apply(source, 20, 4, 2);
        Assert.Equal(copy, source);
        Assert.InRange(result[10 * 4], 60, 140);
        Assert.Equal(0, result[0]);
        Assert.Equal(200, result[19 * 4]);
        for (var x = 1; x < 20; x++) Assert.True(result[x * 4] >= result[(x - 1) * 4]);
    }

    [Theory]
    [InlineData(1, 1, 4)]
    [InlineData(3, 1, 8)]
    [InlineData(1, 6, 3)]
    public void Blur_survives_images_smaller_than_the_radius(int width, int height, int radius) =>
        Assert.Equal(width * height * 4, Blur.Apply(Fill(width, height, (x, y) => (byte)(x * 20 + y)), width, height, radius, 1.5).Length);

    [Fact]
    public void Luminance_reads_only_the_requested_area()
    {
        var pixels = Fill(10, 10, (_, y) => (byte)(y < 2 ? 255 : 0));
        Assert.Equal(1, Blur.Luminance(pixels, 10, 10, 0, 0, 10, 2), 3);
        Assert.Equal(0, Blur.Luminance(pixels, 10, 10, 0, 5, 10, 2), 3);
        Assert.Equal(0, Blur.Luminance(pixels, 10, 10, 50, 50, 10, 10), 3);
    }

    [Fact]
    public void Menu_bar_turns_the_island_into_a_notch_and_back()
    {
        var s = new Settings { Mode = IslandMode.Drop, Idle = IdleContent.Battery, Place = HorizontalPlace.Left };
        s.SetMenuBar(true);
        Assert.Equal((IslandMode.Notch, IdleContent.Empty, HorizontalPlace.Center), (s.Mode, s.Idle, s.IslandPlace));
        Assert.True(s.CompactHeight < s.MenuBarHeight);
        s.SetMenuBar(true); // İkinci kez açmak eski görünümü unutturmamalı.
        s.SetMenuBar(false);
        Assert.Equal((IslandMode.Drop, IdleContent.Battery, HorizontalPlace.Left), (s.Mode, s.Idle, s.IslandPlace));
        Assert.Equal(34, s.CompactHeight);
    }

    [Fact]
    public void Broken_menu_bar_values_are_repaired()
    {
        var s = new Settings { MenuBarHeight = 500, ModeBeforeMac = (IslandMode)99, IdleBeforeMac = (IdleContent)99 }.Normalize();
        Assert.Equal(40, s.MenuBarHeight);
        Assert.Null(s.ModeBeforeMac);
        Assert.Null(s.IdleBeforeMac);
        Assert.Equal(32, new Settings { MenuBarHeight = double.NaN }.Normalize().MenuBarHeight);
    }

    [Fact]
    public void Dock_rests_centered_and_grows_around_the_pointer()
    {
        double[] widths = [50, 50, 20, 50, 50];
        bool[] grows = [true, true, false, true, true];
        var rest = DockLayout.Arrange(widths, grows, 48, 1.5, null);
        Assert.Equal(-110, rest[0].Left, 6);
        Assert.Equal(110, rest[^1].Left + rest[^1].Width, 6);

        var open = DockLayout.Arrange(widths, grows, 48, 1.5, -35); // İkinci simgenin tam ortası.
        Assert.Equal(1.5, open[1].Scale, 6);
        Assert.Equal(-35, open[1].Center, 6);
        Assert.Equal(1, open[2].Scale);
        Assert.Equal(open[0].Scale, DockLayout.Arrange(widths, grows, 48, 1.5, -35)[0].Scale);
        for (var i = 1; i < open.Length; i++) Assert.Equal(open[i - 1].Left + open[i - 1].Width, open[i].Left, 6);
        Assert.Empty(DockLayout.Arrange([], [], 48, 1.5, 0));
    }

    [Fact]
    public void Dock_moves_smoothly_with_the_pointer()
    {
        var widths = Enumerable.Repeat(54.0, 9).ToArray();
        var grows = Enumerable.Repeat(true, 9).ToArray();
        DockCell[]? last = null;
        for (var x = -260.0; x <= 260; x++)
        {
            var cells = DockLayout.Arrange(widths, grows, 50, 2, x);
            if (last is not null)
                for (var i = 0; i < cells.Length; i++) Assert.InRange(Math.Abs(cells[i].Left - last[i].Left), 0, 4);
            last = cells;
        }
    }

    [Fact]
    public void Dock_end_stays_put_when_the_pointer_goes_past_it()
    {
        var widths = Enumerable.Repeat(54.0, 9).ToArray();
        var grows = Enumerable.Repeat(true, 9).ToArray();
        var end = DockLayout.Arrange(widths, grows, 50, 1.5, 243);
        Assert.Equal(243, end[^1].Left + end[^1].Width, 6);
        Assert.Equal(end, DockLayout.Arrange(widths, grows, 50, 1.5, 300));
        Assert.Equal(-243, DockLayout.Arrange(widths, grows, 50, 1.5, -300)[0].Left, 6);
    }

    [Fact]
    public void Dock_pin_matches_apps_started_by_an_updater()
    {
        var pin = new DockPin { Key = @"C:\Apps\Discord\Update.exe" };
        Assert.True(pin.Matches(@"c:\apps\discord\app-1.2\Discord.exe"));
        Assert.False(pin.Matches(@"C:\Apps\Slack\slack.exe"));
        Assert.True(new DockPin { Key = @"C:\A\b.exe" }.Matches(@"c:\a\B.EXE"));
        Assert.False(new DockPin { Key = @"C:\A\b.exe" }.Matches(@"C:\A\c.exe"));
    }

    [Fact]
    public void Broken_dock_values_are_repaired()
    {
        var pin = new DockPin { Key = "a", Target = "a" };
        var s = new Settings { DockSize = 5, DockMagnify = 9, DockPins = [pin, null!, new DockPin(), new DockPin { Key = "A", Target = "x" }] }.Normalize();
        Assert.Equal((32, 2), (s.DockSize, s.DockMagnify));
        Assert.Equal([pin], s.DockPins);
        Assert.Null(new Settings().Normalize().DockPins);
    }

    [Theory]
    [InlineData("12 1", 12, true)]
    [InlineData("7 0\r\n", 7, false)]
    [InlineData("bozuk", null, false)]
    public void Taskbar_state_is_read_back(string text, int? pid, bool autoHide)
    {
        var root = Directory.CreateTempSubdirectory("dinamikada-test").FullName;
        Assert.Null(TaskbarService.ReadState(root));
        File.WriteAllText(Path.Combine(root, "taskbar.state"), text);
        var state = TaskbarService.ReadState(root);
        Assert.Equal(pid, state?.Pid);
        if (state is not null) Assert.Equal(autoHide, state.Value.AutoHide);
        // Çubuğu başka bir kopya gizlediyse dokunulmaz.
        TaskbarService.Restore(root, -1);
        Assert.True(File.Exists(Path.Combine(root, "taskbar.state")));
        Directory.Delete(root, true);
    }

    [Theory]
    [InlineData(0, 222, 0)]
    [InlineData(11, 222, 0)]
    [InlineData(111, 222, 0.5)]
    [InlineData(211, 222, 1)]
    [InlineData(900, 222, 1)]
    [InlineData(5, 10, 0)]
    public void Slider_knob_follows_the_pointer(double x, double width, double expected) => Assert.Equal(expected, DinamikAda.UI.Mac.MacSlider.ValueAt(x, width), 6);

    [Fact]
    public void Theme_switch_writes_both_values()
    {
        const string path = @"Software\DinamikAda-test";
        try
        {
            foreach (var dark in new[] { true, false })
            {
                WindowsTheme.Write(dark, path);
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path)!;
                Assert.Equal(dark ? 0 : 1, key.GetValue("AppsUseLightTheme"));
                Assert.Equal(dark ? 0 : 1, key.GetValue("SystemUsesLightTheme"));
            }
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(path, false);
        }
    }

    [Theory]
    [InlineData("gorev", "Görev Yöneticisi", 90)]
    [InlineData("YON", "Görev Yöneticisi", 80)]
    [InlineData("vsc", "Visual Studio Code", 70)]
    [InlineData("stu cod", "Visual Studio Code", 65)]
    [InlineData("isik", "IŞIK", 100)]
    [InlineData("ıspark", "İspark", 100)]
    [InlineData("zzz", "Görev Yöneticisi", 0)]
    [InlineData("  ", "Görev", 0)]
    public void Search_ignores_case_and_turkish_letters(string query, string name, double expected)
    {
        var score = TextMatch.Score(query, name);
        Assert.InRange(score, expected - 5, expected);
    }

    [Fact]
    public void Shorter_names_win_a_tie() => Assert.True(TextMatch.Score("not", "Notlar") > TextMatch.Score("not", "Notepad++ Eklenti Yöneticisi"));

    [Theory]
    [InlineData("2+2*3", 8)]
    [InlineData("(2+2)*3=", 12)]
    [InlineData("1,5 + 0.5", 2)]
    [InlineData("1.250,5*2", 2501)]
    [InlineData("1.000.000/4", 250000)]
    [InlineData("200*%15", 30)]
    [InlineData("200*15%", 30)]
    [InlineData("-2^2", -4)]
    [InlineData("2^-1", 0.5)]
    [InlineData("karekök(81)-1", 8)]
    [InlineData("10 ÷ 4", 2.5)]
    public void Calculator_solves(string text, double expected) => Assert.Equal(expected, Calculator.Evaluate(text)!.Value, 9);

    [Theory]
    [InlineData("42")]
    [InlineData("-5")]
    [InlineData("notlar")]
    [InlineData("1/0")]
    [InlineData("2+")]
    [InlineData("(2+3")]
    [InlineData("3 elma + 2")]
    [InlineData("pi")]
    [InlineData("+")]
    public void Calculator_stays_quiet_for_other_text(string text) => Assert.Null(Calculator.Evaluate(text));

    [Fact]
    public void Calculator_survives_deep_nesting() => Assert.Null(Calculator.Evaluate(new string('(', 150) + "1+1"));

    [Fact]
    public void File_query_cannot_be_broken_out_of()
    {
        var sql = FileIndex.Query("a' OR 1=1 %_[", 5, @"C:\Users\O'Neil");
        Assert.Contains("LIKE '%a''%'", sql);
        Assert.Contains("LIKE '%[%][_][[]%'", sql);
        Assert.Contains("SCOPE='file:C:/Users/O''Neil'", sql);
    }

    [Theory]
    [InlineData("file:C:/Users/a/Belgeler/Bütçe 2027.xlsx", @"C:\Users\a\Belgeler\Bütçe 2027.xlsx", true)]
    [InlineData("file:///C:/Users/a/p/node_modules/x/note.js", @"C:\Users\a\p\node_modules\x\note.js", false)]
    [InlineData("file:C:/Users/a/AppData/Local/not.txt", @"C:\Users\a\AppData\Local\not.txt", false)]
    [InlineData("file:C:/Users/a/.git/notes", @"C:\Users\a\.git\notes", false)]
    public void File_results_are_real_personal_paths(string url, string path, bool personal)
    {
        Assert.Equal(path, FileIndex.LocalPath(url));
        Assert.Equal(personal, FileIndex.IsPersonal(path));
        Assert.Null(FileIndex.LocalPath("mapi://x"));
    }

    [Theory]
    [InlineData("Not Defteri", "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", true)]
    [InlineData("Uninstall Foo", @"{x}\Foo\unins000.exe", false)]
    [InlineData("Foo'yu Kaldır", @"{x}\Foo\u.exe", false)]
    [InlineData("Foo Web", "https://foo.example", false)]
    [InlineData("Kılavuz", @"{x}\Foo\help.chm", false)]
    public void Catalog_hides_things_that_are_not_apps(string name, string id, bool expected) => Assert.Equal(expected, AppCatalog.IsUseful(name, id));

    [Theory]
    [InlineData(1180, 500)]
    [InlineData(840, 430)]
    [InlineData(300, 200)]
    [InlineData(50, 20)]
    public void Launch_grid_fits_the_screen(double width, double height)
    {
        var grid = LaunchGrid.Fit(width, height);
        Assert.InRange(grid.Columns, 2, 7);
        Assert.InRange(grid.Rows, 1, 5);
        Assert.True(grid.Columns * grid.CellWidth <= width + 0.01 && grid.Rows * grid.CellHeight <= height + 0.01);
        if (width >= 300) Assert.True(grid.Icon + 40 <= grid.CellHeight && grid.Icon <= grid.CellWidth);
    }

    [Fact]
    public void Launch_grid_moves_between_pages()
    {
        var grid = new LaunchGrid(3, 2, 100, 100, 50); // Sayfada 6 öğe.
        Assert.Equal(2, grid.Pages(8));
        Assert.Equal(1, grid.Pages(0));
        Assert.Equal(6, grid.Move(2, 1, 0, 8)); // Sağ kenardan sonraki sayfanın ilk satırına.
        Assert.Equal(7, grid.Move(5, 1, 0, 8)); // Alt satır boş: son öğe.
        Assert.Equal(2, grid.Move(6, -1, 0, 8));
        Assert.Equal(7, grid.Move(7, 1, 0, 8));
        Assert.Equal(0, grid.Move(0, -1, 0, 8));
        Assert.Equal(4, grid.Move(1, 0, 1, 8));
        Assert.Equal(4, grid.Move(4, 0, 1, 8));
        Assert.Equal(3, grid.Move(2, 0, 1, 4)); // Yarım satırda son öğeye.
        Assert.Equal(0, grid.Move(-1, 1, 0, 8));
        Assert.Equal(-1, grid.Move(-1, 1, 0, 0));
    }

    [Fact]
    public void Launch_grid_never_leaves_the_list()
    {
        for (var count = 1; count < 40; count++)
        {
            var grid = new LaunchGrid(4, 3, 100, 100, 50);
            for (var i = 0; i < count; i++)
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    Assert.InRange(grid.Move(i, dx, dy, count), 0, count - 1);
        }
    }

    [Fact]
    public void Widget_grid_starts_at_the_right_and_stays_inside()
    {
        var grid = new WidgetGrid(1280, 640);
        Assert.Equal((7, 3), (grid.Columns, grid.Rows));
        var first = grid.Bounds(new WidgetGrid.Spot(0, 0, 1, 1));
        Assert.Equal(1280 - WidgetGrid.Margin, first.Right);
        var last = grid.Bounds(new WidgetGrid.Spot(5, 1, 2, 2));
        Assert.True(last.Left >= WidgetGrid.Margin && last.Bottom <= 640 - WidgetGrid.Margin);
        Assert.Equal((0, 0), (new WidgetGrid(50, 50).Columns, new WidgetGrid(50, 50).Rows));
    }

    [Fact]
    public void Widgets_never_overlap_when_the_screen_shrinks()
    {
        var widgets = DesktopWidget.Defaults();
        widgets.Add(new DesktopWidget { Kind = WidgetKind.Month, Size = WidgetSize.Large, Column = 8, Row = 4 });
        widgets.Add(new DesktopWidget { Kind = WidgetKind.Battery }); // Saatle aynı yerde.
        foreach (var (w, h) in new[] { (1920, 1000), (1280, 640), (700, 560), (380, 400), (100, 100) })
        {
            var grid = new WidgetGrid(w, h);
            var spots = grid.Arrange(widgets).Where(s => s is not null).Select(s => s!.Value).ToList();
            foreach (var spot in spots) Assert.True(spot.Column >= 0 && spot.Row >= 0 && spot.Column + spot.Width <= grid.Columns && spot.Row + spot.Height <= grid.Rows);
            for (var i = 0; i < spots.Count; i++) Assert.DoesNotContain(spots.Skip(i + 1), s => s.Overlaps(spots[i]));
            if (w >= 1280) Assert.Equal(widgets.Count, spots.Count);
        }

        Assert.Equal(8, widgets[4].Column); // Kayıtlı yer değişmez.
    }

    [Fact]
    public void Dropped_widget_goes_to_the_nearest_free_spot()
    {
        var grid = new WidgetGrid(1280, 640);
        var taken = new[] { new WidgetGrid.Spot(0, 0, 1, 1) };
        var corner = grid.Bounds(taken[0]).TopLeft;
        var spot = grid.Nearest(new System.Windows.Point(corner.X - 20, corner.Y + 5), 1, 1, taken)!.Value;
        Assert.Equal((1, 0), (spot.Column, spot.Row));
        Assert.Null(new WidgetGrid(200, 200).Nearest(corner, 1, 1, taken));
    }

    [Fact]
    public void Broken_widget_settings_are_repaired()
    {
        var settings = new Settings { Widgets = [new() { Kind = (WidgetKind)99 }, new() { Kind = WidgetKind.Media, Size = WidgetSize.Large, Column = -4, Photo = null! }], WidgetScale = 9, WeatherCity = null! };
        settings.Normalize();
        var widget = Assert.Single(settings.Widgets!);
        Assert.Equal((WidgetSize.Medium, 0, ""), (widget.Size, widget.Column, widget.Photo));
        Assert.Equal((1.4, ""), (settings.WidgetScale, settings.WeatherCity));
    }

    [Fact]
    public void Weather_reads_the_next_hours()
    {
        var times = string.Join(",", Enumerable.Range(0, 48).Select(i => $"\"{new DateTime(2027, 1, 2).AddHours(i):yyyy-MM-ddTHH:mm}\""));
        string Repeat(string value) => string.Join(",", Enumerable.Repeat(value, 48));
        var report = WeatherReport.Parse("{\"current\":{\"time\":\"2027-01-02T22:45\",\"temperature_2m\":-0.3,\"weather_code\":80,\"is_day\":0},\"hourly\":{\"time\":[" + times + "],\"temperature_2m\":[" + Repeat("2.5") + "],\"weather_code\":[" + Repeat("3")
            + "],\"is_day\":[" + Repeat("0") + "]},\"daily\":{\"temperature_2m_max\":[4.2,3.9],\"temperature_2m_min\":[0.9,1.7]}}");
        Assert.Equal((Sky.Rain, false, 4.2, 0.9), (report.Sky, report.Day, report.High, report.Low));
        Assert.Equal(6, report.Hours.Count);
        Assert.Equal(new DateTime(2027, 1, 2, 23, 0, 0), report.Hours[0].Time);
        Assert.Equal("0°", WeatherReport.Degrees(report.Temperature, true));
        Assert.Equal("-10°", WeatherReport.Degrees(-10.2, true));
        Assert.Equal("32°", WeatherReport.Degrees(0, false));
    }

    [Theory]
    [InlineData(0, Sky.Clear)]
    [InlineData(48, Sky.Fog)]
    [InlineData(61, Sky.Rain)]
    [InlineData(75, Sky.Snow)]
    [InlineData(82, Sky.Rain)]
    [InlineData(86, Sky.Snow)]
    [InlineData(99, Sky.Storm)]
    public void Weather_codes_map_to_a_sky(int code, Sky sky) => Assert.Equal(sky, WeatherReport.SkyOf(code));

    [Fact]
    public void Setup_turns_everything_on_and_back_off()
    {
        var settings = new Settings { Mode = IslandMode.Card };
        Assert.Equal(MacSetup.IslandOnly, MacSetup.From(settings)); // Yeni kurulumda hiçbir parça açık sayılmaz.
        MacSetup.Full.ApplyTo(settings);
        Assert.Equal(MacSetup.Full, MacSetup.From(settings));
        Assert.Equal((IslandMode.Notch, SearchKey.AltSpace, true), (settings.Mode, settings.SearchKey, settings.FirstRunDone));
        MacSetup.IslandOnly.ApplyTo(settings);
        Assert.Equal(MacSetup.IslandOnly, MacSetup.From(settings));
        Assert.Equal((IslandMode.Card, SearchKey.Off), (settings.Mode, settings.SearchKey));
    }

    [Fact]
    public void Setup_keeps_choices_made_in_settings()
    {
        var settings = new Settings { MacSearch = true, SearchKey = SearchKey.CtrlSpace, MacDock = true };
        settings.SetMenuBar(true);
        MacSetup.From(settings).ApplyTo(settings);
        Assert.Equal(SearchKey.CtrlSpace, settings.SearchKey);
        settings.SearchKey = SearchKey.Off; // Kısayol bilerek kapatılmış, büyüteç duruyor.
        MacSetup.From(settings).ApplyTo(settings);
        Assert.Equal((true, SearchKey.Off), (settings.MacSearch, settings.SearchKey));
    }

    [Fact]
    public void Hot_corner_fires_once_until_the_pointer_leaves()
    {
        Assert.False(new Settings().DesktopCorner); // Kapalı gelir.
        var monitor = new MonitorInfo(1, 1920, 0, 1920, 1080, false, 1);
        var corner = new CornerDetector();
        Assert.False(corner.Update(3839, 1079, monitor, false, 0));
        Assert.False(corner.Update(3839, 1079, monitor, false, 100));
        Assert.True(corner.Update(3839, 1078, monitor, false, 250));
        Assert.False(corner.Update(3839, 1079, monitor, false, 2000)); // Köşede beklemek yinelemez.
        corner.Update(3820, 1079, monitor, false, 2100); // Küçük kıpırtı yeterli değil.
        corner.Update(3839, 1079, monitor, false, 2200);
        Assert.False(corner.Update(3839, 1079, monitor, false, 2600));
        corner.Update(3000, 500, monitor, false, 2700);
        corner.Update(3839, 1079, monitor, false, 2800);
        Assert.True(corner.Update(3839, 1079, monitor, false, 3100));
    }

    [Fact]
    public void Hot_corner_ignores_passing_and_dragging()
    {
        var monitor = new MonitorInfo(1, 0, 0, 1920, 1080, true, 1);
        var corner = new CornerDetector();
        corner.Update(1919, 1079, monitor, false, 0);
        corner.Update(1900, 1079, monitor, false, 150);
        Assert.False(corner.Update(1919, 1079, monitor, false, 300));
        for (var t = 400; t < 2000; t += 60) Assert.False(corner.Update(1919, 1079, monitor, true, t));
        Assert.False(corner.Update(0, 1079, monitor, false, 2100));
        Assert.False(corner.Update(1919, 1079, null, false, 2400));
    }

    [Fact]
    public void Bar_clock_follows_the_chosen_parts()
    {
        var (tr, en) = (new System.Globalization.CultureInfo("tr-TR"), new System.Globalization.CultureInfo("en-US"));
        var at = new DateTime(2027, 1, 2, 15, 4, 9);
        var bar = new BarSettings();
        Assert.Equal("2 Oca Cmt  15:04", bar.Clock(at, tr, true));
        Assert.Equal("Sat Jan 2  3:04 PM", bar.Clock(at, en, false));
        (bar.Weekday, bar.Seconds, bar.Hours) = (false, true, ClockHours.H24);
        Assert.Equal("Jan 2  15:04:09", bar.Clock(at, en, false));
        bar.Date = false;
        Assert.Equal("15:04:09", bar.Clock(at, tr, true));
        bar.Weekday = true;
        Assert.Equal("Cmt  15:04:09", bar.Clock(at, tr, true));
    }

    [Fact]
    public void Bar_starts_clear_and_survives_broken_values()
    {
        var s = new Settings();
        Assert.Equal((BarStyle.Clear, 0.0), (s.Bar.Style, s.Bar.Tint));
        s.Bar = new BarSettings { Style = (BarStyle)9, Ink = (BarInk)9, Hours = (ClockHours)9, Tint = double.NaN, Scale = 7 };
        (s.NotchOffset, s.NotchFlare) = (-50, 9);
        s.Normalize();
        Assert.Equal((BarStyle.Clear, BarInk.Auto, ClockHours.Auto, 0.0, 1.25), (s.Bar.Style, s.Bar.Ink, s.Bar.Hours, s.Bar.Tint, s.Bar.Scale));
        Assert.Equal((-8.0, 1.5), (s.NotchOffset, s.NotchFlare));
        s.Bar = null!;
        Assert.NotNull(s.Normalize().Bar);
    }

    [Fact]
    public void Bar_turns_black_only_while_maximized()
    {
        var bar = new BarSettings();
        Assert.Equal(BarStyle.Clear, bar.StyleFor(true));
        bar.BlackWhenMaximized = true;
        Assert.Equal((BarStyle.Black, BarStyle.Clear), (bar.StyleFor(true), bar.StyleFor(false)));
        bar.Use(BarStyle.Glass);
        Assert.Equal(BarSettings.GlassTint, bar.Tint);
    }

    [Fact]
    public void Bar_text_color_follows_what_is_behind_it()
    {
        var bar = new BarSettings();
        Assert.Equal((true, false), (bar.WhiteInk(0.1, 1), bar.WhiteInk(0.9, 0)));
        bar.Tint = 0.9;
        Assert.Equal((false, true), (bar.WhiteInk(0.1, 1), bar.WhiteInk(0.9, 0)));
    }

    [Fact]
    public void Resetting_the_bar_keeps_everything_else()
    {
        var s = new Settings { MacDock = true, WeatherCity = "Ankara", MenuBarHeight = 40, Theme = IslandTheme.Light };
        s.SetMenuBar(true);
        s.Bar.Use(BarStyle.Black);
        s.NotchOffset = 6;
        Assert.Equal(46, s.CompactHeight);
        s.ResetBar();
        Assert.Equal((BarStyle.Clear, 32.0, 30.0, IslandTheme.Black), (s.Bar.Style, s.MenuBarHeight, s.CompactHeight, s.Theme));
        Assert.Equal((true, true, "Ankara", IslandMode.Notch), (s.MacMenuBar, s.MacDock, s.WeatherCity, s.Mode));
    }

    [Fact]
    public void Icon_measure_ignores_transparent_margins()
    {
        var pixels = Fill(20, 20, (x, y) => (byte)(x is >= 4 and < 14 && y is >= 6 and < 16 ? 255 : 0));
        var (box, coverage) = IconService.Measure(pixels, 20, 20);
        Assert.Equal(new Int32Rect(4, 6, 10, 10), box);
        Assert.Equal(1, coverage);
        Assert.Equal(0, IconService.Measure(new byte[400], 10, 10).Box.Width);
    }

    [Fact]
    public void White_logo_gets_a_dark_tile()
    {
        static byte[] Dot(byte blue, byte green, byte red)
        {
            var p = new byte[64 * 64 * 4];
            for (var y = 0; y < 64; y++)
                for (var x = 0; x < 64; x++)
                    if ((x - 32) * (x - 32) + (y - 32) * (y - 32) < 600) (p[(y * 64 + x) * 4], p[(y * 64 + x) * 4 + 1], p[(y * 64 + x) * 4 + 2], p[(y * 64 + x) * 4 + 3]) = (blue, green, red, 255);
            return p;
        }

        // Karonun sol kenarına yakın, logonun dışında kalan bir nokta.
        static byte Plate(byte[] pixels)
        {
            var tile = IconService.Tile(System.Windows.Media.Imaging.BitmapSource.Create(64, 64, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, pixels, 64 * 4));
            var one = new byte[4];
            tile.CopyPixels(new Int32Rect(24, 128, 1, 1), one, 4, 0);
            return one[1];
        }

        Assert.True(Plate(Dot(255, 255, 255)) < 80);
        Assert.True(Plate(Dot(0, 0, 0)) > 200);
        Assert.True(Plate(Dot(80, 200, 30)) > 200);
        Assert.False(IconService.IsWhite(new byte[400]));
    }

    [Fact]
    public void Resampled_icon_keeps_flat_color_and_valid_alpha()
    {
        var flat = Enumerable.Repeat(new byte[] { 10, 90, 170, 255 }, 64 * 64).SelectMany(p => p).ToArray();
        Assert.All(IconService.Resample(flat, 64, 64, 21, 21).Chunk(4), p => Assert.Equal(new byte[] { 10, 90, 170, 255 }, p));
        var edge = new byte[64 * 64 * 4];
        for (var i = 0; i < edge.Length; i++) edge[i] = (byte)(i / 4 % 64 < 30 ? 255 : 0);
        var small = IconService.Resample(edge, 64, 64, 21, 21);
        Assert.All(small.Chunk(4), p => Assert.True(p[0] <= p[3] && p[1] <= p[3] && p[2] <= p[3]));
        Assert.Equal((255, 0), (small[3], small[20 * 4 + 3]));
    }
}
