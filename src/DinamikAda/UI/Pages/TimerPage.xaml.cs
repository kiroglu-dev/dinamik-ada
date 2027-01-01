using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DinamikAda.Core;

namespace DinamikAda.UI.Pages;

public partial class TimerPage : UserControl, IIslandPage
{
    private readonly IslandController _c;
    private int _minutes = 5;

    public TimerPage(IslandController controller)
    {
        _c = controller;
        InitializeComponent();
        Minus.Click += (_, _) => SetMinutes(_minutes - (Keyboard.Modifiers == ModifierKeys.Shift || _minutes > 30 ? 5 : 1));
        Plus.Click += (_, _) => SetMinutes(_minutes + (Keyboard.Modifiers == ModifierKeys.Shift || _minutes >= 30 ? 5 : 1));
        Setup.MouseWheel += (_, e) => SetMinutes(_minutes + Math.Sign(e.Delta));
        Setup.Background = System.Windows.Media.Brushes.Transparent;
        Start.Click += (_, _) => _c.Timer.StartCountdown(TimeSpan.FromMinutes(_minutes));
        Pause.Click += (_, _) => _c.Timer.TogglePause();
        Stop.Click += (_, _) => _c.Timer.Stop();
        Extra.Click += (_, _) =>
        {
            if (_c.Timer.Mode == TimerMode.Pomodoro) _c.Timer.Skip();
            else _c.Timer.AddTime(TimeSpan.FromMinutes(1));
        };

        foreach (var m in new[] { 1, 5, 10, 15, 30 }) Preset(Loc.T($"{m} dk", $"{m} min"), () => SetMinutes(m));
        Preset("Pomodoro", _c.Timer.StartPomodoro);
        Preset(Loc.T("Kronometre", "Stopwatch"), _c.Timer.StartStopwatch);
        SetMinutes(_minutes);
        Update();
    }

    public Size IslandSize => new(480, 180);

    public void Enter()
    {
        _c.Timer.Changed += Update;
        _c.Ticked += Tick;
        Update();
    }

    public void Leave()
    {
        _c.Timer.Changed -= Update;
        _c.Ticked -= Tick;
    }

    private void Preset(string text, Action click)
    {
        var button = new Button { Content = text, Margin = new Thickness(3, 0, 3, 0), Padding = new Thickness(10, 0, 10, 0) };
        button.SetResourceReference(StyleProperty, "PillButton");
        button.Click += (_, _) => click();
        Presets.Children.Add(button);
    }

    private void SetMinutes(int minutes)
    {
        _minutes = Math.Clamp(minutes, 1, 600);
        Minutes.Text = TimerEngine.Format(TimeSpan.FromMinutes(_minutes), true);
    }

    private void Update()
    {
        var t = _c.Timer;
        Setup.Visibility = t.IsActive ? Visibility.Collapsed : Visibility.Visible;
        Running.Visibility = t.IsActive ? Visibility.Visible : Visibility.Collapsed;
        if (!t.IsActive) return;
        Mode.Text = t.Mode switch
        {
            TimerMode.Stopwatch => Loc.T("Kronometre", "Stopwatch"),
            TimerMode.Pomodoro => t.Phase switch
            {
                PomodoroPhase.Work => Loc.T($"Odaklan, {t.CompletedWork + 1}. tur", $"Focus, round {t.CompletedWork + 1}"),
                PomodoroPhase.Break => Loc.T("Kısa mola", "Short break"),
                _ => Loc.T("Uzun mola", "Long break"),
            },
            _ => Loc.T("Geri sayım", "Countdown"),
        };
        Pause.Content = t.IsRunning ? "\uF8AE" : "\uF5B0";
        Extra.Visibility = t.Mode == TimerMode.Stopwatch ? Visibility.Collapsed : Visibility.Visible;
        Extra.Content = t.Mode == TimerMode.Pomodoro ? Loc.T("Atla", "Skip") : Loc.T("+1 dk", "+1 min");
        Tick();
    }

    private void Tick()
    {
        Time.Text = _c.Timer.Display;
        Ring.Value = _c.Timer.Fraction;
    }
}
