namespace VolumeDeck.Core;

public enum FxSoundAvailability { NotInstalled, NotRunning, UnsupportedVersion, Unresponsive, Ready }
public enum FxSoundChangeOutcome { Confirmed, Unavailable, UnknownChoice, RequiresProcessing, ModifiedPreset, Unconfirmed }

public sealed record FxSoundPreset(string Name, bool IsCustom, bool IsModified);

public sealed record FxSoundState(bool ProcessingEnabled, string? Output, string? Preset,
    IReadOnlyList<string> Outputs, IReadOnlyList<FxSoundPreset> Presets)
{
    public bool SelectedPresetModified => Presets.Any(preset => preset.Name == Preset && preset.IsModified);
}

public sealed record FxSoundStatus(FxSoundAvailability Availability, string? Version, FxSoundState? State = null);
public sealed record FxSoundChange(FxSoundChangeOutcome Outcome, FxSoundStatus Status);

public interface IFxSoundIntegration
{
    Task<FxSoundStatus> RefreshAsync(CancellationToken cancellationToken = default);
    Task<FxSoundChange> SetProcessingAsync(bool enabled, CancellationToken cancellationToken = default);
    Task<FxSoundChange> SelectOutputAsync(string output, CancellationToken cancellationToken = default);
    Task<FxSoundChange> SelectPresetAsync(string preset, CancellationToken cancellationToken = default);
}
