using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Mac;

internal enum DockKind { App, Launchpad, Line, Downloads, Trash }

internal sealed class DockItem(DockKind kind, string key, string target, string name)
{
    public DockKind Kind { get; } = kind;
    public string Key { get; } = key;
    public string Target { get; } = target;
    public string Name { get; set; } = name;
    public ImageSource? Icon { get; set; }
    public DockPin? Pin { get; set; }
    public bool IsExplorer { get; init; }
    public List<nint> Windows { get; set; } = [];

    /// <summary>Eklenirken 0'dan 1'e büyür, kaldırılırken küçülür.</summary>
    public double Grow { get; set; }
    public bool Leaving { get; set; }

    /// <summary>Açılırken zıplamanın başladığı an.</summary>
    public TimeSpan? Bounce { get; set; }
    public bool CanMove => Pin is not null;
}

/// <summary>Dock'un çizimi: buzlu cam zemin, büyüyen simgeler, açık uygulama noktaları ve ad balonu.</summary>
internal sealed class DockView : FrameworkElement
{
    private const double BottomGap = 5, BounceSeconds = 0.62, BounceLimit = 8;
    private static readonly Pen[] Shadows = [.. Enumerable.Range(0, 7).Select(i => Frozen(new Pen(Theme.Brush(Color.FromArgb(7, 0, 0, 0)), 3 + i * 4) { LineJoin = PenLineJoin.Round }))];

    private DockCell[] _cells = [];

    public DockView() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

    /// <summary>Bir birime düşen ekran pikseli. Ekran görüntüsü araçları elle verir.</summary>
    internal double? Density { get; set; }

    public List<DockItem> Items { get; } = [];
    public double Size { get; set; } = 52;
    public double Max { get; set; } = 1.5;
    public bool Dark { get; set; }

    /// <summary>0: büyütme yok, 1: tam büyütme.</summary>
    public double Magnify { get; set; }
    public double? Pointer { get; set; }

    /// <summary>Aşağı kayma (otomatik gizleme).</summary>
    public double Slide { get; set; }
    public DockItem? Hover { get; set; }
    public TimeSpan Now { get; set; }

    /// <summary>Verilen alan (öğenin kendi birimi) için buzlu cam fırçası.</summary>
    public Func<Rect, Brush>? Glass { get; set; }

    private double Pad => Math.Round(Size * 0.11) + 1;
    public double PlateHeight => Size + Pad * 2;
    public double Thickness => PlateHeight + BottomGap * 2;
    public Rect Plate { get; private set; }

    public double RestWidth => Items.Sum(Width) + Pad * 2;

    /// <summary>En geniş halinde pencerenin ne kadar yer istediği.</summary>
    public Size Room => new(Math.Ceiling(Items.Sum(FullWidth) + Pad * 2 + Size * (Max - 1) * 5.4 + 160), Math.Ceiling(PlateHeight + BottomGap + Size * (Max - 1) + Size * 0.5 + 40));

    public void Arrange()
    {
        _cells = DockLayout.Arrange([.. Items.Select(Width)], [.. Items.Select(i => i.Kind != DockKind.Line)], Size, 1 + (Max - 1) * Magnify, Pointer);
        var (left, right) = _cells.Length == 0 ? (0, 0) : (_cells[0].Left, _cells[^1].Left + _cells[^1].Width);
        Plate = new Rect(ActualWidth / 2 + left - Pad, ActualHeight - BottomGap - PlateHeight + Slide, Math.Max(1, right - left + Pad * 2), PlateHeight);
    }

    public DockItem? At(Point point)
    {
        if (point.Y > Plate.Bottom + BottomGap) return null;
        for (var i = 0; i < _cells.Length; i++)
        {
            var x = ActualWidth / 2 + _cells[i].Left;
            if (point.X >= x && point.X < x + _cells[i].Width && point.Y >= Plate.Bottom - Pad - Size * _cells[i].Scale - 4) return Items[i].Kind == DockKind.Line ? null : Items[i];
        }

        return null;
    }

