using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Mac;

/// <summary>Buzlu camlı, yuvarlak köşeli, odağı çalmayan açılır yüzey. Menüler ve Denetim Merkezi bunu kullanır.</summary>
internal sealed class MacPopup : Window
{
    internal const double Shadow = 30;
    private readonly MonitorInfo _monitor;
    private readonly Backdrop _backdrop;
    private readonly Border _glass;
    private Int32Rect _bounds;
    private bool _closing;

    public MacPopup(FrameworkElement content, MonitorInfo monitor, Backdrop backdrop, bool dark, double radius = 10)
    {
        _monitor = monitor;
        _backdrop = backdrop;
        Body = content;
        Title = "Dinamik Ada";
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
        Resources = MacStyle.Resources(dark);

        var corner = new CornerRadius(radius);
        _glass = new Border { CornerRadius = corner };
        var layers = new Grid
        {
            Margin = new Thickness(Shadow),
            Children =
            {
                // Gölge ayrı bir yüzeyde durur ki efekt yazıları bulanıklaştırmasın.
                new Border
                {
                    CornerRadius = corner, Background = Brushes.Black, Margin = new Thickness(1), IsHitTestVisible = false,
                    Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 7, Direction = 270, Opacity = dark ? 0.55 : 0.32, RenderingBias = RenderingBias.Performance },
                },
                _glass,
                new Border
                {
                    CornerRadius = corner, Background = MacStyle.Tint(dark), BorderBrush = MacStyle.OuterLine(dark), BorderThickness = new Thickness(0.5),
                    Child = new Border { CornerRadius = new CornerRadius(radius - 0.5), BorderBrush = MacStyle.InnerLine(dark), BorderThickness = new Thickness(0.5), Child = content },
                },
            },
        };
        Root = new Grid { Children = { layers } };
        Content = Root;
    }

    public FrameworkElement Body { get; }
    public Grid Root { get; }

    /// <summary>Tuşla gezinme. İşlenen tuş öndeki uygulamaya gitmez.</summary>
    public Func<int, bool>? KeyPressed { get; set; }

    /// <summary>Ölçer, yerini sorar ve gösterir. Yer ekran pikseli olarak verilir, ekranın dışına taşmaz.</summary>
    public void ShowAt(Func<Size, Point> place)
    {
        Layout(place);
        Show();
        // İlk ölçüm ana ekranın ölçeğiyle yapılır; yazı genişliği asıl ekranda birkaç piksel farklı olabilir.
        Layout(place);
    }

    /// <summary>İçerik değişince boyutu yeniden hesaplar.</summary>
    public void Layout(Func<Size, Point> place)
    {
        Invalidate(Root);
        Root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = new Size(Math.Ceiling(Root.DesiredSize.Width), Math.Ceiling(Root.DesiredSize.Height));
        var scale = _monitor.Scale;
        var body = new Size((size.Width - Shadow * 2) * scale, (size.Height - Shadow * 2) * scale);
        var at = place(body);
        var gap = 6 * scale;
        at.X = Math.Clamp(at.X, _monitor.X + gap, Math.Max(_monitor.X + gap, _monitor.X + _monitor.Width - body.Width - gap));
        at.Y = Math.Clamp(at.Y, _monitor.Y, Math.Max(_monitor.Y, _monitor.Y + _monitor.Height - body.Height - gap));
        _glass.Background = _backdrop.Brush(new Rect(at, body));
        (Width, Height) = (size.Width, size.Height);
        _bounds = new Int32Rect((int)Math.Round(at.X - Shadow * scale), (int)Math.Round(at.Y - Shadow * scale), (int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale));
        Place();
    }

    private static void Invalidate(DependencyObject item)
    {
        (item as UIElement)?.InvalidateMeasure();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(item); i++) Invalidate(VisualTreeHelper.GetChild(item, i));
    }

    public bool Contains(Native.POINT p)
    {
        var margin = (int)(Shadow * _monitor.Scale);
        return p.X >= _bounds.X + margin && p.X < _bounds.X + _bounds.Width - margin && p.Y >= _bounds.Y + margin && p.Y < _bounds.Y + _bounds.Height - margin;
    }

    public void Dismiss(bool fade)
    {
        if (_closing) return;
        _closing = true;
        IsHitTestVisible = false;
        if (!fade)
        {
            Close();
            return;
        }

        var animation = new DoubleAnimation(0, TimeSpan.FromMilliseconds(130));
        animation.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, animation);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;
        source.AddHook(Hook);
        Native.MakeOverlay(source.Handle);
        Place();
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == Native.WM_DPICHANGED) Ui.Post(Place);
        if (message != Native.WM_MOUSEACTIVATE) return 0;
        handled = true;
        return Native.MA_NOACTIVATE;
    }

    private void Place()
    {
        if (new WindowInteropHelper(this).Handle is var hwnd and not 0) Native.Place(hwnd, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height);
    }
}

