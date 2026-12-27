using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VolumeDeck.App;

internal static class ApplicationIcon
{
    public static ImageSource? Read(string path)
    {
        // Read the application's embedded icon before asking the shell for a file-type icon.
        if (ExtractIconExW(path, 0, out var embedded, IntPtr.Zero, 1) == 1 && ReadOwnedIcon(embedded) is { } image)
            return image;

        const uint iconFlag = 0x100;
        var infoSize = (uint)Marshal.SizeOf<ShellFileInfo>();
        var result = SHGetFileInfo(path, 0, out var info, infoSize, iconFlag);
        return result == IntPtr.Zero ? null : ReadOwnedIcon(info.Icon);
    }

    private static ImageSource? ReadOwnedIcon(IntPtr icon)
    {
        if (icon == IntPtr.Zero)
            return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or ExternalException)
        {
            return null;
        }
        finally { DestroyIcon(icon); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, out ShellFileInfo info, uint size, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint ExtractIconExW(string path, int index, out IntPtr large, IntPtr small, uint count);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);
}
