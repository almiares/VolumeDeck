using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using VolumeDeck.Core;

namespace VolumeDeck.Audio.Windows;

public sealed class WindowsAudioMixer : IAudioDeviceProvider, IAudioSessionProvider, IAudioVolumeController,
    IAsyncDisposable
{
    private readonly Channel<Action> work = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<string, AudioSession> sessions = new(StringComparer.Ordinal);
    private readonly Timer recovery;
    private MMDeviceEnumerator? enumerator;
    private MMDevice? selected;
    private AudioSessionManager? sessionManager;
    private AudioEndpointVolume? master;
    private IReadOnlyList<AudioDevice> devices = [];
    private string? defaultId;
    private string? preferredId;
    private string? selectedId;
    private string? fault;
    private int refreshQueued;
    private int snapshotQueued;
    private int recoveryAttempts;

    private WindowsAudioMixer()
    {
        recovery = new Timer(_ => QueueRefresh(), null, Timeout.Infinite, Timeout.Infinite);
        var thread = new Thread(Run) { IsBackground = true, Name = "VolumeDeck Core Audio" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    public static async Task<WindowsAudioMixer> StartAsync()
    {
        var mixer = new WindowsAudioMixer();
        await mixer.ready.Task.ConfigureAwait(false);
        return mixer;
    }

    // Notifications run on the audio worker. Consumers should post to their dispatcher and return promptly.
    public event Action<MixerSnapshot>? Changed;

    public Task SelectDeviceAsync(string? deviceId) => InvokeAsync(() =>
    {
        if (deviceId is not null && !devices.Any(device => device.Id == deviceId))
            throw new ArgumentException("Unknown playback device.", nameof(deviceId));
        preferredId = deviceId;
        RefreshDevices();
        Notify();
    });

    public Task<MixerSnapshot> GetSnapshotAsync() => InvokeAsync(Snapshot);

    // The UI owns the sampling cadence and can stop requesting samples while hidden.
    public Task<AudioPeaks> ReadPeaksAsync() => InvokeAsync(() =>
    {
        var masterPeak = ReadPeak(() => selected?.AudioMeterInformation.MasterPeakValue ?? 0);
        var peaks = new Dictionary<string, float>(sessions.Count, StringComparer.Ordinal);
        foreach (var session in sessions.Values)
        {
            var id = session.Application.Id;
            var peak = ReadPeak(() => session.Control.AudioMeterInformation.MasterPeakValue);
            peaks[id] = Math.Max(peak, peaks.GetValueOrDefault(id));
        }
        return new AudioPeaks(selectedId, masterPeak, peaks);
    });

    public Task SetMasterVolumeAsync(string deviceId, float volume) => ChangeMaster(deviceId,
        control => control.MasterVolumeLevelScalar = CheckVolume(volume));

    public Task SetMasterMuteAsync(string deviceId, bool muted) => ChangeMaster(deviceId, control => control.Mute = muted);

    public Task SetApplicationVolumeAsync(string deviceId, string applicationId, float volume)
    {
        CheckVolume(volume);
        return ChangeApplication(deviceId, applicationId, control => control.Volume = volume);
    }

    public Task SetApplicationMuteAsync(string deviceId, string applicationId, bool muted) =>
        ChangeApplication(deviceId, applicationId, control => control.Mute = muted);

    public ValueTask DisposeAsync()
    {
        work.Writer.TryComplete();
        return new ValueTask(stopped.Task);
    }

    private void Run()
    {
        var initialized = false;
        try
        {
            Marshal.ThrowExceptionForHR(CoInitializeEx(IntPtr.Zero, 0));
            initialized = true;
            using var devicesEnumerator = new MMDeviceEnumerator();
            enumerator = devicesEnumerator;
            using var notifications = devicesEnumerator.CreateNotificationClient(useSynchronizationContext: false);
            notifications.DeviceAdded += (_, _) => QueueRefresh();
            notifications.DeviceRemoved += (_, _) => QueueRefresh();
            notifications.DeviceStateChanged += (_, _) => QueueRefresh();
            notifications.DefaultDeviceChanged += (_, args) =>
            {
                if (args.Flow == DataFlow.Render && args.Role == Role.Multimedia)
                    QueueRefresh();
            };
            try
            {
                RefreshDevices();
                ready.SetResult();
                while (work.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
                    if (work.Reader.TryRead(out var action))
                        action();
            }
            finally
            {
                ReleaseDevice();
            }
        }
        catch (Exception error)
        {
            ready.TrySetException(error);
            work.Writer.TryComplete(error);
            stopped.TrySetException(error);
        }
        finally
        {
            recovery.Dispose();
            if (initialized)
                CoUninitialize();
            stopped.TrySetResult();
        }
    }

    private void RefreshDevices()
    {
        try
        {
            using var endpoints = enumerator!.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.All);
            var discovered = new List<AudioDevice>();
            foreach (var device in endpoints)
            {
                using (device)
                {
                    var name = device.FriendlyName;
                    var state = device.State switch
                    {
                        DeviceState.Active => AudioDeviceState.Active,
                        DeviceState.Disabled => AudioDeviceState.Disabled,
                        DeviceState.Unplugged => AudioDeviceState.Unplugged,
                        _ => AudioDeviceState.NotPresent
                    };
                    var isFxSound = string.Equals(device.DeviceFriendlyName, "FxSound Audio Enhancer", StringComparison.OrdinalIgnoreCase);
                    discovered.Add(new AudioDevice(device.ID, name, state, isFxSound));
                }
            }

            devices = discovered.AsReadOnly();
            enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var defaultDevice);
            using (defaultDevice)
                defaultId = defaultDevice?.ID;
            var nextId = MixerDeviceSelection.Resolve(devices, preferredId, defaultId);
            if (nextId != selectedId)
            {
                ReleaseDevice();
                if (nextId is not null)
                    AttachDevice(nextId);
            }

            fault = selected is not null && sessionManager is null ? "Audio sessions unavailable on this output." : null;
            recoveryAttempts = 0;
            recovery.Change(Timeout.Infinite, Timeout.Infinite);
        }
        catch (COMException error)
        {
            MarkDeviceUnavailable(error);
        }
    }

    private void AttachDevice(string deviceId)
    {
        selected = enumerator!.GetDevice(deviceId);
        selectedId = deviceId;
        master = selected.AudioEndpointVolume;
        master.OnVolumeNotification += OnMasterChanged;
        var manager = selected.AudioSessionManager;
        SessionCollection existingSessions;
        try
        {
            existingSessions = manager.Sessions;
        }
        catch (InvalidOperationException error)
        {
            Trace.TraceWarning("Audio session enumeration is unavailable ({0:X8}).", error.HResult);
            return;
        }

        sessionManager = manager;
        manager.OnSessionCreated += OnSessionCreated;
        var count = existingSessions.Count;
        for (var index = 0; index < count; index++)
            AddSession(existingSessions[index]);
    }

    private void ReleaseDevice()
    {
        if (master is not null)
            master.OnVolumeNotification -= OnMasterChanged;
        if (sessionManager is not null)
            sessionManager.OnSessionCreated -= OnSessionCreated;
        foreach (var session in sessions.Values)
            session.Dispose();
        sessions.Clear();
        // The MMDevice wrapper owns the endpoint volume, session manager and meters.
        selected?.Dispose();
        selected = null;
        selectedId = null;
        master = null;
        sessionManager = null;
    }

    private void OnMasterChanged(AudioVolumeNotificationData _) => QueueSnapshot();

    private void OnSessionCreated(object sender, AudioSessionControl control)
    {
        if (!work.Writer.TryWrite(() =>
        {
            if (ReferenceEquals(sender, sessionManager))
            {
                AddSession(control);
                Notify();
            }
            else
                control.Dispose();
        }))
            control.Dispose(); // A new wrapper has no registered event clients yet.
    }

    private void AddSession(AudioSessionControl control)
    {
        var retained = false;
        AudioSession? session = null;
        try
        {
            var id = control.GetSessionInstanceIdentifier;
            if (control.State == AudioSessionState.AudioSessionStateExpired || sessions.ContainsKey(id))
                return;
            session = new AudioSession(control, remove => work.Writer.TryWrite(() =>
            {
                if (!sessions.TryGetValue(id, out var current) || !ReferenceEquals(current, session))
                    return;
                if (remove)
                {
                    sessions.Remove(id);
                    current.Dispose();
                }
                QueueSnapshot();
            }));
            _ = session.Level;
            session.Subscribe();
            sessions.Add(id, session);
            retained = true;
        }
        catch (Exception error) when (error is COMException or NotSupportedException)
        {
            Trace.TraceWarning("Could not attach an audio session ({0:X8}).", error.HResult);
        }
        finally
        {
            if (!retained)
            {
                if (session is null)
                    control.Dispose();
                else
                    session.Dispose();
            }
        }
    }

    private MixerSnapshot Snapshot()
    {
        AudioLevel? masterLevel = null;
        if (master is not null)
        {
            try { masterLevel = new AudioLevel(master.MasterVolumeLevelScalar, master.Mute); }
            catch (COMException error) { MarkDeviceUnavailable(error); }
        }

        var reading = new List<(AudioSession Session, AudioLevel Level, bool IsActive)>();
        var ended = new List<string>();
        foreach (var (id, session) in sessions)
        {
            try
            {
                var state = session.Control.State;
                var active = state == AudioSessionState.AudioSessionStateActive;
                if (state == AudioSessionState.AudioSessionStateExpired || (!active && session.OwnerExited))
                    ended.Add(id);
                else
                    reading.Add((session, session.Level, active));
            }
            catch (COMException error) { Trace.TraceWarning("Could not read an audio session ({0:X8}).", error.HResult); }
        }
        foreach (var id in ended)
        {
            if (sessions.Remove(id, out var session))
                session.Dispose();
        }

        var applications = reading.GroupBy(item => item.Session.Application.Id).Select(group =>
        {
            var identity = group.First().Session.Application;
            var levels = group.Select(item => item.Level).ToArray();
            var highest = levels.Max(level => level.Volume);
            return new AudioApplication(identity.Id, identity.Name, identity.ExecutablePath,
                new AudioLevel(highest, levels.All(level => level.Muted)),
                levels.Any(level => highest - level.Volume > 0.0001f),
                levels.Any(level => level.Muted != levels[0].Muted), group.Any(item => item.IsActive), levels.Length);
        }).OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToList().AsReadOnly();
        return new MixerSnapshot(devices, defaultId, preferredId, selectedId, masterLevel, applications, fault);
    }

    private Task ChangeMaster(string deviceId, Action<AudioEndpointVolume> change) => InvokeAsync(() =>
    {
        CheckDevice(deviceId);
        try { change(master!); }
        finally { Notify(); }
    });

    private Task ChangeApplication(string deviceId, string applicationId, Action<SimpleAudioVolume> change) => InvokeAsync(() =>
    {
        CheckDevice(deviceId);
        var targets = sessions.Values.Where(session => session.Application.Id == applicationId).ToArray();
        if (targets.Length == 0)
            throw new InvalidOperationException("The application has no remaining sessions on this device.");

        var failures = 0;
        foreach (var session in targets)
        {
            try { change(session.Volume); }
            catch (COMException error)
            {
                failures++;
                Trace.TraceWarning("Could not change an audio session ({0:X8}).", error.HResult);
            }
        }
        Notify();
        if (failures > 0)
            throw new InvalidOperationException($"Could not change {failures} of {targets.Length} audio sessions.");
    });

    private void CheckDevice(string deviceId)
    {
        if (selectedId != deviceId || master is null)
            throw new InvalidOperationException("The selected playback device changed or is unavailable.");
    }

    private void MarkDeviceUnavailable(COMException error)
    {
        ReleaseDevice();
        fault = $"Core Audio error 0x{error.HResult:X8}";
        Trace.TraceWarning("{0}", fault);
        if (recoveryAttempts++ < 5)
            recovery.Change(TimeSpan.FromMilliseconds(500), Timeout.InfiniteTimeSpan);
    }

    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref refreshQueued, 1) == 0)
            work.Writer.TryWrite(() =>
            {
                Interlocked.Exchange(ref refreshQueued, 0);
                RefreshDevices();
                Notify();
            });
    }

    private void QueueSnapshot()
    {
        if (Interlocked.Exchange(ref snapshotQueued, 1) == 0)
            work.Writer.TryWrite(() =>
            {
                Interlocked.Exchange(ref snapshotQueued, 0);
                Notify();
            });
    }

    private void Notify()
    {
        var listeners = Changed;
        if (listeners is null)
            return;
        var snapshot = Snapshot();
        foreach (Action<MixerSnapshot> listener in listeners.GetInvocationList())
        {
            try { listener(snapshot); }
            catch (Exception error) { Trace.TraceWarning("Audio subscriber error ({0:X8}).", error.HResult); }
        }
    }

    private Task InvokeAsync(Action action) => InvokeAsync(() => { action(); return true; });

    private Task<T> InvokeAsync<T>(Func<T> action)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!work.Writer.TryWrite(() =>
        {
            try { result.SetResult(action()); }
            catch (Exception error) { result.SetException(error); }
        }))
            result.SetException(new ObjectDisposedException(nameof(WindowsAudioMixer)));
        return result.Task;
    }

    private static float ReadPeak(Func<float> read)
    {
        try { return read(); }
        catch (Exception error) when (error is COMException or NotSupportedException) { return 0; }
    }

    private static float CheckVolume(float volume)
    {
        if (!float.IsFinite(volume) || volume is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(volume), "Volume must be between zero and one.");
        return volume;
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(IntPtr reserved, uint concurrency);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();
}