/// <summary>Aynı anda tek açılır yüzey olmasını, dışarı tıklayınca ve Esc ile kapanmasını sağlar.</summary>
internal sealed class PopupHost : IDisposable
{
    private readonly Desktop.HookProc _mouseProc, _keyProc; // Alan olarak tutulmazsa çöp toplayıcı geri çağrıyı silebilir.
    private nint _mouse, _keys;
    private MacPopup? _popup;
    private Func<Native.POINT, bool>? _ownerHit;
    private Backdrop? _screen;
    private nint _screenMonitor;

    public PopupHost() => (_mouseProc, _keyProc) = (OnMouse, OnKey);

    /// <summary>Açık yüzeyi kimin açtığı. Menü çubuğu hangi başlığın vurgulanacağını buradan bilir.</summary>
    public object? Owner { get; private set; }
    public bool IsOpen => _popup is not null;
    public DateTime ClosedAt { get; private set; }

    public event Action? Changed;

    /// <param name="ownerHit">Bu noktaya basılınca kendiliğinden kapanma, sahibi karar versin.</param>
    public MacPopup Open(object owner, FrameworkElement content, MonitorInfo monitor, Func<Size, Point> place, Func<Native.POINT, bool>? ownerHit = null, double radius = 10)
    {
        // Menüden menüye geçerken ilk görüntü kullanılır, yoksa kapanan menü yenisinin arkasında görünürdü.
        if (_screen is null || _screenMonitor != monitor.Handle) (_screen, _screenMonitor) = (Backdrop.FromScreen(monitor), monitor.Handle);
        _popup?.Dismiss(false);
        var popup = new MacPopup(content, monitor, _screen, MacStyle.IsDark, radius);
        (_popup, Owner, _ownerHit) = (popup, owner, ownerHit);
        popup.ShowAt(place);
        if (_mouse == 0) _mouse = Desktop.SetWindowsHookExW(14, _mouseProc, Desktop.Module, 0);
        if (_keys == 0) _keys = Desktop.SetWindowsHookExW(13, _keyProc, Desktop.Module, 0);
        Changed?.Invoke();
        return popup;
    }

    public void Close()
    {
        if (_popup is not { } popup) return;
        (_popup, Owner, _ownerHit, _screen) = (null, null, null, null);
        ClosedAt = DateTime.UtcNow;
        Unhook();
        popup.Dismiss(true);
        Changed?.Invoke();
    }

    public void Dispose()
    {
        Unhook();
        _popup?.Dismiss(false);
        _popup = null;
    }

    private void Unhook()
    {
        if (_mouse != 0) Desktop.UnhookWindowsHookEx(_mouse);
        if (_keys != 0) Desktop.UnhookWindowsHookEx(_keys);
        (_mouse, _keys) = (0, 0);
    }

    private nint OnMouse(int code, nint wParam, nint lParam)
    {
        // Sol, sağ ve orta tuşun basılması.
        if (code >= 0 && wParam is 0x201 or 0x204 or 0x207 && _popup is { } popup)
        {
            var point = Marshal.PtrToStructure<Native.POINT>(lParam);
            if (!popup.Contains(point) && _ownerHit?.Invoke(point) != true) Ui.Post(() => { if (_popup == popup) Close(); });
        }

        return Desktop.CallNextHookEx(0, code, wParam, lParam);
    }

    private nint OnKey(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && _popup is { } popup && wParam is 0x100 or 0x104)
        {
            var key = Marshal.ReadInt32(lParam);
            if (key == 0x1B)
            {
                Ui.Post(Close);
                return 1;
            }

            if (popup.KeyPressed?.Invoke(key) == true) return 1;
        }

        return Desktop.CallNextHookEx(0, code, wParam, lParam);
    }
}
