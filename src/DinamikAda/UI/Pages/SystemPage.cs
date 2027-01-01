using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Pages;

/// <summary>İşlemci, bellek, pil ve ağ.</summary>
public sealed class SystemPage : UniformGrid, IIslandPage
{
    private sealed class Gauge : StackPanel
    {
        private readonly RingGauge _ring = new() { Width = 72, Height = 72, Thickness = 6 };
        private readonly TextBlock _value = Make.Text("TxtBold", size: 15);
        private readonly TextBlock _detail = Make.Text("TxtDim", size: 11);

        public Gauge(string title, Color color)
        {
            VerticalAlignment = VerticalAlignment.Center;
            _ring.Fill = Theme.Brush(color);
            _ring.SetResourceReference(RingGauge.TrackProperty, "SurfaceHover");
            _value.HorizontalAlignment = HorizontalAlignment.Center;
            _detail.HorizontalAlignment = HorizontalAlignment.Center;
            var name = Make.Text("TxtBold", title, 12);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.Margin = new Thickness(0, 8, 0, 0);
            Children.Add(new Grid { Children = { _ring, _value } });
            Children.Add(name);
            Children.Add(_detail);
        }

        public void Set(double ratio, string value, string detail)
        {
            _ring.Value = ratio;
            _value.Text = value;
            _detail.Text = detail;
        }
    }

    private readonly IslandController _c;
    private readonly Gauge _cpu = new(Loc.T("İşlemci", "CPU"), IslandController.Blue);
    private readonly Gauge _memory = new(Loc.T("Bellek", "Memory"), Color.FromRgb(0xBF, 0x5A, 0xF2));
    private readonly Gauge _battery = new(Loc.T("Pil", "Battery"), IslandController.Green);
    private readonly Gauge _network = new(Loc.T("Ağ", "Network"), IslandController.Orange);
    private double _networkPeak = 1024 * 1024;

    public SystemPage(IslandController controller)
    {
        _c = controller;
        Rows = 1;
        foreach (var gauge in new[] { _cpu, _memory, _battery, _network }) Children.Add(gauge);
    }

    public Size IslandSize => new(480, 200);

    public void Enter()
    {
        _c.Second += Update;
        _c.Stats.Sample(); // İlk örnek yalnızca başlangıç noktasıdır.
        Update();
    }

    public void Leave() => _c.Second -= Update;

    private void Update()
    {
        var s = _c.Stats.Sample();
        _cpu.Set(s.Cpu, Loc.Percent(s.Cpu), Loc.T($"{Environment.ProcessorCount} iş parçacığı", $"{Environment.ProcessorCount} threads"));
        _memory.Set(s.Memory, Loc.Percent(s.Memory), $"{s.MemoryUsedGb.ToString("0.0", Loc.Culture)} / {s.MemoryTotalGb.ToString("0", Loc.Culture)} GB");
        _battery.Visibility = _c.Power.HasBattery ? Visibility.Visible : Visibility.Collapsed;
        _battery.Set(_c.Power.Ratio, Loc.Percent(_c.Power.Ratio),
            _c.Power.PluggedIn ? Loc.T("Prize takılı", "Plugged in") : Loc.T("Pilde", "On battery"));
        _networkPeak = Math.Max(_networkPeak * 0.98, Math.Max(s.DownBytes, 1024 * 1024));
        _network.Set(s.DownBytes / _networkPeak, Rate(s.DownBytes), "↑ " + Rate(s.UpBytes) + "/s");
    }

    private static string Rate(double bytes) => bytes switch
    {
        < 1000 * 1024 => $"{(bytes / 1024).ToString("0", Loc.Culture)} KB",
        _ => $"{(bytes / 1024 / 1024).ToString("0.0", Loc.Culture)} MB",
    };
}
