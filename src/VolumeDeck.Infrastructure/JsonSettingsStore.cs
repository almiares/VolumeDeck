using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using VolumeDeck.Core;

namespace VolumeDeck.Infrastructure;

public sealed class JsonSettingsStore(string file) : ISettingsStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };
    private readonly SemaphoreSlim gate = new(1);
    private bool preserveBackup;
    private bool readOnly;

    public async Task<SettingsLoadResult> LoadAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var primary = await ReadAsync(file).ConfigureAwait(false);
            if (primary.Status == SettingsLoadStatus.UnsupportedVersion)
            {
                readOnly = true;
                return primary;
            }
            if (primary.Status == SettingsLoadStatus.Loaded && File.Exists(file))
                return primary;

            var backup = file + ".bak";
            if (File.Exists(backup))
            {
                var recovered = await ReadAsync(backup).ConfigureAwait(false);
                if (recovered.Status == SettingsLoadStatus.Loaded)
                {
                    preserveBackup = true;
                    return recovered with { Status = SettingsLoadStatus.Recovered };
                }
            }
            return primary;
        }
        finally { gate.Release(); }
    }

    public async Task SaveAsync(SettingsDocument document)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (readOnly)
                throw new InvalidOperationException("Settings belong to a newer version.");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             4096, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(stream, document, Options).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(file) && !preserveBackup)
                File.Replace(temporary, file, file + ".bak");
            else
                File.Move(temporary, file, overwrite: true);
            preserveBackup = false;
        }
        finally
        {
            try { File.Delete(temporary); }
            finally { gate.Release(); }
        }
    }

    private static async Task<SettingsLoadResult> ReadAsync(string path)
    {
        try
        {
            await using var stream = File.OpenRead(path);
            using var json = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("version", out var version)
                && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var number)
                && number > SettingsDocument.CurrentVersion)
                return new(new(), SettingsLoadStatus.UnsupportedVersion);

            var document = json.RootElement.Deserialize<SettingsDocument>(Options) ?? throw new JsonException();
            return new(Normalize(document), SettingsLoadStatus.Loaded);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(new(), SettingsLoadStatus.Loaded);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Settings could not be read ({0:X8}).", error.HResult);
            return new(new(), SettingsLoadStatus.Unreadable);
        }
    }

    private static SettingsDocument Normalize(SettingsDocument document)
    {
        var preferences = document.Preferences ?? new();
        return document with
        {
            Version = SettingsDocument.CurrentVersion,
            Preferences = preferences with { ChannelWidth = Math.Clamp(preferences.ChannelWidth, 132, 208) },
            Channels = (document.Channels ?? []).Where(channel => channel is not null && !string.IsNullOrWhiteSpace(channel.Id)
                && !string.IsNullOrWhiteSpace(channel.Name)).DistinctBy(channel => channel.Id).ToArray(),
            Profiles = (document.Profiles ?? []).Where(profile => profile is not null && profile.Id != Guid.Empty
                    && !string.IsNullOrWhiteSpace(profile.Name)).DistinctBy(profile => profile.Id)
                .Select(profile => profile with
                {
                    Channels = (profile.Channels ?? []).Where(channel => channel is not null && !string.IsNullOrWhiteSpace(channel.Id)
                            && !string.IsNullOrWhiteSpace(channel.Name)).DistinctBy(channel => channel.Id)
                        .Select(channel => channel with { Volume = Math.Clamp(channel.Volume, 0, 1) }).ToArray(),
                    Master = profile.Master is { } master ? master with { Volume = Math.Clamp(master.Volume, 0, 1) } : null
                }).ToArray()
        };
    }
}
