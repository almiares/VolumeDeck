using System.Runtime.InteropServices;

internal static class WindowFixture
{
    // A disposable desktop window with no audio session. Press OK to close it.
    public static void Show() => MessageBoxW(IntPtr.Zero, "Close this window to test application detection.",
        "VolumeDeck detection test", 0x00010000);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint buttons);
}
