using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VolumeDeck.App;

public partial class MainWindow
{
    private DispatcherTimer? channelDragTimer;
    private DispatcherOperation? queuedDragUpdate;
    private ChannelViewModel? draggedChannel;
    private ChannelViewModel? dropTarget;
    private Point dragPointer;
    private double dragCenterOffset;
    private double sourceCenter;
    private ChannelDragPreview? dragPreview;
    private AdornerLayer? dragLayer;
    private double edgeDirection;
    private DragSlot[] dragSlots = [];

    private const double DragEdge = 28;

    internal bool BeginChannelDrag(ChannelViewModel channel, Point origin)
    {
        var items = DragItems(channel);
        if (draggedChannel is not null || ContainerOf(items, channel) is not { } container)
            return false;
        var center = container.TranslatePoint(new Point(container.ActualWidth / 2, 0), this).X;
        var scroll = DragScroll(channel);
        dragSlots = items.Items.OfType<ChannelViewModel>().Where(candidate => candidate.IsPinned == channel.IsPinned)
            .Select(candidate => CreateDragSlot(items, scroll, candidate)).OfType<DragSlot>().ToArray();
        if (dragSlots.Length < 2)
            return false;
        sourceCenter = container.TranslatePoint(new Point(container.ActualWidth / 2, 0), scroll).X + scroll.HorizontalOffset;
        dragLayer = AdornerLayer.GetAdornerLayer(scroll);
        if (dragLayer is not null)
        {
            dragPreview = new ChannelDragPreview(scroll, container, (Brush)FindResource("Green"));
            dragLayer.Add(dragPreview);
        }
        draggedChannel = channel;
        dragCenterOffset = center - origin.X;
        dragPointer = origin;
        channel.IsDragging = true;
        items.ItemContainerGenerator.ItemsChanged += CancelDragOnItemsChanged;
        scroll.ScrollChanged += RefreshDragAfterScroll;
        return true;
    }

    internal void TrackChannelDrag(ChannelViewModel channel, Point pointer)
    {
        if (draggedChannel != channel)
            return;
        dragPointer = pointer;
        QueueDragUpdate();
    }

    internal void FinishChannelDrag(ChannelViewModel channel, Point pointer)
    {
        if (draggedChannel != channel)
            return;
        dragPointer = pointer;
        UpdateDrag();
        var target = dropTarget;
        CancelChannelDrag(channel);
        if (target is not null && DataContext is MixerViewModel mixer)
            mixer.MoveChannel(channel, target);
    }

    internal void CancelChannelDrag(ChannelViewModel? source = null)
    {
        if (draggedChannel is null || (source is not null && draggedChannel != source))
            return;
        DragItems(draggedChannel).ItemContainerGenerator.ItemsChanged -= CancelDragOnItemsChanged;
        DragScroll(draggedChannel).ScrollChanged -= RefreshDragAfterScroll;
        queuedDragUpdate?.Abort();
        queuedDragUpdate = null;
        channelDragTimer?.Stop();
        if (dragPreview is not null)
            dragLayer?.Remove(dragPreview);
        dragPreview = null;
        dragLayer = null;
        dragSlots = [];
        draggedChannel.IsDragging = false;
        draggedChannel = null;
        SetDropTarget(null);
    }

