using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DinamikAda.Core;
using DinamikAda.Services;

namespace DinamikAda.UI.Mac;

/// <summary>
/// Klavye odağı alan büyük yüzeylerin ortak davranışı (arama ve uygulama ekranı): açılınca öne gelir,
/// Esc ile veya başka bir yere tıklayınca kapanır.
/// </summary>
internal abstract class OverlayWindow : Window
{
    private static readonly DependencyProperty AlphaProperty = DependencyProperty.Register("Alpha", typeof(double), typeof(OverlayWindow),
        new PropertyMetadata(1.0, (d, e) => Desktop.SetAlpha(((OverlayWindow)d).Handle, (double)e.NewValue)));

    private readonly bool _opaque;
    private bool _closing;

    /// <param name="opaque">Ekranı tamamen kaplayan yüzey. Ekran kartıyla çizilir, kayarken takılmaz.</param>
    protected OverlayWindow(MacShell shell, MonitorInfo monitor, Backdrop backdrop, bool opaque = false)
    {
        (Shell, Monitor, Backdrop, _opaque) = (shell, monitor, backdrop, opaque);
        Dark = opaque || MacStyle.IsDark; // Tam ekran yüzeyde yazılar duvar kâğıdının üstünde hep beyazdır.
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = !opaque;
        Background = opaque ? Brushes.Black : null;
        ShowInTaskbar = false;
        Topmost = true;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top) = (monitor.X, monitor.Y);
        Resources = MacStyle.Resources(Dark);
        Deactivated += (_, _) => Dismiss();
        PreviewKeyDown += (_, e) => Safe.Run("Tuş", () => OnKey(e));
    }

    protected MacShell Shell { get; }
    public MonitorInfo Monitor { get; }
    protected Backdrop Backdrop { get; }
    protected bool Dark { get; }
    public nint Handle => new WindowInteropHelper(this).Handle;

    /// <summary>Ekran pikseli olarak pencerenin yeri.</summary>
    protected abstract Int32Rect Bounds { get; }

    /// <summary>İmlecin duracağı yazı alanı.</summary>
    protected abstract IInputElement FocusTarget { get; }

    public void Open()
    {
        Show();
        Desktop.Activate(Handle);
        Activate();
        Keyboard.Focus(FocusTarget);
        if (_opaque) BeginAnimation(AlphaProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        OnOpened();
    }

    protected virtual void OnOpened() { }

    public void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        IsHitTestVisible = false;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(_opaque ? 160 : 120));
        fade.Completed += (_, _) => Close();
        if (_opaque) BeginAnimation(AlphaProperty, fade);
        else (Content as UIElement)?.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Yerine başka bir yüzey açılacaksa. Solarak kapansaydı odak, kapanış anında yeni yüzeyden alınırdı.</summary>
    public void CloseNow()
    {
        _closing = true;
        Close();
    }

    protected virtual void OnKey(KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Dismiss();
    }

    /// <summary>Pencere kapandıktan sonra çalıştırır ki açılan uygulama öne gelebilsin.</summary>
    protected void Leave(Action then)
    {
        Dismiss();
        Ui.Post(() => Safe.Run("Seçileni açma", then));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        if (_opaque) Desktop.SetAlpha(source.Handle, 0); // İlk karede siyah görünmesin.
        else source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;
        source.AddHook(Hook);
        Place();
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == Native.WM_DPICHANGED) Ui.Post(Place);
        return 0;
    }

    private void Place()
    {
        if (Handle == 0) return;
        var b = Bounds;
        Native.Place(Handle, b.X, b.Y, b.Width, b.Height);
    }
}
