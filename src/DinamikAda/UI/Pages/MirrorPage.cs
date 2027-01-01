using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DinamikAda.Core;

namespace DinamikAda.UI.Pages;

/// <summary>Kamera aynası. Kamera yalnızca bu sekme açıkken çalışır.</summary>
public sealed class MirrorPage : Grid, IIslandPage
{
    private readonly IslandController _c;
    private readonly Border _frame = new() { CornerRadius = new CornerRadius(18) };
    private readonly TextBlock _status = Make.Text("TxtDim");

    public MirrorPage(IslandController controller)
    {
        _c = controller;
        var back = new Border { CornerRadius = new CornerRadius(18) };
        back.SetResourceReference(Border.BackgroundProperty, "Surface");
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        _status.TextWrapping = TextWrapping.Wrap;
        _status.TextAlignment = TextAlignment.Center;
        _status.Margin = new Thickness(24);
        _frame.RenderTransformOrigin = new Point(0.5, 0.5);
        _frame.RenderTransform = new ScaleTransform(-1, 1);
        Children.Add(back);
        Children.Add(_status);
        Children.Add(_frame);
    }

    public Size IslandSize => new(480, 316);

    public void Enter()
    {
        _status.Text = Loc.T("Kamera açılıyor…", "Starting camera…");
        _c.Camera.ImageChanged += OnImage;
        _c.Camera.Failed += OnFailed;
        _c.Camera.Start();
    }

    public void Leave()
    {
        _c.Camera.ImageChanged -= OnImage;
        _c.Camera.Failed -= OnFailed;
        _c.Camera.Stop();
        _frame.Background = null;
    }

    private void OnImage() =>
        _frame.Background = _c.Camera.Image is { } image ? new ImageBrush(image) { Stretch = Stretch.UniformToFill } : null;

    private void OnFailed(string message) => _status.Text = message;
}
