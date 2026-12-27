using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using VolumeDeck.Core;

namespace VolumeDeck.App;

internal sealed class MixerViewModel : ObservableObject, IDisposable
{
    private readonly Dispatcher dispatcher;
    private readonly DispatcherTimer meterTimer;
    private readonly SettingsSession settings;
    private readonly Dictionary<string, Task<ImageSource?>> icons = new(StringComparer.OrdinalIgnoreCase);
    private IAudioDeviceProvider? devices;
    private IAudioSessionProvider? sessions;
    private IAudioVolumeController? volumes;
    private MixerSnapshot? queuedSnapshot;
    private int snapshotPosted;
    private string? deviceId;
    private ChannelViewModel master;
    private IReadOnlyList<OutputChoice> outputs = [];
    private OutputChoice? selectedOutput;
    private string? outputName;
    private string? error;
    private string emptyKey = "Connecting";
    private MixerSnapshot? latest;
    private IReadOnlyList<OpenApplication> openApplications = [];
    private readonly HashSet<string> seenWithWindow = [];
    private IReadOnlyList<ChannelPreference> channelLayout = [];
    private bool isHiddenDrawerOpen;
    private double hiddenChannelLimit = double.PositiveInfinity;
    private bool meterBusy;
    private bool metersVisible;
    private bool updatingSelection;
    private bool engineFault;
    private SettingsDocument observedSettings;
    private bool disposed;
    private int selectionWrites;

