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
    public void Icon_measure_ignores_transparent_margins()
    {
        var pixels = Fill(20, 20, (x, y) => (byte)(x is >= 4 and < 14 && y is >= 6 and < 16 ? 255 : 0));
        var (box, coverage) = IconService.Measure(pixels, 20, 20);
        Assert.Equal(new Int32Rect(4, 6, 10, 10), box);
        Assert.Equal(1, coverage);
        Assert.Equal(0, IconService.Measure(new byte[400], 10, 10).Box.Width);
    }
}
