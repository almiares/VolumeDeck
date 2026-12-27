using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VolumeDeck.App;

public sealed class ChannelDragHandle : ContentControl
{
    private MainWindow? owner;
    private ChannelViewModel? channel;
    private TouchDevice? contact;
    private Point origin;
    private bool moved;

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (contact is not null || !Prepare())
            return;
        // Capture can change the input source used to resolve the press coordinates.
        origin = TranslatePoint(e.GetPosition(this), owner);
        if (!CaptureMouse())
            return;
        e.Handled = true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
            Track(e.GetPosition(owner));
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured)
            return;
        Finish(e.GetPosition(owner));
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        Cancel();
        base.OnLostMouseCapture(e);
    }

    protected override void OnPreviewTouchDown(TouchEventArgs e)
    {
        if (contact is not null || IsMouseCaptured || !Prepare())
            return;
        origin = TranslatePoint(e.GetTouchPoint(this).Position, owner);
        if (!e.TouchDevice.Capture(this))
            return;
        contact = e.TouchDevice;
        e.Handled = true;
    }

    protected override void OnPreviewTouchMove(TouchEventArgs e)
    {
        if (!ReferenceEquals(contact, e.TouchDevice))
            return;
        Track(e.GetTouchPoint(owner).Position);
        e.Handled = true;
    }

    protected override void OnPreviewTouchUp(TouchEventArgs e)
    {
        if (!ReferenceEquals(contact, e.TouchDevice))
            return;
        Finish(e.GetTouchPoint(owner).Position);
        contact = null;
        e.TouchDevice.Capture(null);
        e.Handled = true;
    }

    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        if (ReferenceEquals(contact, e.TouchDevice))
        {
            contact = null;
            Cancel();
        }
        base.OnLostTouchCapture(e);
    }

    private bool Prepare()
    {
        channel = DataContext as ChannelViewModel;
        owner = Window.GetWindow(this) as MainWindow;
        return owner is not null && channel is not null && (channel.CanMoveLeft || channel.CanMoveRight);
    }

    private void Track(Point point)
    {
        if (!moved)
        {
            if (Math.Abs(point.X - origin.X) < Math.Max(7, SystemParameters.MinimumHorizontalDragDistance))
                return;
            moved = owner?.BeginChannelDrag(channel!, origin) == true;
        }
        if (moved)
            owner?.TrackChannelDrag(channel!, point);
    }

    private void Finish(Point point)
    {
        Track(point);
        if (moved)
            owner?.FinishChannelDrag(channel!, point);
        moved = false;
    }

    private void Cancel()
    {
        if (moved)
            owner?.CancelChannelDrag(channel);
        moved = false;
    }
}