    public MixerViewModel(Dispatcher dispatcher, SettingsSession settings)
    {
        this.dispatcher = dispatcher;
        this.settings = settings;
        observedSettings = settings.Document;
        settings.Changed += RefreshPreferences;
        master = CreateChannel(null, "Master", null);
        meterTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(40)
        };
        meterTimer.Tick += ReadMeters;
    }

    public ObservableCollection<ChannelViewModel> Channels { get; } = [];
    public ObservableCollection<ChannelViewModel> HiddenChannels { get; } = [];
    public ChannelViewModel Master { get => master; private set => Set(ref master, value); }
    public IReadOnlyList<OutputChoice> Outputs { get => outputs; private set => Set(ref outputs, value); }
    public string OutputName => outputName ?? AppResources.Text("NoSelectedOutput");
    public string? Error => error is null ? null : AppResources.Text(error);
    public string EmptyMessage => AppResources.Text(emptyKey);
    public bool HasChannels => Channels.Count > 0;
    public bool HasHiddenChannels => HiddenChannels.Count > 0;
    public bool IsHiddenDrawerOpen { get => isHiddenDrawerOpen; set => Set(ref isHiddenDrawerOpen, value); }
    private bool OnlyAudioChannels => settings.Document.Preferences.OnlyAudioChannels;
    public double ChannelWidth => settings.Document.Preferences.ChannelWidth;
    public System.Windows.GridLength MasterSlotWidth => new(ChannelWidth + 12);
    public VolumeProfiles? Profiles { get; private set; }

    public OutputChoice? SelectedOutput
    {
        get => selectedOutput;
        set
        {
            if (Set(ref selectedOutput, value) && !updatingSelection && value is not null && devices is not null)
                _ = SelectOutputAsync(value.Id);
        }
    }

    public async Task ConnectAsync(IAudioDeviceProvider deviceProvider, IAudioSessionProvider sessionProvider,
        IAudioVolumeController volumeController)
    {
        devices = deviceProvider;
        sessions = sessionProvider;
        volumes = volumeController;
        Profiles = new VolumeProfiles(sessionProvider, volumeController);
        sessions.Changed += QueueSnapshot;
        Apply(await sessions.GetSnapshotAsync());
        SetMetersVisible(metersVisible);
    }

    public void SetMetersVisible(bool visible)
    {
        metersVisible = visible;
        if (visible && sessions is not null && !disposed)
            meterTimer.Start();
        else
            meterTimer.Stop();
    }

    public void UpdateOpenApplications(IReadOnlyList<OpenApplication> applications)
    {
        if (disposed || openApplications.SequenceEqual(applications))
            return;
        openApplications = applications;
        seenWithWindow.UnionWith(applications.Select(app => app.Id));
        UpdateChannels(latest?.Applications ?? []);
    }

    public void ReportError(string? key)
    {
        if (key != error)
        {
            error = key;
            Notify(nameof(Error));
        }
    }

    public void Dispose()
    {
        disposed = true;
        settings.Changed -= RefreshPreferences;
        meterTimer.Stop();
        if (sessions is not null)
            sessions.Changed -= QueueSnapshot;
        Master.Retire();
        foreach (var channel in Channels.Concat(HiddenChannels))
            channel.Retire();
    }

    private void QueueSnapshot(MixerSnapshot snapshot)
    {
        Interlocked.Exchange(ref queuedSnapshot, snapshot);
        if (Interlocked.Exchange(ref snapshotPosted, 1) == 0)
            dispatcher.BeginInvoke(DispatcherPriority.DataBind, DrainSnapshot);
    }

    private void DrainSnapshot()
    {
        Interlocked.Exchange(ref snapshotPosted, 0);
        if (Interlocked.Exchange(ref queuedSnapshot, null) is { } snapshot)
            Apply(snapshot);
    }

    private void Apply(MixerSnapshot snapshot)
    {
        if (disposed)
            return;

        latest = snapshot;
        UpdateOutputs(snapshot);
        Set(ref outputName, snapshot.Devices.FirstOrDefault(device => device.Id == snapshot.SelectedDeviceId)?.Name, nameof(OutputName));
        if (deviceId != snapshot.SelectedDeviceId)
        {
            deviceId = snapshot.SelectedDeviceId;
            Master.Retire();
            Master = CreateChannel(null, "Master", deviceId);
            foreach (var channel in Channels.Concat(HiddenChannels))
                channel.Retire();
            Channels.Clear();
            HiddenChannels.Clear();
            Notify(nameof(HasChannels));
            Notify(nameof(HasHiddenChannels));
        }
        Master.Receive(snapshot.Master);
        UpdateChannels(snapshot.Applications);
        if (snapshot.Error is not null)
            ReportError("AudioUnavailable");
        else if (engineFault && error == "AudioUnavailable")
            ReportError(null);
        engineFault = snapshot.Error is not null;
    }

    private void UpdateOutputs(MixerSnapshot snapshot)
    {
        var available = snapshot.Devices.Where(device => device.State == AudioDeviceState.Active || device.Id == snapshot.PreferredDeviceId)
            .Select(device => new OutputChoice(device.Id, device.State == AudioDeviceState.Active
                ? device.Name : AppResources.Text("OutputDisconnected", device.Name)))
            .Prepend(new OutputChoice(null, AppResources.Text("OutputDefault"))).ToList();
        if (snapshot.PreferredDeviceId is not null && available.All(choice => choice.Id != snapshot.PreferredDeviceId))
            available.Add(new OutputChoice(snapshot.PreferredDeviceId, AppResources.Text("MissingOutput")));
        updatingSelection = true;
        try
        {
            var displayId = selectionWrites > 0 ? SelectedOutput?.Id : snapshot.PreferredDeviceId;
            var changed = !Outputs.SequenceEqual(available);
            if (changed)
                Outputs = available;
            SelectedOutput = Outputs.FirstOrDefault(choice => choice.Id == displayId) ?? Outputs[0];
            if (changed)
                Notify(nameof(SelectedOutput));
        }
        finally { updatingSelection = false; }
    }

    private void UpdateChannels(IReadOnlyList<AudioApplication> applications)
    {
        var live = MixerApplications.Combine(openApplications, applications, seenWithWindow);
        channelLayout = settings.Document.Channels.Concat(Channels.Concat(HiddenChannels)
                .Where(channel => live.ContainsKey(channel.ApplicationId!))
                .Select(channel => new ChannelPreference(channel.ApplicationId!, channel.Name, channel.ExecutablePath, false, false)))
            .Concat(live.Values.Select(app => new ChannelPreference(app.Identity.Id, app.Identity.Name, app.Identity.ExecutablePath, false, false)))
            .DistinctBy(channel => channel.Id).OrderByDescending(channel => channel.Pinned).ToArray();
        var visible = channelLayout.Where(item => MixerApplications.IsVisible(live.GetValueOrDefault(item.Id), item, OnlyAudioChannels)).ToArray();
        var hidden = channelLayout.Where(item => item.Hidden).ToArray();
        var hadVisible = HasChannels;
        var hadHidden = HasHiddenChannels;
        UpdateChannelList(Channels, visible, live);
        UpdateChannelList(HiddenChannels, hidden, live);
        if (hadVisible != HasChannels)
            Notify(nameof(HasChannels));
        if (hadHidden != HasHiddenChannels)
            Notify(nameof(HasHiddenChannels));

        var message = latest is null ? "Connecting" : deviceId is null && (OnlyAudioChannels || live.Count == 0) ? "NoAudioOutput"
            : OnlyAudioChannels ? "NoAudioChannelsShown"
            : live.Count > 0 || hidden.Length > 0 ? "NoVisibleChannels"
            : "NoOpenApplications";
        if (emptyKey != message)
        {
            emptyKey = message;
            Notify(nameof(EmptyMessage));
        }
    }

    private void UpdateChannelList(ObservableCollection<ChannelViewModel> channels, ChannelPreference[] targets,
        IReadOnlyDictionary<string, MixerApplication> live)
    {
        var visibleIds = targets.Select(item => item.Id).ToHashSet();
        for (var index = channels.Count - 1; index >= 0; index--)
        {
            if (visibleIds.Contains(channels[index].ApplicationId!))
                continue;
            channels[index].Retire();
            channels.RemoveAt(index);
        }

        var existing = channels.ToDictionary(channel => channel.ApplicationId!);
        for (var targetIndex = 0; targetIndex < targets.Length; targetIndex++)
        {
            var preference = targets[targetIndex];
            var id = preference.Id;
            live.TryGetValue(id, out var app);
            var label = id == "system-sounds" ? AppResources.Text("SystemSounds") : app?.Identity.Name ?? preference.Name;
            var executable = app?.Identity.ExecutablePath ?? preference.ExecutablePath;
            if (!existing.TryGetValue(id, out var channel))
            {
                channel = CreateChannel(id, label, deviceId);
                channels.Insert(targetIndex, channel);
            }
            else if (channels.IndexOf(channel) is var presentIndex && presentIndex != targetIndex)
                channels.Move(presentIndex, targetIndex);

            if (executable != channel.ExecutablePath)
            {
                channel.ExecutablePath = executable;
                channel.Icon = null;
                if (executable is not null)
                    _ = LoadIconAsync(channel, executable);
            }
            channel.Name = label;
            channel.ChannelWidth = preference.Hidden ? Math.Min(ChannelWidth, hiddenChannelLimit) : ChannelWidth;
            channel.IsFavorite = preference.Favorite;
            channel.IsPinned = preference.Pinned;
            channel.IsHidden = preference.Hidden;
            channel.CanMoveLeft = targetIndex > 0 && targets[targetIndex - 1].Pinned == preference.Pinned;
            channel.CanMoveRight = targetIndex < targets.Length - 1 && targets[targetIndex + 1].Pinned == preference.Pinned;
            channel.HasWindow = app?.HasWindow == true;
            channel.Mixed = app?.Audio is { } audio && (audio.HasMixedVolume || audio.HasMixedMute);
            channel.Receive(app?.Audio?.Level);
        }
    }

    private ChannelViewModel CreateChannel(string? id, string name, string? output) =>
        new(id, name, output, WriteChannelAsync, ReportError, EditChannel) { ChannelWidth = ChannelWidth };

    public void MoveChannel(ChannelViewModel source, ChannelViewModel target)
    {
        var group = source.IsHidden ? HiddenChannels : Channels;
        var fromIndex = group.IndexOf(source);
        var toIndex = group.IndexOf(target);
        if (source.ApplicationId is not { } from || target.ApplicationId is not { } to
            || fromIndex < 0 || toIndex < 0 || fromIndex == toIndex)
            return;
        var moved = MixerApplications.Move(channelLayout, from, to);
        if (!ReferenceEquals(moved, channelLayout))
        {
            group.Move(fromIndex, toIndex);
            settings.Update(settings.Document with { Channels = moved });
        }
    }

    public void SetHiddenChannelWidth(double availableWidth)
    {
        var limit = Math.Max(132, availableWidth);
        if (limit == hiddenChannelLimit)
            return;
        hiddenChannelLimit = limit;
        foreach (var channel in HiddenChannels)
            channel.ChannelWidth = Math.Min(ChannelWidth, hiddenChannelLimit);
    }

    private void EditChannel(ChannelViewModel channel, ChannelEdit edit)
    {
        var group = channel.IsHidden ? HiddenChannels : Channels;
        var index = group.IndexOf(channel);
        if (index < 0)
            return;
        if (edit is ChannelEdit.Left or ChannelEdit.Right)
        {
            var target = index + (edit == ChannelEdit.Left ? -1 : 1);
            if (target >= 0 && target < group.Count)
                MoveChannel(channel, group[target]);
            return;
        }

        var layout = channelLayout.Select(item => item.Id != channel.ApplicationId ? item : edit switch
        {
            ChannelEdit.Favorite => item with { Favorite = !item.Favorite },
            ChannelEdit.Pin => item with { Pinned = !item.Pinned },
            ChannelEdit.Hide => item with { Hidden = !item.Hidden },
            _ => item
        }).ToArray();
        settings.Update(settings.Document with { Channels = layout });
    }

    private void RefreshPreferences()
    {
        var previous = observedSettings;
        observedSettings = settings.Document;
        var oldPreferences = previous.Preferences;
        var preferences = observedSettings.Preferences;
        var layoutChanged = !ReferenceEquals(previous.Channels, observedSettings.Channels);
        if (previous.Channels.Count > 0 && observedSettings.Channels.Count == 0)
        {
            foreach (var channel in Channels.Concat(HiddenChannels))
                channel.Retire();
            Channels.Clear();
            HiddenChannels.Clear();
            Notify(nameof(HasChannels));
            Notify(nameof(HasHiddenChannels));
        }
        if (oldPreferences.ChannelWidth != preferences.ChannelWidth)
        {
            Master.ChannelWidth = ChannelWidth;
            foreach (var channel in Channels.Concat(HiddenChannels))
                channel.ChannelWidth = channel.IsHidden ? Math.Min(ChannelWidth, hiddenChannelLimit) : ChannelWidth;
            Notify(nameof(ChannelWidth));
            Notify(nameof(MasterSlotWidth));
        }
        if (oldPreferences.Language != preferences.Language)
        {
            Master.RefreshLabels();
            foreach (var channel in Channels.Concat(HiddenChannels))
                channel.RefreshLabels();
            Notify(nameof(Error));
            Notify(nameof(EmptyMessage));
            Notify(nameof(OutputName));
            if (latest is not null)
                UpdateOutputs(latest);
            layoutChanged = true;
        }
        if (layoutChanged || oldPreferences.OnlyAudioChannels != preferences.OnlyAudioChannels)
            UpdateChannels(latest?.Applications ?? []);
    }

    private async Task SelectOutputAsync(string? id)
    {
        selectionWrites++;
        try
        {
            ReportError(null);
            await devices!.SelectDeviceAsync(id);
        }
        catch (Exception failure)
        {
            Trace.TraceWarning("Could not select output ({0:X8}).", failure.HResult);
            if (!disposed)
                ReportError("SelectError");
        }
        finally { selectionWrites--; }

        if (!disposed && selectionWrites == 0)
        {
            try { Apply(await sessions!.GetSnapshotAsync()); }
            catch (ObjectDisposedException) { }
        }
    }

    private async Task<AudioLevel?> WriteChannelAsync(ChannelViewModel channel, double? volume, bool? muted)
    {
        ReportError(null);
        var output = channel.DeviceId!;
        if (volume is { } value)
            await (channel.IsMaster ? volumes!.SetMasterVolumeAsync(output, (float)(value / 100))
                : volumes!.SetApplicationVolumeAsync(output, channel.ApplicationId!, (float)(value / 100)));
        if (muted is { } isMuted && channel.Available)
            await (channel.IsMaster ? volumes!.SetMasterMuteAsync(output, isMuted)
                : volumes!.SetApplicationMuteAsync(output, channel.ApplicationId!, isMuted));
        var snapshot = await sessions!.GetSnapshotAsync();
        if (output != snapshot.SelectedDeviceId)
            return null;
        return channel.IsMaster ? snapshot.Master : snapshot.Applications.FirstOrDefault(app => app.Id == channel.ApplicationId)?.Level;
    }

    private async void ReadMeters(object? sender, EventArgs args)
    {
        if (meterBusy || !metersVisible || disposed || deviceId is null || sessions is null)
            return;
        meterBusy = true;
        try
        {
            var values = await sessions.ReadPeaksAsync();
            if (!disposed && metersVisible && values.DeviceId == deviceId)
            {
                Master.Peak = values.Master;
                foreach (var channel in Channels)
                    channel.Peak = values.Applications.GetValueOrDefault(channel.ApplicationId!);
                if (IsHiddenDrawerOpen)
                    foreach (var channel in HiddenChannels)
                        channel.Peak = values.Applications.GetValueOrDefault(channel.ApplicationId!);
            }
        }
        catch (Exception error) { Trace.TraceWarning("Meter read failed ({0:X8}).", error.HResult); }
        finally { meterBusy = false; }
    }

    private async Task LoadIconAsync(ChannelViewModel channel, string path)
    {
        if (!icons.TryGetValue(path, out var iconTask))
            icons[path] = iconTask = Task.Run(() => ApplicationIcon.Read(path));
        if (await iconTask is { } icon && channel.ExecutablePath == path)
            channel.Icon = icon;
    }

    public sealed record OutputChoice(string? Id, string Label);
}
