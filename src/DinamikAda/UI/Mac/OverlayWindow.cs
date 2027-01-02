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
    private bool _closing;

    protected OverlayWindow(MacShell shell, MonitorInfo monitor, Backdrop backdrop)
    {
        (Shell, Monitor, Backdrop) = (shell, monitor, backdrop);
        Dark = MacStyle.IsDark;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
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
    }

    public void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        IsHitTestVisible = false;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120));
        fade.Completed += (_, _) => Close();
        (Content as UIElement)?.BeginAnimation(OpacityProperty, fade);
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
        source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;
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
