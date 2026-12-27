using System.ComponentModel;
using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using VolumeDeck.Core;

namespace VolumeDeck.Audio.Windows;

internal sealed class AudioSession : IAudioSessionEventsHandler, IDisposable
{
    private readonly Action<bool> changed;
    private readonly uint processId;
    private Process? owner;
    private int ownerExited;

    public AudioSession(AudioSessionControl control, Action<bool> changed)
    {
        Control = control;
        this.changed = changed;
        if (control.IsSystemSoundsSession)
        {
            Application = new("system-sounds", "System Sounds", null);
            return;
        }
        processId = control.GetProcessID;
        var displayName = control.DisplayName;
        Application = WindowsApplicationIdentity.Find(processId)
            ?? new($"session:{control.GetSessionInstanceIdentifier}",
                string.IsNullOrWhiteSpace(displayName) || displayName.StartsWith('@') ? "Unknown application" : displayName.Trim(), null);
    }

    public AudioSessionControl Control { get; }
    public OpenApplication Application { get; }
    public bool OwnerExited => Volatile.Read(ref ownerExited) != 0;
    public SimpleAudioVolume Volume => Control.SimpleAudioVolume;
    public AudioLevel Level => new(Volume.Volume, Volume.Mute);

    public void Subscribe()
    {
        Control.RegisterEventClient(this);
        if (processId is 0 or > int.MaxValue)
            return;
        try
        {
            owner = Process.GetProcessById((int)processId);
            owner.Exited += OnOwnerExited;
            owner.EnableRaisingEvents = true;
        }
        catch (ArgumentException) { Volatile.Write(ref ownerExited, 1); }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        { /* Core Audio events remain available without a process handle. */ }
    }

    public void Dispose()
    {
        if (owner is not null)
        {
            owner.Exited -= OnOwnerExited;
            owner.Dispose();
        }
        // Disposing the wrapper unregisters its remaining event clients.
        Control.Dispose();
    }

    public void OnVolumeChanged(float volume, bool isMuted) => changed(false);
    public void OnDisplayNameChanged(string displayName) => changed(false);
    public void OnStateChanged(AudioSessionState state) => changed(state == AudioSessionState.AudioSessionStateExpired);
    public void OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason) => changed(true);
    public void OnIconPathChanged(string iconPath) { }
    public void OnChannelVolumeChanged(uint channelCount, IntPtr newVolumes, uint channelIndex) { }
    public void OnGroupingParamChanged(ref Guid groupingId) { }

    private void OnOwnerExited(object? sender, EventArgs args)
    {
        Volatile.Write(ref ownerExited, 1);
        changed(false);
    }
}
