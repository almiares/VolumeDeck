using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VolumeDeck.App;

public sealed class Fader : Slider
{
    private const double EndPadding = 15;
    private static readonly Brush Rail = Brush(0x0B, 0x10, 0x13);
    private static readonly Brush Rule = Brush(0x40, 0x4A, 0x50);
    private static readonly Brush Ink = Brush(0xA3, 0xB1, 0xB7);
    private static readonly Brush Knob = Brush(0x27, 0x30, 0x35);
    private static readonly Brush MeterOff = Brush(0x29, 0x36, 0x33);
    private static readonly Brush MeterOn = Brush(0x9C, 0xEF, 0xA7);
    private static readonly Brush MeterHigh = Brush(0xF4, 0xBB, 0x70);
    private static readonly Pen RulePen = new(Rule, 1);
    private static readonly Typeface ScaleFont = new("Consolas");
    private TouchDevice? contact;
    private double dragOffset;

    static Fader() => RulePen.Freeze();

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent),
        typeof(Brush), typeof(Fader), new FrameworkPropertyMetadata(MeterOn, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PeakProperty = DependencyProperty.Register(nameof(Peak),
        typeof(double), typeof(Fader), new FrameworkPropertyMetadata(0d, OnPeakChanged));

    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public double Peak { get => (double)GetValue(PeakProperty); set => SetValue(PeakProperty, value); }

    private double FaderX => ActualWidth / 2 - 26;
    private double Travel => Math.Max(1, ActualHeight - EndPadding * 2);
    private double Fraction => (Value - Minimum) / Math.Max(1, Maximum - Minimum);
    private int SegmentCount => Math.Clamp((int)(Travel / 7), 4, 26);

    private static void OnPeakChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var fader = (Fader)target;
        if (fader.LitSegments((double)e.OldValue) != fader.LitSegments((double)e.NewValue))
            fader.InvalidateVisual();
    }

    private int LitSegments(double peak) => (int)Math.Ceiling(Math.Clamp(peak, 0, 1) * SegmentCount);

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (ActualWidth < 70 || ActualHeight < 36)
            return;

        var center = FaderX;
        var capY = EndPadding + (1 - Fraction) * Travel;
        var bottom = EndPadding + Travel;
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (!IsEnabled)
            drawing.PushOpacity(0.45);
        var rule = TryFindResource("FaderRule") is Brush ruleBrush ? new Pen(ruleBrush, 1) : RulePen;
        var rail = TryFindResource("FaderRail") as Brush ?? Rail;
        var ink = TryFindResource("Secondary") as Brush ?? Ink;
        var knob = TryFindResource("FaderKnob") as Brush ?? Knob;
        var meterOff = TryFindResource("MeterOff") as Brush ?? MeterOff;
        var meterOn = TryFindResource("MeterOn") as Brush ?? MeterOn;
        var meterHigh = TryFindResource("MeterHigh") as Brush ?? MeterHigh;
        drawing.DrawRoundedRectangle(rail, rule, new Rect(center - 4, EndPadding, 8, Travel), 4, 4);
        if (capY < bottom)
            drawing.DrawRoundedRectangle(Accent, null, new Rect(center - 2, capY, 4, bottom - capY), 2, 2);

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var tickStep = Travel < 30 ? 100 : Travel < 65 ? 50 : 25;
        for (var value = 0; value <= 100; value += tickStep)
        {
            var y = bottom - Travel * value / 100;
            drawing.DrawLine(rule, new Point(center + 26, y), new Point(center + 31, y));
            var label = new FormattedText(value.ToString(CultureInfo.InvariantCulture), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, ScaleFont, 10, ink, pixelsPerDip);
            drawing.DrawText(label, new Point(center + 36, y - label.Height / 2));
        }

        var meterX = ActualWidth - 13;
        var segmentCount = SegmentCount;
        var segmentHeight = Travel / segmentCount;
        var segmentGap = Math.Min(2, segmentHeight / 3);
        var lit = LitSegments(Peak);
        for (var index = 0; index < segmentCount; index++)
        {
            var y = bottom - (index + 1) * segmentHeight;
            var color = index >= lit ? meterOff : index >= segmentCount * 0.85 ? meterHigh : meterOn;
            drawing.DrawRoundedRectangle(color, null, new Rect(meterX, y, 8, segmentHeight - segmentGap), 1.4, 1.4);
        }

        drawing.DrawRoundedRectangle(knob, IsKeyboardFocused ? new Pen(Accent, 2) : rule,
            new Rect(center - 21, capY - 11, 42, 22), 5, 5);
        drawing.DrawRoundedRectangle(Accent, null, new Rect(center - 11, capY - 1, 22, 2), 1, 1);
        if (!IsEnabled)
            drawing.Pop();
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        InvalidateVisual();
    }

    protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusedChanged(e);
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsEnabledProperty)
            InvalidateVisual();
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (contact is not null || !CaptureMouse())
            return;
        Focus();
        BeginPointer(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed && contact is null)
        {
            MovePointer(e.GetPosition(this));
            e.Handled = true;
        }
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured)
        {
            MovePointer(e.GetPosition(this));
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    protected override void OnPreviewTouchDown(TouchEventArgs e)
    {
        e.Handled = true;
        if (contact is not null || IsMouseCaptured || !e.TouchDevice.Capture(this))
            return;
        contact = e.TouchDevice;
        BeginPointer(e.GetTouchPoint(this).Position);
    }

    protected override void OnPreviewTouchMove(TouchEventArgs e)
    {
        if (ReferenceEquals(contact, e.TouchDevice))
        {
            MovePointer(e.GetTouchPoint(this).Position);
            e.Handled = true;
        }
    }

    protected override void OnPreviewTouchUp(TouchEventArgs e)
    {
        if (!ReferenceEquals(contact, e.TouchDevice))
            return;
        MovePointer(e.GetTouchPoint(this).Position);
        contact = null;
        e.TouchDevice.Capture(null);
        e.Handled = true;
    }

    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        if (ReferenceEquals(contact, e.TouchDevice))
            contact = null;
        base.OnLostTouchCapture(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var value = e.Key switch
        {
            Key.Up or Key.Right => Value + SmallChange,
            Key.Down or Key.Left => Value - SmallChange,
            Key.PageUp => Value + LargeChange,
            Key.PageDown => Value - LargeChange,
            Key.Home => Minimum,
            Key.End => Maximum,
            _ => double.NaN
        };
        if (double.IsNaN(value))
            return;
        SetCurrentValue(ValueProperty, Math.Clamp(value, Minimum, Maximum));
        e.Handled = true;
    }

    private void BeginPointer(Point point)
    {
        var capY = EndPadding + (1 - Fraction) * Travel;
        dragOffset = Math.Abs(point.Y - capY) <= 15 && Math.Abs(point.X - FaderX) <= 24 ? point.Y - capY : 0;
        MovePointer(point);
    }

    private void MovePointer(Point point)
    {
        var value = Minimum + (1 - (point.Y - dragOffset - EndPadding) / Travel) * (Maximum - Minimum);
        SetCurrentValue(ValueProperty, Math.Clamp(Math.Round(value), Minimum, Maximum));
    }

    private static SolidColorBrush Brush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