    private void QueueDragUpdate()
    {
        queuedDragUpdate ??= Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            queuedDragUpdate = null;
            UpdateDrag();
        });
    }

    private void CancelDragOnItemsChanged(object? sender, ItemsChangedEventArgs e) => CancelChannelDrag();

    private void RefreshDragAfterScroll(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentWidthChange != 0 || e.ViewportWidthChange != 0)
            CancelChannelDrag();
        else if (e.HorizontalChange != 0)
            QueueDragUpdate();
    }

    private void UpdateDrag()
    {
        if (draggedChannel is not { } source)
            return;
        var items = DragItems(source);
        if (!items.IsVisible)
        {
            CancelChannelDrag(source);
            return;
        }

        var scroll = DragScroll(source);
        var bounds = scroll.TransformToAncestor(this).TransformBounds(new Rect(scroll.RenderSize));
        if (bounds.Width < 1 || dragPointer.X < bounds.Left - DragEdge || dragPointer.X > bounds.Right + DragEdge ||
            dragPointer.Y < bounds.Top - 20 || dragPointer.Y > bounds.Bottom + 20)
        {
            SetEdgeDirection(0);
            SetDropTarget(null);
            dragPreview?.Update(null, null);
            return;
        }

        SetEdgeDirection(dragPointer.X < bounds.Left + DragEdge && scroll.HorizontalOffset > 0.5 ? -1 :
            dragPointer.X > bounds.Right - DragEdge && scroll.HorizontalOffset < scroll.ScrollableWidth - 0.5 ? 1 : 0);
        var pointerCenter = dragPointer.X + dragCenterOffset;
        var desiredCenter = Math.Clamp(pointerCenter, bounds.Left, bounds.Right) - bounds.Left + scroll.HorizontalOffset;
        var slot = FindNearestSlot(desiredCenter);
        SetDropTarget(slot.Channel == source || slot.Channel.IsPinned != source.IsPinned ? null : slot.Channel);
        double? marker = null;
        if (dropTarget is not null)
            marker = (slot.Center > sourceCenter ? slot.Trailing : slot.Leading) - scroll.HorizontalOffset;
        dragPreview?.Update(pointerCenter - bounds.Left, marker);
    }

    private void SetEdgeDirection(double direction)
    {
        edgeDirection = direction;
        if (direction == 0)
        {
            channelDragTimer?.Stop();
            return;
        }
        channelDragTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(35), DispatcherPriority.Input, (_, _) =>
        {
            if (draggedChannel is { } source)
            {
                var scroll = DragScroll(source);
                scroll.ScrollToHorizontalOffset(Math.Clamp(scroll.HorizontalOffset + edgeDirection * 18, 0, scroll.ScrollableWidth));
            }
        }, Dispatcher);
        channelDragTimer.Start();
    }

    private DragSlot FindNearestSlot(double center)
    {
        var left = 0;
        var right = dragSlots.Length - 1;
        while (left < right)
        {
            var midpoint = (left + right) / 2;
            if (center <= (dragSlots[midpoint].Center + dragSlots[midpoint + 1].Center) / 2)
                right = midpoint;
            else
                left = midpoint + 1;
        }
        return dragSlots[left];
    }

    private static DragSlot? CreateDragSlot(ItemsControl items, ScrollViewer scroll, ChannelViewModel candidate)
    {
        if (ContainerOf(items, candidate) is not { } card)
            return null;
        var left = card.TranslatePoint(new Point(), scroll).X + scroll.HorizontalOffset;
        return new DragSlot(candidate, left + card.ActualWidth / 2, left - 4, left + card.ActualWidth + 4);
    }

    private sealed record DragSlot(ChannelViewModel Channel, double Center, double Leading, double Trailing);

    private static FrameworkElement? ContainerOf(ItemsControl items, ChannelViewModel channel) =>
        items.ItemContainerGenerator.ContainerFromItem(channel) is FrameworkElement { IsLoaded: true } container ? container : null;

    private ItemsControl DragItems(ChannelViewModel channel) => channel.IsHidden ? HiddenItems : ChannelItems;
    private ScrollViewer DragScroll(ChannelViewModel channel) => channel.IsHidden ? HiddenScroll : ChannelScroll;

    private void SetDropTarget(ChannelViewModel? target)
    {
        if (dropTarget == target)
            return;
        if (dropTarget is not null)
            dropTarget.IsDropTarget = false;
        dropTarget = target;
        if (target is not null)
            target.IsDropTarget = true;
    }

    private sealed class ChannelDragPreview : Adorner
    {
        private readonly RenderTargetBitmap tile;
        private readonly Size tileSize;
        private readonly ScrollViewer scroll;
        private readonly Pen markerPen;
        private double? center;
        private double? marker;

        public ChannelDragPreview(ScrollViewer scroll, FrameworkElement card, Brush accent) : base(scroll)
        {
            this.scroll = scroll;
            markerPen = new Pen(accent, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            IsHitTestVisible = false;
            tileSize = card.RenderSize;
            var dpi = VisualTreeHelper.GetDpi(card);
            tile = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(tileSize.Width * dpi.DpiScaleX)),
                Math.Max(1, (int)Math.Ceiling(tileSize.Height * dpi.DpiScaleY)), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            tile.Render(card);
            tile.Freeze();
        }

        public void Update(double? center, double? marker)
        {
            if (this.center == center && this.marker == marker)
                return;
            this.center = center;
            this.marker = marker;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawing)
        {
            if (center is not { } x || scroll.ViewportHeight < 8 || scroll.ViewportWidth < 4)
                return;
            drawing.PushClip(new RectangleGeometry(new Rect(0, 0, scroll.ViewportWidth, scroll.ViewportHeight)));
            drawing.PushOpacity(0.88);
            drawing.DrawImage(tile, new Rect(new Point(x - tileSize.Width / 2, 0), tileSize));
            drawing.Pop();
            if (marker is { } position)
            {
                position = Math.Clamp(position, 2, scroll.ViewportWidth - 2);
                drawing.DrawLine(markerPen, new Point(position, 4), new Point(position, scroll.ViewportHeight - 4));
            }
            drawing.Pop();
        }
    }
}
