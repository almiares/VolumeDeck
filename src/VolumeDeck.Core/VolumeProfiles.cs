using System.Runtime.InteropServices;

namespace VolumeDeck.Core;

public sealed record ProfileApplyResult(int Applied, int Unavailable, int Failed);

public sealed class VolumeProfiles(IAudioSessionProvider sessions, IAudioVolumeController volumes)
{
    public async Task<VolumeProfile> CaptureAsync(string name, Guid? id = null)
    {
        var snapshot = await sessions.GetSnapshotAsync().ConfigureAwait(false);
        return new VolumeProfile(id ?? Guid.NewGuid(), name, snapshot.Applications.Select(app =>
            new ProfileChannel(app.Id, app.Name, app.Level.Volume, app.Level.Muted)).ToArray(),
            snapshot.SelectedDeviceId, snapshot.Master);
    }

    public async Task<ProfileApplyResult> ApplyAsync(VolumeProfile profile)
    {
        var snapshot = await sessions.GetSnapshotAsync().ConfigureAwait(false);
        var available = snapshot.Applications.Select(app => app.Id).ToHashSet();
        var output = snapshot.SelectedDeviceId;
        var applied = 0;
        var unavailable = 0;
        var failed = 0;

        if (profile.Master is { } master)
        {
            if (output is not null && output == profile.MasterDeviceId && snapshot.Master is not null)
                await ApplyLevel(() => volumes.SetMasterVolumeAsync(output, master.Volume),
                    () => volumes.SetMasterMuteAsync(output, master.Muted), master.Muted).ConfigureAwait(false);
            else
                unavailable++;
        }

        foreach (var channel in profile.Channels)
        {
            if (output is null || !available.Contains(channel.Id))
            {
                unavailable++;
                continue;
            }
            await ApplyLevel(() => volumes.SetApplicationVolumeAsync(output, channel.Id, channel.Volume),
                () => volumes.SetApplicationMuteAsync(output, channel.Id, channel.Muted), channel.Muted).ConfigureAwait(false);
        }

        return new(applied, unavailable, failed);

        async Task ApplyLevel(Func<Task> setVolume, Func<Task> setMute, bool muted)
        {
            try
            {
                // Silence before raising a muted target; set the level before unmuting an audible target.
                if (muted)
                    await setMute().ConfigureAwait(false);
                await setVolume().ConfigureAwait(false);
                if (!muted)
                    await setMute().ConfigureAwait(false);
                applied++;
            }
            catch (Exception error) when (error is InvalidOperationException or COMException)
            {
                failed++;
            }
        }
    }
}