    public Rect Bounds(DockItem item)
    {
        var index = Items.IndexOf(item);
        if (index < 0 || index >= _cells.Length) return Plate;
        var cell = _cells[index];
        var size = Size * cell.Scale * item.Grow;
        return new Rect(ActualWidth / 2 + cell.Center - size / 2, Plate.Bottom - Pad - size, size, size);
    }

    public bool IsBouncing(DockItem item) => item.Bounce is { } start && (Now - start).TotalSeconds < BounceLimit;

    /// <summary>Uygulama açıldıysa yarım kalan zıplama yere inene kadar sürer.</summary>
    public void StopBounce(DockItem item)
    {
        if (item.Bounce is not { } start) return;
        var phase = (Now - start).TotalSeconds % BounceSeconds;
        if (phase < 0.03 || phase > BounceSeconds - 0.03 || !IsBouncing(item)) item.Bounce = null;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Arrange();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_cells.Length != Items.Count) Arrange();
        var radius = PlateHeight * 0.32;
        var plate = new RectangleGeometry(Plate, radius, radius);
        foreach (var pen in Shadows) dc.DrawGeometry(null, pen, plate);
        dc.DrawGeometry(Glass?.Invoke(Plate) ?? Brushes.Gray, null, plate);
        dc.DrawGeometry(Theme.Brush(Dark ? Color.FromArgb(0x7A, 0x24, 0x24, 0x28) : Color.FromArgb(0x78, 0xF4, 0xF4, 0xF7)), new Pen(MacStyle.OuterLine(Dark), 0.8), plate);
        var inner = Rect.Inflate(Plate, -0.9, -0.9);
        dc.DrawRoundedRectangle(null, new Pen(Theme.Brush(Color.FromArgb((byte)(Dark ? 0x38 : 0x88), 0xFF, 0xFF, 0xFF)), 1), inner, radius - 0.9, radius - 0.9);

        var ink = Dark ? Colors.White : Colors.Black;
        var density = Density ?? VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (var i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            if (item.Kind == DockKind.Line)
            {
                var x = ActualWidth / 2 + _cells[i].Center;
                dc.DrawLine(new Pen(Theme.Brush(MacStyle.WithAlpha(ink, 0x40)), 1), new Point(x, Plate.Top + PlateHeight * 0.18), new Point(x, Plate.Bottom - PlateHeight * 0.18));
                continue;
            }

            var box = Bounds(item);
            if (box.Width < 1) continue;
            if (item.Windows.Count > 0)
                dc.DrawEllipse(Theme.Brush(MacStyle.WithAlpha(ink, Dark ? 0xD0 : 0xB0)), null, new Point(box.X + box.Width / 2, Plate.Bottom - Pad * 0.46), 1.9, 1.9);
            if (IsBouncing(item))
            {
                var phase = (Now - item.Bounce!.Value).TotalSeconds % BounceSeconds / BounceSeconds;
                box.Y -= 4 * phase * (1 - phase) * Size * 0.5;
            }

            if (item.Icon is BitmapSource picture && Magnify == 0 && item.Grow == 1 && !IsBouncing(item))
            {
                // Dururken tam piksele oturur, böylece bulanıklaşmaz.
                var pixels = (int)Math.Round(box.Width * density);
                dc.DrawImage(IconService.Sharp(picture, pixels), new Rect(Math.Round(box.X * density) / density, Math.Round(box.Y * density) / density, pixels / density, pixels / density));
            }
            else if (item.Icon is { } icon) dc.DrawImage(icon, box);
            else dc.DrawGeometry(Theme.Brush(MacStyle.WithAlpha(ink, 0x18)), null, MacStyle.Squircle(Rect.Inflate(box, -box.Width * 0.05, -box.Height * 0.05)));
        }

