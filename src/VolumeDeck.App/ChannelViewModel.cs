using System.Windows.Input;
using System.Windows.Media;
using VolumeDeck.Core;

namespace VolumeDeck.App;

internal enum ChannelEdit { Favorite, Pin, Hide, Left, Right }

internal sealed class ChannelViewModel(string? applicationId, string name, string? deviceId,
    Func<ChannelViewModel, double?, bool?, Task<AudioLevel?>>? write, Action<string> reportError,
    Action<ChannelViewModel, ChannelEdit> edit) : ObservableObject
{
    private string name = name;
    private AudioLevel? level;
    private double volume;
    private bool isMuted;
    private double peak;
    private ImageSource? icon;
    private bool mixed;
    private double channelWidth = 144;
    private bool favorite;
    private bool pinned;
    private bool hidden;
    private bool canMoveLeft;
    private bool canMoveRight;
    private bool dragging;
    private bool dropTarget;
    private ICommand? favoriteCommand, pinCommand, hideCommand, moveLeftCommand, moveRightCommand;
    private bool hasWindow;
    private bool retired;
    private bool writing;
    private int availabilityRevision;
    private double? pendingVolume;
    private bool? pendingMute;

    public string? ApplicationId { get; } = applicationId;
    public string? DeviceId { get; } = deviceId;
    public bool IsMaster => ApplicationId is null;
    public bool Available => !retired && level is not null;
    public string Name
    {
        get => name;
        set
        {
            if (Set(ref name, value))
                RefreshLabels();
        }
    }
    public string? ExecutablePath { get; set; }
    public double ChannelWidth { get => channelWidth; set => Set(ref channelWidth, value); }
    public bool IsFavorite { get => favorite; set => Set(ref favorite, value); }
    public bool IsPinned { get => pinned; set => Set(ref pinned, value); }
    public bool IsHidden
    {
        get => hidden;
        set
        {
            if (Set(ref hidden, value))
                Notify(nameof(HideLabel));
        }
    }
    public bool CanMoveLeft { get => canMoveLeft; set => Set(ref canMoveLeft, value); }
    public bool CanMoveRight { get => canMoveRight; set => Set(ref canMoveRight, value); }
    public bool IsDragging { get => dragging; set => Set(ref dragging, value); }
    public bool IsDropTarget { get => dropTarget; set => Set(ref dropTarget, value); }
    public ICommand FavoriteCommand => favoriteCommand ??= new ChannelCommand(() => edit(this, ChannelEdit.Favorite));
    public ICommand PinCommand => pinCommand ??= new ChannelCommand(() => edit(this, ChannelEdit.Pin));
    public ICommand HideCommand => hideCommand ??= new ChannelCommand(() => edit(this, ChannelEdit.Hide));
    public ICommand MoveLeftCommand => moveLeftCommand ??= new ChannelCommand(() => edit(this, ChannelEdit.Left));
    public ICommand MoveRightCommand => moveRightCommand ??= new ChannelCommand(() => edit(this, ChannelEdit.Right));
    public string HideLabel => AppResources.Text(IsHidden ? "ShowChannel" : "HiddenChannel");
    public string OptionsLabel => AppResources.Text("ChannelOptionsFor", Name);
    public bool HasWindow
    {
        get => hasWindow;
        set
        {
            if (Set(ref hasWindow, value))
                Notify(nameof(UnavailableLabel));
        }
    }
    public ImageSource? Icon { get => icon; set => Set(ref icon, value); }
    public double Peak { get => peak; set => Set(ref peak, Math.Round(value * 26) / 26); }
    public bool Mixed { get => mixed; set => Set(ref mixed, value); }
    public string MuteLabel => AppResources.Text(IsMuted ? "Unmute" : "Mute");
    public string VolumeLabel => AppResources.Text("VolumeOf", Name);
    public string MuteAutomationLabel => AppResources.Text("MuteOf", Name);
    public string UnavailableLabel => AppResources.Text(IsMaster ? "NoSelectedOutput" : HasWindow ? "NoAudioSession" : "ClosedApplication");

    public void RefreshLabels()
    {
        Notify(nameof(MuteLabel));
        Notify(nameof(VolumeLabel));
        Notify(nameof(MuteAutomationLabel));
        Notify(nameof(UnavailableLabel));
        Notify(nameof(HideLabel));
        Notify(nameof(OptionsLabel));
    }

    public double Volume
    {
        get => volume;
        set
        {
            if (!Available || !Set(ref volume, value))
                return;
            pendingVolume = value;
            _ = WritePendingAsync();
        }
    }

    public bool IsMuted
    {
        get => isMuted;
        set
        {
            if (!Available || !Set(ref isMuted, value))
                return;
            Notify(nameof(MuteLabel));
            pendingMute = value;
            _ = WritePendingAsync();
        }
    }

    public void Receive(AudioLevel? actual)
    {
        var wasAvailable = Available;
        level = actual;
        if (actual is null)
        {
            if (wasAvailable)
                availabilityRevision++;
            pendingVolume = null;
            pendingMute = null;
            Peak = 0;
        }
        if (Available != wasAvailable)
            Notify(nameof(Available));
        if (!writing || actual is null)
            ShowActual();
    }

    public void Retire()
    {
        retired = true;
        pendingVolume = null;
        pendingMute = null;
        Notify(nameof(Available));
    }

    private async Task WritePendingAsync()
    {
        if (writing || write is null)
            return;

        writing = true;
        try
        {
            while (Available && (pendingVolume is not null || pendingMute is not null))
            {
                var targetVolume = pendingVolume;
                var targetMute = pendingMute;
                pendingVolume = null;
                pendingMute = null;
                var revision = availabilityRevision;
                var actual = await write(this, targetVolume, targetMute);
                if (revision == availabilityRevision && !retired)
                    level = actual;
                if (pendingVolume is not null || pendingMute is not null)
                    await Task.Delay(24);
            }
        }
        catch (Exception error)
        {
            pendingVolume = null;
            pendingMute = null;
            if (!retired)
            {
                System.Diagnostics.Trace.TraceWarning("Mixer write failed ({0:X8}).", error.HResult);
                reportError("AdjustError");
            }
        }
        finally
        {
            writing = false;
            Notify(nameof(Available));
            ShowActual();
        }
    }

    private void ShowActual()
    {
        Set(ref volume, Math.Round((level?.Volume ?? 0) * 100), nameof(Volume));
        if (Set(ref isMuted, level?.Muted ?? false, nameof(IsMuted)))
            Notify(nameof(MuteLabel));
    }

    private sealed class ChannelCommand(Action execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => execute();
    }
}
