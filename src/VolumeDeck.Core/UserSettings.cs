namespace VolumeDeck.Core;

public enum LanguageChoice { System, Spanish, English }
public enum MixerTheme { Dark, Light }
public enum CloseBehavior { Exit, HideToTray }
public enum MixerWindowMode { Normal, Borderless, FullScreen }

public sealed record WindowPlacement(string Monitor, double OffsetX, double OffsetY, double Width,
    double Height, bool Maximized);

public sealed record MixerPreferences
{
    public LanguageChoice Language { get; init; }
    public MixerTheme Theme { get; init; }
    public CloseBehavior CloseBehavior { get; init; }
    public MixerWindowMode WindowMode { get; init; }
    public bool AlwaysOnTop { get; init; }
    [System.Text.Json.Serialization.JsonPropertyName("minimizeToTray")]
    public bool ShowTrayIcon { get; init; }
    public bool StartWithWindows { get; init; }
    public bool OnlyAudioChannels { get; init; }
    public double ChannelWidth { get; init; } = 144;
    public WindowPlacement? Window { get; init; }
}

// List position is the user-defined order. Pinned channels form the first group.
public sealed record ChannelPreference(string Id, string Name, string? ExecutablePath, bool Favorite, bool Pinned)
{
    public bool Hidden { get; init; }
}

public sealed record ProfileChannel(string Id, string Name, float Volume, bool Muted);

public sealed record VolumeProfile(Guid Id, string Name, IReadOnlyList<ProfileChannel> Channels,
    string? MasterDeviceId, AudioLevel? Master);

public sealed record SettingsDocument
{
    public const int CurrentVersion = 1;
    public int Version { get; init; } = CurrentVersion;
    public MixerPreferences Preferences { get; init; } = new();
    public IReadOnlyList<ChannelPreference> Channels { get; init; } = [];
    public IReadOnlyList<VolumeProfile> Profiles { get; init; } = [];
}

public enum SettingsLoadStatus { Loaded, Recovered, Unreadable, UnsupportedVersion }

public sealed record SettingsLoadResult(SettingsDocument Document, SettingsLoadStatus Status);

public interface ISettingsStore
{
    Task<SettingsLoadResult> LoadAsync();
    Task SaveAsync(SettingsDocument document);
}
