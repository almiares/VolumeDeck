namespace VolumeDeck.Core;

public enum AudioDeviceState { Active, Disabled, NotPresent, Unplugged }

public sealed record AudioDevice(string Id, string Name, AudioDeviceState State, bool IsFxSound);

public sealed record AudioLevel(float Volume, bool Muted);

public sealed record AudioApplication(string Id, string Name, string? ExecutablePath,
    AudioLevel Level, bool HasMixedVolume, bool HasMixedMute, bool IsActive, int SessionCount);

public sealed record MixerSnapshot(IReadOnlyList<AudioDevice> Devices, string? DefaultDeviceId,
    string? PreferredDeviceId, string? SelectedDeviceId, AudioLevel? Master,
    IReadOnlyList<AudioApplication> Applications, string? Error = null);

public sealed record AudioPeaks(string? DeviceId, float Master, IReadOnlyDictionary<string, float> Applications);

public interface IAudioDeviceProvider
{
    // null follows the default multimedia output. This only selects the device monitored by the mixer.
    Task SelectDeviceAsync(string? deviceId);
}

public interface IAudioSessionProvider
{
    event Action<MixerSnapshot>? Changed;
    Task<MixerSnapshot> GetSnapshotAsync();
    Task<AudioPeaks> ReadPeaksAsync();
}

public interface IAudioVolumeController
{
    // The expected device prevents queued commands from acting on a different output after a switch.
    Task SetMasterVolumeAsync(string deviceId, float volume);
    Task SetMasterMuteAsync(string deviceId, bool muted);
    Task SetApplicationVolumeAsync(string deviceId, string applicationId, float volume);
    Task SetApplicationMuteAsync(string deviceId, string applicationId, bool muted);
}

public static class MixerDeviceSelection
{
    public static string? Resolve(IReadOnlyList<AudioDevice> devices, string? preferredId, string? defaultId)
    {
        return ActiveId(preferredId) ?? ActiveId(defaultId)
            ?? devices.FirstOrDefault(device => device.State == AudioDeviceState.Active)?.Id;

        string? ActiveId(string? id) => devices.FirstOrDefault(device =>
            device.State == AudioDeviceState.Active && device.Id == id)?.Id;
    }
}
