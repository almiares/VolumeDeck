using System.IO;
using Microsoft.Win32;

namespace VolumeDeck.App;

internal static class WindowsStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string EntryName = "VolumeDeck";

    public static bool IsRegistered()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("VOLUMEDECK_TEST_SETTINGS") is { Length: > 0 })
            return false;
#endif
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(EntryName) is string;
    }

    public static void SetRegistered(bool enabled)
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("VOLUMEDECK_TEST_SETTINGS") is { Length: > 0 })
            throw new InvalidOperationException("Windows startup changes are disabled during isolated UI tests.");
#endif
        if (!enabled)
        {
            using var existing = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            existing?.DeleteValue(EntryName, throwOnMissingValue: false);
            return;
        }

        var path = Environment.ProcessPath ?? throw new InvalidOperationException("Application path is unavailable.");
        var command = $"\"{path}\" --startup";
        if (Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Launch VolumeDeck from its executable before enabling Windows startup.");
        if (command.Length > 260)
            throw new InvalidOperationException("Windows startup command exceeds the supported length.");
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        key.SetValue(EntryName, command, RegistryValueKind.String);
    }
}
