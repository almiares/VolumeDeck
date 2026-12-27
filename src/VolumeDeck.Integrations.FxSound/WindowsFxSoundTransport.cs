using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using Microsoft.Win32;
using VolumeDeck.Core;

namespace VolumeDeck.Integrations.FxSound;

internal sealed class WindowsFxSoundTransport : IFxSoundTransport
{
    private const string ExecutableName = "FxSound.exe";
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private readonly string statusPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FxSound", "status.json");
    private readonly int windowsSession = CurrentSession();

    public FxSoundInstallation Locate()
    {
        var inaccessible = false;
        FxSoundInstallation? running = null;
        var processes = Process.GetProcessesByName("FxSound");
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    if (process.SessionId != windowsSession || process.HasExited)
                        continue;
                    var path = process.MainModule?.FileName;
                    var version = ExecutableVersion(path);
                    if (version is null)
                    {
                        inaccessible = true;
                        continue;
                    }
                    var availability = FxSoundCli.IsSupported(version) ? FxSoundAvailability.Ready : FxSoundAvailability.UnsupportedVersion;
                    var startedUtc = process.StartTime.ToUniversalTime();
                    if (running is null || startedUtc < running.StartedUtc)
                        running = new(availability, version, path, process.Id, startedUtc);
                }
                catch (Exception error) when (error is Win32Exception or UnauthorizedAccessException)
                { inaccessible = true; }
                catch (InvalidOperationException) { /* The instance exited during inspection. */ }
            }
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }

        if (running is not null)
            return running;
        var installedVersion = InstalledVersion();
        if (inaccessible)
            return new(FxSoundAvailability.Unresponsive, installedVersion);
        return new(installedVersion is null ? FxSoundAvailability.NotInstalled : FxSoundAvailability.NotRunning, installedVersion);
    }

    public async Task<bool> SendAsync(FxSoundInstallation installation, string arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSameRunningInstance(installation) || !FxSoundCli.IsSupported(ExecutableVersion(installation.Executable)))
            return false;

        try
        {
            var startInfo = new ProcessStartInfo(installation.Executable!)
            {
                Arguments = arguments,
                WorkingDirectory = Path.GetDirectoryName(installation.Executable!)!,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var command = Process.Start(startInfo);
            if (command is null)
                return false;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                await command.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                return command.ExitCode == 0 && IsSameRunningInstance(installation);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The target could have exited just before launch. Never terminate the resulting FxSound process.
                return false;
            }
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("FxSound command transport failed ({0:X8}).", error.HResult);
            return false;
        }
    }

    public async Task<FxSoundResponse?> ReadFreshStatusAsync(FxSoundInstallation installation, CancellationToken cancellationToken)
    {
        var previous = File.GetLastWriteTimeUtc(statusPath);
        if (!await SendAsync(installation, "--status", cancellationToken).ConfigureAwait(false))
            return null;

        var wait = Stopwatch.StartNew();
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = File.GetLastWriteTimeUtc(statusPath);
            if (current != previous)
            {
                try
                {
                    await using var stream = new FileStream(statusPath, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
                    if (stream.Length is > 0 and <= 2_097_152)
                    {
                        var response = await FxSoundStatusJson.ParseAsync(stream, cancellationToken).ConfigureAwait(false);
                        if (response is not null && IsSameRunningInstance(installation))
                            return response;
                    }
                }
                catch (IOException) { /* FxSound may still be replacing the report. */ }
                catch (UnauthorizedAccessException) { return null; }
            }
            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        } while (wait.Elapsed < TimeSpan.FromSeconds(2));

        return null;
    }

    private bool IsSameRunningInstance(FxSoundInstallation installation)
    {
        if (installation.ProcessId is not { } id || installation.Executable is null)
            return false;
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited && process.SessionId == windowsSession
                && process.StartTime.ToUniversalTime() == installation.StartedUtc
                && string.Equals(process.MainModule?.FileName, installation.Executable, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        { return false; }
    }

    private static int CurrentSession()
    {
        using var current = Process.GetCurrentProcess();
        return current.SessionId;
    }

    private static string? ExecutableVersion(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.StartsWith(@"\\", StringComparison.Ordinal)
            || !Path.GetFileName(path).Equals(ExecutableName, StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return info.ProductName == "FxSound" ? info.FileVersion : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        { return null; }
    }

    private static string? InstalledVersion()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var root = Environment.GetFolderPath(folder);
            if (!string.IsNullOrEmpty(root) && ExecutableVersion(Path.Combine(root, "FxSound LLC", "FxSound", ExecutableName)) is { } version)
                return version;
        }
        return ReadUninstallEntry(Registry.CurrentUser, UninstallKey) ?? ReadUninstallEntry(Registry.LocalMachine, UninstallKey)
            ?? ReadUninstallEntry(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall");
    }

    private static string? ReadUninstallEntry(RegistryKey hive, string path)
    {
        try
        {
            using var entries = hive.OpenSubKey(path);
            if (entries is null)
                return null;
            foreach (var name in entries.GetSubKeyNames())
            {
                using var entry = entries.OpenSubKey(name);
                if (entry?.GetValue("DisplayName") as string != "FxSound")
                    continue;
                if (entry.GetValue("InstallLocation") is string folder && Path.IsPathFullyQualified(folder)
                    && ExecutableVersion(Path.Combine(folder, ExecutableName)) is { } version)
                    return version;
                return entry.GetValue("DisplayVersion") as string ?? "";
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        { Trace.TraceWarning("FxSound install information unavailable ({0:X8}).", error.HResult); }
        return null;
    }
}