        if (Hover is { } hover && Items.Contains(hover)) Label(dc, hover.Name, Bounds(hover));
    }

    /// <summary>Simgenin üstündeki ad balonu ve küçük oku.</summary>
    private void Label(DrawingContext dc, string name, Rect box)
    {
        var text = new FormattedText(name, Loc.Culture, FlowDirection.LeftToRight, new Typeface(MacStyle.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            13, Dark ? Brushes.White : Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = 260, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        var width = text.WidthIncludingTrailingWhitespace + 22;
        var (center, bottom) = (box.X + box.Width / 2, box.Y - 12);
        var bubble = new RectangleGeometry(new Rect(center - width / 2, bottom - 25, width, 25), 6, 6);
        var arrow = new PathGeometry([new PathFigure(new Point(center - 7, bottom - 0.5), [new PolyLineSegment([new Point(center, bottom + 6), new Point(center + 7, bottom - 0.5)], true)], true)]);
        var shape = new CombinedGeometry(GeometryCombineMode.Union, bubble, arrow);
        dc.DrawGeometry(Theme.Brush(Dark ? Color.FromArgb(0xF0, 0x2E, 0x2E, 0x32) : Color.FromArgb(0xF0, 0xF4, 0xF4, 0xF6)), new Pen(Theme.Brush(Color.FromArgb(0x38, 0, 0, 0)), 0.8), shape);
        dc.DrawText(text, new Point(center - text.WidthIncludingTrailingWhitespace / 2, bottom - 21.5));
    }

    private double FullWidth(DockItem item) => item.Kind == DockKind.Line ? Size * 0.34 : Size * 1.05 + 1;

    private new double Width(DockItem item) => FullWidth(item) * item.Grow;

    private static Pen Frozen(Pen pen)
    {
        pen.Freeze();
        return pen;
    }
}

/// <summary>Ekranın altındaki Dock penceresi: öğe listesi, tıklamalar, sıralama ve animasyon döngüsü.</summary>
internal sealed class DockWindow : Window
{
    private const int BarMessage = 0x8000 + 72;
    private readonly MacShell _shell;
    private readonly WindowTracker _tracker = new();
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Spring _magnify = new(0, 0.005) { Response = 0.22, Damping = 1 }, _slide = new(0) { Response = 0.34, Damping = 1 };
    private Desktop.AppBar? _bar;
    private Native.RECT _rect;
    private Backdrop? _backdrop;
    private TimeSpan _last;
    private bool _animating, _closed, _over, _peeking, _trashFull, _iconsDark = MacStyle.IsDark;
    private DockItem? _pressed;
    private Point _pressedAt;
    private bool _dragging;

    public DockWindow(MacShell shell, MonitorInfo monitor)
    {
        _shell = shell;
        Monitor = monitor;
        Title = "Dock";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top) = (monitor.X, monitor.Y);
        View.Glass = area => _backdrop?.Brush(Screen(area)) ?? (Brush)Brushes.Gray;
        // Gizliyken Dock'u geri çağırmak için ekranın en altında neredeyse görünmez bir şerit.
        Edge = new System.Windows.Controls.Border { Height = 2, VerticalAlignment = VerticalAlignment.Bottom, Background = Theme.Brush(Color.FromArgb(1, 0, 0, 0)), Visibility = Visibility.Collapsed };
        Root = new System.Windows.Controls.Grid { Children = { Edge, View } };
        Content = Root;

        _watch.Tick += (_, _) => Safe.Run("Dock fare izleme", Track);
        Root.MouseMove += (_, e) => OnMove(e.GetPosition(View));
        Root.MouseLeftButtonDown += OnDown;
        Root.MouseLeftButtonUp += OnUp;
        Root.MouseRightButtonUp += (_, e) => OpenMenu(View.At(e.GetPosition(View)));
        shell.Popups.Changed += OnPopup;
        Build();
    }

    public MonitorInfo Monitor { get; private set; }
    public DockView View { get; } = new();
    public System.Windows.Controls.Grid Root { get; }
    private System.Windows.Controls.Border Edge { get; }
    public nint Handle => new WindowInteropHelper(this).Handle;
    private Settings S => _shell.Island.Settings;
    private bool MenuOpen => _shell.Popups.Owner == this;
    private bool Hidden => _peeking || (S.DockAutoHide && !_over && !MenuOpen);

    public void ApplySettings()
    {
        ApplyTheme();
        Fit();
        Place();
        Update();
        Animate();
    }

    public void Wall(Backdrop backdrop)
    {
        _backdrop = backdrop;
        ApplyTheme();
        View.InvalidateVisual();
    }

    private void ApplyTheme()
    {
        View.Dark = MacStyle.IsDark;
        if (_iconsDark == View.Dark) return;
        _iconsDark = View.Dark;
        ReloadIcons();
        // Windows yeni temanın simgelerini hemen hazırlamayabilir, kısa süre sonra bir kez daha bakılır.
        Safe.Forget("Tema simgeleri", async () =>
        {
            await Task.Delay(2500);
            if (!_closed) ReloadIcons();
        });
    }

    private void ReloadIcons()
    {
        IconService.Reset();
        foreach (var item in View.Items) LoadIcon(item);
    }

    /// <summary>Bildirim alanına bakılırken Dock çekilir ki görev çubuğunu örtmesin.</summary>
    public void Peek(bool on)
    {
        _peeking = on;
        Animate();
    }

    /// <summary>Açık pencereleri okur, sabitlenmemiş uygulamaları ekler, kapananları kaldırır.</summary>
    public void Update() => Apply(_tracker.Read());

    internal void Apply(List<(AppInfo App, List<nint> Windows)> apps)
    {
        var changed = false;
        var seen = new HashSet<DockItem>();
        foreach (var (app, windows) in apps)
        {
            var item = View.Items.FirstOrDefault(i => i.Kind == DockKind.App && Matches(i, app));
            if (item is null)
            {
                item = new DockItem(DockKind.App, app.Key, app.LaunchTarget, app.Name);
                View.Items.Insert(View.Items.FindIndex(i => i.Kind == DockKind.Line), item);
                LoadIcon(item);
                changed = true;
            }

            seen.Add(item);
            if (item.Leaving) (item.Leaving, changed) = (false, true);
            if (!item.Windows.SequenceEqual(windows)) (item.Windows, changed) = (windows, true);
        }

        foreach (var item in View.Items.Where(i => i.Kind == DockKind.App && !seen.Contains(i)))
        {
            if (item.Windows.Count > 0) (item.Windows, changed) = ([], true);
            if (item.Pin is null && !item.IsExplorer && !item.Leaving) (item.Leaving, changed) = (true, true);
        }

        if (!changed) return;
        Fit();
        Place();
        Animate();

        static bool Matches(DockItem item, AppInfo app) => item.IsExplorer ? app.IsExplorer : item.Pin?.Matches(app.Key) ?? item.Key.Equals(app.Key, StringComparison.OrdinalIgnoreCase);
    }

    public void OnSecond()
    {
        Update();
        if (RecycleBin.HasItems is var full && full == _trashFull) return;
        _trashFull = full;
        IconService.Forget(RecycleBin.Target);
        if (View.Items.FirstOrDefault(i => i.Kind == DockKind.Trash) is { } trash) LoadIcon(trash);
    }

    /// <summary>Animasyonları beklemeden son hale getirir (ekran görüntüsü için).</summary>
    internal void Snap(double? pointer)
    {
        StopAnimation(); // Bekleyen kare büyütmeyi geri almasın.
        foreach (var item in View.Items) item.Grow = 1;
        View.Items.RemoveAll(i => i.Leaving);
        Fit();
        View.Pointer = pointer;
        View.Magnify = pointer is null ? 0 : 1;
        View.Arrange();
        if (pointer is { } x) View.Hover = View.At(new Point(View.ActualWidth / 2 + x, View.Plate.Bottom - View.PlateHeight / 2));
        View.InvalidateVisual();
    }

    internal void OpenMenuAt(int index) => OpenMenu(View.Items[index]);

    /// <summary>Geliştirici araçları için imleci bir öğenin üstündeymiş gibi gösterir.</summary>
    internal void Point(int index)
    {
        View.Magnify = 0;
        View.Pointer = null;
        View.Arrange();
        var box = View.Bounds(View.Items[index]);
        _fake = true;
        OnMove(new Point(box.X + box.Width / 2, box.Y + box.Height / 2));
    }

    private bool _fake;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        if (!S.HardwareRendering) source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;
        source.AddHook(Hook);
        Native.MakeOverlay(source.Handle);
        _bar = new Desktop.AppBar(source.Handle, Desktop.Edge.Bottom, BarMessage);
        Place();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _watch.Stop();
        StopAnimation();
        _shell.Popups.Changed -= OnPopup;
        _bar?.Dispose();
        base.OnClosed(e);
    }

    // Öğeler

    private void Build()
    {
        var items = View.Items;
        items.Add(new DockItem(DockKind.App, "explorer", "explorer.exe", Loc.T("Dosya Gezgini", "File Explorer")) { IsExplorer = true });
        items.Add(new DockItem(DockKind.Launchpad, "launchpad", "", Loc.T("Uygulamalar", "Launchpad")) { Icon = LaunchpadIcon() });
        foreach (var pin in S.DockPins ?? []) items.Add(new DockItem(DockKind.App, pin.Key, pin.Target, pin.Name) { Pin = pin });
        items.Add(new DockItem(DockKind.Line, "-", "", ""));
        items.Add(new DockItem(DockKind.Downloads, "downloads", "shell:Downloads", Loc.T("İndirilenler", "Downloads")));
        items.Add(new DockItem(DockKind.Trash, "trash", RecycleBin.Target, Loc.T("Çöp Sepeti", "Trash")));
        foreach (var item in items)
        {
            item.Grow = 1;
            LoadIcon(item);
        }

        _trashFull = RecycleBin.HasItems;
        Fit();
    }

    private void LoadIcon(DockItem item)
    {
        if (item.Kind is DockKind.Line or DockKind.Launchpad) return;
        var target = item.IsExplorer ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe") : Runnable(item);
        IconService.Load(target, icon =>
        {
            item.Icon = icon ?? item.Icon;
            View.InvalidateVisual();
        }, item.Kind == DockKind.App);
    }

    /// <summary>Görev çubuğundan kaldırılınca kısayol dosyası silinir, o zaman programın kendisi açılır.</summary>
    private static string Runnable(DockItem item) =>
        item.Kind == DockKind.App && item.Target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && !File.Exists(item.Target) ? item.Key : item.Target;

    private void Launch(DockItem item, bool bounce = true)
    {
        if (bounce)
        {
            item.Bounce = _clock.Elapsed;
            Animate();
        }

        Shell.Open(Runnable(item));
    }

    private void Click(DockItem item)
    {
        switch (item.Kind)
        {
            case DockKind.Launchpad: _shell.OpenLaunchpad(Monitor); return;
            case DockKind.Downloads or DockKind.Trash: Launch(item, false); return;
        }

        var windows = item.Windows.Where(Desktop.IsWindow).ToList();
        if (windows.Count == 0)
        {
            Launch(item);
            return;
        }

        // Öndeki uygulamanın simgesine basmak onu gizler, ikinci basış geri getirir.
        if (windows.Contains(_shell.ActiveApp.Window) && !Native.IsIconic(_shell.ActiveApp.Window) && Native.GetForegroundWindow() == _shell.ActiveApp.Window)
            foreach (var window in windows) Desktop.Minimize(window);
        else Desktop.Activate(windows.FirstOrDefault(w => !Native.IsIconic(w), windows[0]));
    }

    private IEnumerable<MenuEntry> Menu(DockItem? item)
    {
        if (item is null)
        {
            yield return new(S.DockAutoHide ? Loc.T("Gizlemeyi Kapat", "Turn Hiding Off") : Loc.T("Gizlemeyi Aç", "Turn Hiding On"), () => _shell.Island.Store.Update(s => s.DockAutoHide = !s.DockAutoHide));
            yield return new(S.DockMagnify > 1 ? Loc.T("Büyütmeyi Kapat", "Turn Magnification Off") : Loc.T("Büyütmeyi Aç", "Turn Magnification On"), () => _shell.Island.Store.Update(s => s.DockMagnify = s.DockMagnify > 1 ? 1 : 1.5));
            yield return MenuEntry.Line;
            if (_shell.Taskbar.IsHidden) yield return new(Loc.T("Bildirim Alanını Göster", "Show System Tray"), _shell.Taskbar.Peek);
            yield return new(Loc.T("Dock Ayarları…", "Dock Settings…"), _shell.OpenSettings);
            yield break;
        }

        foreach (var window in item.Windows.Take(12))
            yield return new(Desktop.Title(window), () => Desktop.Activate(window)) { Checked = window == _shell.ActiveApp.Window };
        if (item.Windows.Count > 0) yield return MenuEntry.Line;
        yield return new(item.Windows.Count > 0 ? Loc.T("Yeni Pencere", "New Window") : Loc.T("Aç", "Open"), item.Kind == DockKind.Launchpad ? () => _shell.OpenLaunchpad(Monitor) : () => Launch(item, item.Kind == DockKind.App && item.Windows.Count == 0));
        if (item.Kind == DockKind.Trash && _trashFull) yield return new(Loc.T("Çöp Sepetini Boşalt…", "Empty Trash…"), RecycleBin.Empty);
        if (item.Kind != DockKind.App || item.IsExplorer) yield break;
        yield return MenuEntry.Line;
        yield return new(Loc.T("Dock'ta Tut", "Keep in Dock"), () => TogglePin(item)) { Checked = item.Pin is not null };
        if (File.Exists(item.Key)) yield return new(Loc.T("Dosya Gezgini'nde Göster", "Show in File Explorer"), () => Shell.Reveal(item.Key));
        if (item.Windows.Count == 0) yield break;
        yield return MenuEntry.Line;
        yield return new(Loc.T("Gizle", "Hide"), () =>
        {
            foreach (var window in item.Windows) Desktop.Minimize(window);
        });
        yield return new(Loc.T("Çık", "Quit"), () =>
        {
            foreach (var window in item.Windows) Desktop.PostMessageW(window, Desktop.WM_CLOSE, 0, 0);
        });
    }

    private DockItem? Find(string key) => View.Items.FirstOrDefault(i => i.Kind == DockKind.App && !i.Leaving && (i.Pin?.Matches(key) ?? i.Key.Equals(key, StringComparison.OrdinalIgnoreCase)));

    public bool IsPinned(string key) => Find(key)?.Pin is not null;

    /// <summary>Uygulama ekranından Dock'a ekler veya kaldırır.</summary>
    public void SetPin(DockPin pin, bool on)
    {
        if (on == IsPinned(pin.Key)) return;
        var item = Find(pin.Key);
        if (item is null)
        {
            item = new DockItem(DockKind.App, pin.Key, pin.Target, pin.Name);
            View.Items.Add(item); // Yerine TogglePin koyar.
            LoadIcon(item);
        }

        TogglePin(item);
        Fit();
        Place();
    }

    private void TogglePin(DockItem item)
    {
        if (item.Pin is null)
        {
            item.Pin = new DockPin { Key = item.Key, Target = item.Target, Name = item.Name };
            // Sabitlenenler önde, yalnızca açık olanlar arkada durur.
            View.Items.Remove(item);
            View.Items.Insert(View.Items.FindLastIndex(i => i.CanMove || i.Kind == DockKind.Launchpad) + 1, item);
        }
        else
        {
            item.Pin = null;
            item.Leaving = item.Windows.Count == 0;
        }

        SavePins();
        Animate();
    }

    private void SavePins() => _shell.Island.Store.Update(s => s.DockPins = [.. View.Items.Where(i => i.Pin is not null).Select(i => i.Pin!)]);

    // Fare

    private void OnMove(Point at)
    {
        // Gölge de fare olayı üretir. Orada büyüyüp hemen küçülmek Dock'u sarsardı.
        if (!_fake && !_dragging && !MenuOpen && !IsOver(at))
        {
            if (_over) Leave();
            return;
        }

        if (!_over)
        {
            _over = true;
            _watch.Start();
        }

        if (_pressed is { } pressed && !_dragging && pressed.CanMove && Math.Abs(at.X - _pressedAt.X) > 8)
        {
            _dragging = true;
            Root.CaptureMouse();
        }

        if (_dragging && _pressed is { } moved)
        {
            Reorder(moved, at.X);
            return;
        }

        if (MenuOpen) return;
        View.Pointer = at.X - View.ActualWidth / 2;
        View.Hover = View.At(at);
        Animate();
    }

    /// <summary>Sürüklenen simge, imlecin geçtiği komşusuyla yer değiştirir.</summary>
    private void Reorder(DockItem item, double x)
    {
        View.Pointer = x - View.ActualWidth / 2;
        View.Hover = null;
        var from = View.Items.IndexOf(item);
        var over = View.Items.FindIndex(i => i != item && i.CanMove && View.Bounds(i) is var b && x > b.X + b.Width * 0.25 && x < b.Right - b.Width * 0.25);
        if (over >= 0)
        {
            View.Items.RemoveAt(from);
            View.Items.Insert(over, item);
        }

        Animate();
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        _pressedAt = e.GetPosition(View);
        _pressed = View.At(_pressedAt);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        var (pressed, dragged) = (_pressed, _dragging);
        (_pressed, _dragging) = (null, false);
        Root.ReleaseMouseCapture();
        if (dragged) SavePins();
        else if (pressed is not null && View.At(e.GetPosition(View)) == pressed) Safe.Run("Dock tıklama", () => Click(pressed));
    }

    private void Track()
    {
        if (_fake || _dragging || MenuOpen || !Native.GetCursorPos(out var p) || PresentationSource.FromVisual(View) is null) return;
        if (!IsOver(View.PointFromScreen(new Point(p.X, p.Y)))) Leave();
    }

    /// <summary>Fare Dock'un üstünde mi? Gölge sayılmaz.</summary>
    private bool IsOver(Point at)
    {
        var plate = View.Plate;
        plate.Inflate(2, 0);
        return (plate.Contains(new Point(at.X, Math.Min(at.Y, plate.Bottom - 1))) && at.Y >= plate.Top) || View.At(at) is not null
               || (Edge.Visibility == Visibility.Visible && at.Y >= View.ActualHeight - 3 && Math.Abs(at.X - View.ActualWidth / 2) < View.ActualWidth / 2);
    }

    /// <summary>Geliştirici araçları için: fare olayı verilen noktaya gelmiş gibi davranır, Dock'un büyüyüp büyümeyeceğini döner.</summary>
    internal bool Touch(Point at)
    {
        OnMove(at);
        return _over;
    }

    internal void Leave()
    {
        _fake = false;
        _over = false;
        _pressed = null;
        _watch.Stop();
        View.Hover = null;
        Animate();
    }

    private void OpenMenu(DockItem? item)
    {
        View.Hover = null;
        var box = item is null ? View.Plate : View.Bounds(item);
        var area = Screen(box);
        if (item is null && Native.GetCursorPos(out var p)) area = new Rect(p.X, area.Y, 0, 0);
        var menu = new MacMenu(_shell.Popups, Menu(item), 170);
        var popup = _shell.Popups.Open(this, menu, Monitor, size => new Point(area.X + (area.Width - size.Width) / 2, area.Y - size.Height - 8 * Monitor.Scale));
        popup.KeyPressed = menu.OnKey;
    }

    private void OnPopup()
    {
        if (_over && !MenuOpen) _watch.Start();
        Animate();
    }

    // Yerleşim ve animasyon

    private Rect Screen(Rect area)
    {
        if (PresentationSource.FromVisual(View) is null) return area;
        return new Rect(View.PointToScreen(area.TopLeft), View.PointToScreen(area.BottomRight));
    }

    /// <summary>Simgeler ekrana sığmıyorsa Dock macOS'taki gibi küçülür.</summary>
    private void Fit()
    {
        var width = Monitor.Width / Monitor.Scale;
        View.Max = S.DockMagnify;
        View.Size = S.DockSize;
        var units = View.Items.Sum(i => i.Leaving ? 0 : i.Kind == DockKind.Line ? 0.34 : 1.07) + 0.4;
        View.Size = Math.Max(20, Math.Min(S.DockSize, Math.Floor((width - 40) / units)));
        var room = View.Room;
        (View.Width, View.Height) = (Math.Min(room.Width, width), room.Height);
    }

    private void Place()
    {
        if (_closed || _bar is null) return;
        Monitor = Native.Monitors().FirstOrDefault(m => m.Handle == Monitor.Handle) ?? Monitor;
        var scale = Monitor.Scale;
        if (S.DockAutoHide)
        {
            _bar.Dispose();
            _rect = new Native.RECT { Left = Monitor.X, Right = Monitor.X + Monitor.Width, Bottom = Monitor.Y + Monitor.Height };
        }
        else
        {
            _rect = _bar.Reserve(Monitor, (int)Math.Round(View.Thickness * scale));
        }

        var (w, h) = ((int)Math.Round(View.Width * scale), (int)Math.Round(View.Height * scale));
        Native.Place(Handle, Monitor.X + (Monitor.Width - w) / 2, _rect.Bottom - h, w, h);
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        switch (message)
        {
            case Native.WM_MOUSEACTIVATE:
                handled = true;
                return Native.MA_NOACTIVATE;
            case Native.WM_DPICHANGED:
            case BarMessage when wParam == Desktop.AppBarMoved:
                Ui.Post(Place);
                break;
            default:
                // Menü çubuğu açıksa yenilemeyi o yapar.
                if (message == Desktop.ExplorerRestarted && !S.MacMenuBar) Ui.Post(_shell.Rebuild);
                break;
        }

        return 0;
    }

    private void Animate()
    {
        if (_animating || _closed) return;
        _animating = true;
        _last = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopAnimation()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e) => Safe.Run("Dock animasyonu", () =>
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last) return;
        var dt = _last == TimeSpan.Zero ? 1.0 / 60 : Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;

        View.Now = _clock.Elapsed;
        var open = (_over || MenuOpen) && !_dragging && !Hidden;
        _magnify.Target = open && View.Pointer is not null ? 1 : 0;
        _slide.Target = Hidden ? View.PlateHeight + 12 : 0;
        var moving = _magnify.Step(dt) | _slide.Step(dt);
        foreach (var item in View.Items)
        {
            var target = item.Leaving ? 0 : 1;
            if (item.Grow != target)
            {
                item.Grow = Math.Abs(item.Grow - target) < 0.01 ? target : item.Grow + (target - item.Grow) * Math.Min(1, dt * 14);
                moving = true;
            }

            if (item.Bounce is null) continue;
            if (item.Windows.Count > 0 || !View.IsBouncing(item)) View.StopBounce(item);
            moving = true;
        }

        if (View.Items.RemoveAll(i => i.Leaving && i.Grow == 0) > 0)
        {
            Fit();
            Place();
        }

        (View.Magnify, View.Slide) = (_magnify.Value, _slide.Value);
        Edge.Visibility = S.DockAutoHide && !_peeking ? Visibility.Visible : Visibility.Collapsed;
        View.Arrange();
        View.InvalidateVisual();
        if (moving) return;
        if (_magnify.Target == 0) View.Pointer = null;
        StopAnimation();
    });

    /// <summary>Özgün uygulama ızgarası simgesi.</summary>
    private static ImageSource LaunchpadIcon()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xF7, 0xF8, 0xFA), Color.FromRgb(0xD5, 0xD9, 0xE1), 90), null, new Rect(0, 0, 256, 256));
            var colors = new[] { 0xFF5F57, 0xFFBD2E, 0x28C840, 0x0A84FF, 0xBF5AF2, 0xFF9F0A, 0x64D2FF, 0xFF375F, 0x30D158 };
            for (var i = 0; i < 9; i++)
            {
                var color = Color.FromRgb((byte)(colors[i] >> 16), (byte)(colors[i] >> 8), (byte)colors[i]);
                dc.DrawRoundedRectangle(new SolidColorBrush(color), null, new Rect(48 + i % 3 * 58, 48 + i / 3 * 58, 44, 44), 11, 11);
            }
        }

        var bitmap = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return IconService.Tile(bitmap);
    }
}
