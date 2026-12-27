using VolumeDeck.Core;

namespace VolumeDeck.Integrations.FxSound;

public sealed class FxSoundCli : IFxSoundIntegration
{
    public const string SupportedVersion = "1.2.17.0";
    private readonly IFxSoundTransport transport;
    private readonly SemaphoreSlim gate = new(1);

    public FxSoundCli() : this(new WindowsFxSoundTransport()) { }

    internal FxSoundCli(IFxSoundTransport transport) => this.transport = transport;

    public Task<FxSoundStatus> RefreshAsync(CancellationToken cancellationToken = default) =>
        SerializeAsync(async () => await ReadAsync(transport.Locate(), cancellationToken).ConfigureAwait(false), cancellationToken);

    public Task<FxSoundChange> SetProcessingAsync(bool enabled, CancellationToken cancellationToken = default) =>
        ChangeAsync(enabled ? "--power=1" : "--power=0", state => state.ProcessingEnabled == enabled,
            _ => true, requiresProcessing: false, cancellationToken);

    public Task<FxSoundChange> SelectOutputAsync(string output, CancellationToken cancellationToken = default) =>
        ChangeAsync(FormatChoice("--output", output), state => state.Output == output,
            state => state.Outputs.Count(name => name == output) == 1, requiresProcessing: false, cancellationToken);

    public Task<FxSoundChange> SelectPresetAsync(string preset, CancellationToken cancellationToken = default) =>
        ChangeAsync(FormatChoice("--preset", preset), state => state.Preset == preset,
            state => state.Presets.Count(item => item.Name == preset) == 1, requiresProcessing: true, cancellationToken);

    private Task<FxSoundChange> ChangeAsync(string? command, Func<FxSoundState, bool> matches,
        Func<FxSoundState, bool> isAvailable, bool requiresProcessing, CancellationToken cancellationToken) =>
        SerializeAsync(async () =>
        {
            var installation = transport.Locate();
            var before = await ReadAsync(installation, cancellationToken).ConfigureAwait(false);
            if (before.State is not { } state)
                return new FxSoundChange(FxSoundChangeOutcome.Unavailable, before);
            if (command is null || !isAvailable(state))
                return new FxSoundChange(FxSoundChangeOutcome.UnknownChoice, before);
            if (matches(state))
                return new FxSoundChange(FxSoundChangeOutcome.Confirmed, before);
            if (requiresProcessing && !state.ProcessingEnabled)
                return new FxSoundChange(FxSoundChangeOutcome.RequiresProcessing, before);

            // FxSound itself saves the current draft when leaving a modified preset, including via a device association.
            if (state.SelectedPresetModified)
                return new FxSoundChange(FxSoundChangeOutcome.ModifiedPreset, before);

            var sent = await transport.SendAsync(installation, command, cancellationToken).ConfigureAwait(false);
            var after = await ReadAsync(installation, cancellationToken).ConfigureAwait(false);
            if (sent && after.State is { } confirmed && matches(confirmed))
                return new FxSoundChange(FxSoundChangeOutcome.Confirmed, after);

            // Device switches may settle asynchronously. Re-read once without resending the write.
            if (sent && after.State is not null)
            {
                await Task.Delay(350, cancellationToken).ConfigureAwait(false);
                after = await ReadAsync(installation, cancellationToken).ConfigureAwait(false);
                if (after.State is { } settled && matches(settled))
                    return new FxSoundChange(FxSoundChangeOutcome.Confirmed, after);
            }
            return new FxSoundChange(FxSoundChangeOutcome.Unconfirmed, after);
        }, cancellationToken);

    private async Task<FxSoundStatus> ReadAsync(FxSoundInstallation installation, CancellationToken cancellationToken)
    {
        if (installation.Availability != FxSoundAvailability.Ready)
            return new(installation.Availability, installation.Version);
        var response = await transport.ReadFreshStatusAsync(installation, cancellationToken).ConfigureAwait(false);
        var availability = response is null ? FxSoundAvailability.Unresponsive
            : IsSupported(response.Version) ? FxSoundAvailability.Ready : FxSoundAvailability.UnsupportedVersion;
        return new(availability, response?.Version ?? installation.Version,
            availability == FxSoundAvailability.Ready ? response!.State : null);
    }

    private async Task<T> SerializeAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return await Task.Run(operation, cancellationToken).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    internal static bool IsSupported(string? version) => version is SupportedVersion or "1.2.17";

    // FxSound's parser expects quotes around the value after '=', and does not define a literal quote escape.
    private static string? FormatChoice(string flag, string value) => string.IsNullOrWhiteSpace(value)
        || value.Contains('"') || value.Any(char.IsControl) || value.Trim() != value
        ? null : $"{flag}=\"{value}\"";
}

internal sealed record FxSoundInstallation(FxSoundAvailability Availability, string? Version,
    string? Executable = null, int? ProcessId = null, DateTime? StartedUtc = null);

internal sealed record FxSoundResponse(string Version, FxSoundState State);

internal interface IFxSoundTransport
{
    FxSoundInstallation Locate();
    Task<FxSoundResponse?> ReadFreshStatusAsync(FxSoundInstallation installation, CancellationToken cancellationToken);
    Task<bool> SendAsync(FxSoundInstallation installation, string arguments, CancellationToken cancellationToken);
}
