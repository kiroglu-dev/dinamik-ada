using System.Windows;
using System.Windows.Controls;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Pages;

public partial class HomePage : UserControl, IIslandPage
{
    private readonly IslandController _c;
    private readonly ExpandedView _owner;
    private readonly Make.Art _cover = new(104, 14);
    private DateTime _seekUntil;

    public HomePage(IslandController controller, ExpandedView owner)
    {
        _c = controller;
        _owner = owner;
        InitializeComponent();
        CoverHost.Content = _cover;
        CoverHost.MouseLeftButtonUp += (_, _) => _c.Media.OpenSource();
        Play.Click += (_, _) => _c.Media.PlayPause();
        Next.Click += (_, _) => _c.Media.Next();
        Previous.Click += (_, _) => _c.Media.Previous();
        Shuffle.Click += (_, _) => _c.Media.ToggleShuffle();
        Repeat.Click += (_, _) => _c.Media.ToggleRepeat();
        Mute.Click += (_, _) => _c.Audio.ToggleMute();
        Microphone.Click += (_, _) => _c.Audio.ToggleMic();
        Volume.Changing += v => _c.Audio.SetVolume(v);
        BrightnessBar.Changing += v => _c.Brightness.Set(v);
        Progress.Committed += v =>
        {
            if (_c.Media.State is not { } m) return;
            _seekUntil = DateTime.UtcNow.AddSeconds(1.2); // Uygulama yeni konumu bildirene kadar çubuk geri sıçramasın.
            _c.Media.Seek(m.Duration * v);
        };
    }

    public Size IslandSize => _c.Media.State is null ? new Size(480, 168) : new Size(480, 216);

    public void Enter()
    {
        _c.Media.Changed += OnMedia;
        _c.Audio.Changed += UpdateLevels;
        _c.Brightness.Changed += UpdateLevels;
        _c.Second += UpdateTime;
        _c.Wave += Bars.Set;
        _c.Calendar.Changed += UpdateTime;
        OnMedia();
        UpdateLevels();
    }

    public void Leave()
    {
        _c.Media.Changed -= OnMedia;
        _c.Audio.Changed -= UpdateLevels;
        _c.Brightness.Changed -= UpdateLevels;
        _c.Second -= UpdateTime;
        _c.Wave -= Bars.Set;
        _c.Calendar.Changed -= UpdateTime;
    }

    private void OnMedia()
    {
        var m = _c.Media.State;
        MediaPanel.Visibility = m is null ? Visibility.Collapsed : Visibility.Visible;
        ClockPanel.Visibility = m is null ? Visibility.Visible : Visibility.Collapsed;
        if (m is not null)
        {
            _cover.Set(m.Cover, "\uE8D6");
            SongTitle.Text = m.Title;
            SongArtist.Text = m.Artist.Length > 0 ? m.Artist : m.AppName;
            Play.Content = m.Playing ? "\uF8AE" : "\uF5B0";
            (Next.IsEnabled, Previous.IsEnabled) = (m.CanNext, m.CanPrevious);
            Mode(Shuffle, m.Shuffle);
            Mode(Repeat, m.Repeat);
            Progress.IsEnabled = m.CanSeek;
        }

        UpdateTime();
        _owner.Resize();

        static void Mode(Button button, bool? on)
        {
            button.IsEnabled = on is not null;
            button.SetResourceReference(ForegroundProperty, on == true ? "Accent" : "FgDim");
        }
    }

    private void UpdateTime()
    {
        if (_c.Media.State is { } m)
        {
            var known = m.Duration > TimeSpan.Zero;
            var position = m.PositionAt(DateTime.UtcNow);
            if (!Progress.IsDragging && DateTime.UtcNow > _seekUntil) Progress.Value = known ? position / m.Duration : 0;
            Elapsed.Text = known ? TimerEngine.Format(position, false) : Loc.T("Canlı", "Live");
            Left.Text = known ? "-" + TimerEngine.Format(m.Duration - position, false) : "";
            return;
        }

        var now = DateTime.Now;
        Clock.Text = now.ToString("HH:mm", Loc.Culture);
        Date.Text = now.ToString(Loc.IsTurkish ? "d MMMM dddd" : "dddd, MMMM d", Loc.Culture);
        Upcoming.Text = _c.Calendar.Next(now) is { } e
            ? $"{e.Start:HH:mm}  {e.Title}"
            : Loc.T("Şu an çalan bir şey yok", "Nothing is playing");
    }

    private void UpdateLevels()
    {
        var a = _c.Audio;
        Mute.Content = IslandController.VolumeGlyph(a.Volume, a.Muted);
        (Mute.IsEnabled, Volume.IsEnabled) = (a.HasOutput, a.HasOutput);
        if (!Volume.IsDragging) Volume.Value = a.Muted ? 0 : a.Volume;
        Volume.ToolTip = a.OutputName;

        Microphone.Visibility = a.HasMic ? Visibility.Visible : Visibility.Collapsed;
        Microphone.Content = a.MicMuted ? "\uF781" : "\uE720";
        if (a.MicMuted) Microphone.Foreground = Theme.Brush(IslandController.Red);
        else Microphone.SetResourceReference(ForegroundProperty, "Fg");

        var b = _c.Brightness;
        BrightnessIcon.Visibility = BrightnessBar.Visibility = b.Supported ? Visibility.Visible : Visibility.Collapsed;
        BrightnessColumn.Width = b.Supported ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        if (!BrightnessBar.IsDragging) BrightnessBar.Value = b.Level;
    }
}
