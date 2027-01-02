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

    [Fact]
    public void Icon_measure_ignores_transparent_margins()
    {
        var pixels = Fill(20, 20, (x, y) => (byte)(x is >= 4 and < 14 && y is >= 6 and < 16 ? 255 : 0));
        var (box, coverage) = IconService.Measure(pixels, 20, 20);
        Assert.Equal(new Int32Rect(4, 6, 10, 10), box);
        Assert.Equal(1, coverage);
        Assert.Equal(0, IconService.Measure(new byte[400], 10, 10).Box.Width);
    }
}
