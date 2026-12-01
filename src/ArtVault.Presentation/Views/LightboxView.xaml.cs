using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ArtVault.Presentation.ViewModels;

namespace ArtVault.Presentation.Views;

public partial class LightboxView : UserControl
{
    private Point _dragStart;
    private bool _dragging;

    public LightboxView()
    {
        InitializeComponent();
    }

    private LightboxViewModel? Vm => DataContext as LightboxViewModel;

    private void Root_OnKeyDown(object sender, KeyEventArgs e)
    {
        Vm?.HandleKey(e.Key);
        if (e.Key == Key.Escape)
            e.Handled = true;
    }

    private void Viewport_OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Vm is null) return;
        var pos = e.GetPosition(Viewport);
        Vm.WheelZoom(e.Delta, pos, new Size(Viewport.ActualWidth, Viewport.ActualHeight), GetImageRenderSize());
        e.Handled = true;
    }

    private void Viewport_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Vm is null) return;
        if (Vm.CanPan && e.ClickCount == 1)
        {
            _dragging = true;
            _dragStart = e.GetPosition(Viewport);
            Viewport.CaptureMouse();
            return;
        }

        if (e.ClickCount == 1)
        {
            Vm.ClickZoom(e.GetPosition(Viewport), new Size(Viewport.ActualWidth, Viewport.ActualHeight), GetImageRenderSize());
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Vm is null) return;
        var pos = e.GetPosition(Viewport);
        if (_dragging && Vm.CanPan)
        {
            var delta = pos - _dragStart;
            Vm.PanX += delta.X;
            Vm.PanY += delta.Y;
            _dragStart = pos;
            return;
        }

        Vm.UpdateCursor(pos, new Size(Viewport.ActualWidth, Viewport.ActualHeight), GetImageRenderSize());
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _dragging = false;
        Viewport.ReleaseMouseCapture();
    }

    private Size GetImageRenderSize()
    {
        if (LbImage.Source is null) return new Size(0, 0);
        var w = LbImage.ActualWidth > 0 ? LbImage.ActualWidth : LbImage.Source.Width;
        var h = LbImage.ActualHeight > 0 ? LbImage.ActualHeight : LbImage.Source.Height;
        return new Size(w, h);
    }
}
