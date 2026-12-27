using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using VolumeDeck.Core;
using Screen = System.Windows.Forms.Screen;

namespace VolumeDeck.App;

internal static class WindowPlacementService
{
    private const uint KeepOrder = 0x0004;
    private const uint KeepActivation = 0x0010;
    private const double NormalMinWidth = 450;
    private const double NormalMinHeight = 405;

    public static WindowPlacement? Capture(Window window, WindowPlacement? last)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || window.WindowState == WindowState.Minimized)
            return last;
        var screen = Screen.FromHandle(handle);
        if (window.WindowState == WindowState.Maximized)
            return last is null ? null : last with { Monitor = screen.DeviceName, Maximized = true };
        if (!GetWindowRect(handle, out var bounds))
            return last;
        var area = screen.WorkingArea;
        return new(screen.DeviceName, bounds.Left - area.Left, bounds.Top - area.Top,
            bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, false);
    }

    public static void Restore(Window window, WindowPlacement placement)
    {
        if (!double.IsFinite(placement.Width) || !double.IsFinite(placement.Height)
            || !double.IsFinite(placement.OffsetX) || !double.IsFinite(placement.OffsetY))
            return;
        var savedScreen = Screen.AllScreens.FirstOrDefault(item => item.DeviceName == placement.Monitor);
        var handle = new WindowInteropHelper(window).Handle;
        var area = (savedScreen ?? Screen.FromHandle(handle)).WorkingArea;
        var width = (int)Math.Clamp(placement.Width, Math.Min(NormalMinWidth, area.Width), area.Width);
        var height = (int)Math.Clamp(placement.Height, Math.Min(NormalMinHeight, area.Height), area.Height);
        var x = savedScreen is null ? (area.Width - width) / 2 : (int)Math.Clamp(placement.OffsetX, 0, area.Width - width);
        var y = savedScreen is null ? (area.Height - height) / 2 : (int)Math.Clamp(placement.OffsetY, 0, area.Height - height);
        SetWindowPos(handle, IntPtr.Zero, area.X + x, area.Y + y, width, height, KeepOrder | KeepActivation);
        if (placement.Maximized)
            window.WindowState = WindowState.Maximized;
    }

    public static void FitWorkArea(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (!GetWindowRect(handle, out var bounds))
            return;
        var area = Screen.FromHandle(handle).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(window);
        window.MinWidth = Math.Min(NormalMinWidth, Math.Floor(area.Width / dpi.DpiScaleX));
        window.MinHeight = Math.Min(NormalMinHeight, Math.Floor(area.Height / dpi.DpiScaleY));

        var width = Math.Min(bounds.Right - bounds.Left, area.Width);
        var height = Math.Min(bounds.Bottom - bounds.Top, area.Height);
        var x = Math.Clamp(bounds.Left, area.Left, area.Right - width);
        var y = Math.Clamp(bounds.Top, area.Top, area.Bottom - height);
        if (x != bounds.Left || y != bounds.Top || width != bounds.Right - bounds.Left || height != bounds.Bottom - bounds.Top)
            SetWindowPos(handle, IntPtr.Zero, x, y, width, height, KeepOrder | KeepActivation);
    }

    public static void FullScreen(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var area = Screen.FromHandle(handle).Bounds;
        window.WindowState = WindowState.Normal;
        SetWindowPos(handle, IntPtr.Zero, area.X, area.Y, area.Width, area.Height, KeepOrder | KeepActivation);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rectangle);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
