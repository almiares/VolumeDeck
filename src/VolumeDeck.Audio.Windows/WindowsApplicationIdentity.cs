using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using VolumeDeck.Core;

namespace VolumeDeck.Audio.Windows;

public static class WindowsApplicationIdentity
{
    public static OpenApplication? Find(uint processId)
    {
        if (processId is 0 or > int.MaxValue)
            return null;

        try
        {
            using var process = Process.GetProcessById((int)processId);
            var name = process.ProcessName;
            using var handle = OpenProcess(0x1000, false, processId); // PROCESS_QUERY_LIMITED_INFORMATION
            if (handle.IsInvalid)
                return new($"pid:{processId}", name, null);

            string path;
            var buffer = ArrayPool<char>.Shared.Rent(32_768);
            try
            {
                var size = (uint)buffer.Length;
                if (!QueryFullProcessImageNameW(handle, 0, buffer, ref size))
                    return new($"pid:{processId}", name, null);
                path = new string(buffer, 0, (int)size);
            }
            finally { ArrayPool<char>.Shared.Return(buffer); }
            try
            {
                var description = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(description))
                    name = description.Trim();
            }
            catch (Exception error) when (error is IOException or Win32Exception or UnauthorizedAccessException)
            { /* The executable path still identifies the application. */ }

            return new($"exe:{path.ToUpperInvariant()}", name, path);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        { return null; }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, [Out] char[] path, ref uint size);
}
