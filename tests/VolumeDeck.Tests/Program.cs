using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using VolumeDeck.Audio.Windows;
using VolumeDeck.Core;
using VolumeDeck.Integrations.FxSound;

try
{
    if (args is ["--window-fixture"])
    {
        WindowFixture.Show();
        return 0;
    }

    VerifyDeviceSelection();
    Console.WriteLine("PASS: device selection and simulated HDMI recovery");

    if (args.Length == 0)
    {
        await PreferencesChecks.RunAsync();
        await FxSoundChecks.RunAsync();
        VerifyOpenApplicationProjection();
        return 0;
    }

    if (args[0] == "--existing-session")
    {
        using var enumerator = new MMDeviceEnumerator();
        using var output = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        using var player = new WasapiPlayerBuilder().WithDevice(output).Build();
        player.Init(new QuietTestSignal());
        player.Play();
        // The WASAPI client and session exist before VolumeDeck starts.
        await using var existingMixer = await WindowsAudioMixer.StartAsync();
        var initial = await existingMixer.GetSnapshotAsync();
        Require(initial.Applications.Any(app => string.Equals(Path.GetFileNameWithoutExtension(app.ExecutablePath),
            "VolumeDeck.Tests", StringComparison.OrdinalIgnoreCase)), "The startup snapshot missed an existing audio session.");
        Console.WriteLine("PASS: the first mixer snapshot includes a session started before the engine");
        return 0;
    }

    if (args[0] == "--fx-status")
    {
        var fx = await new FxSoundCli().RefreshAsync();
        Console.WriteLine($"FxSound: {fx.Availability}, version {fx.Version ?? "unknown"}");
        if (fx.State is { } state)
            Console.WriteLine($"Processing: {state.ProcessingEnabled}, outputs: {state.Outputs.Count}, built-in presets: {state.Presets.Count(item => !item.IsCustom)}, custom presets: {state.Presets.Count(item => item.IsCustom)}");
        return fx.Availability == FxSoundAvailability.Ready ? 0 : 2;
    }

    await using var mixer = await WindowsAudioMixer.StartAsync();
    var snapshot = await mixer.GetSnapshotAsync();
    if (args is ["--inspect-app", var executableName])
    {
        var peaks = await mixer.ReadPeaksAsync();
        var apps = snapshot.Applications.Where(app => string.Equals(
            Path.GetFileNameWithoutExtension(app.ExecutablePath), executableName, StringComparison.OrdinalIgnoreCase));
        foreach (var app in apps)
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                app.Name,
                app.Level.Volume,
                app.Level.Muted,
                app.IsActive,
                app.SessionCount,
                Peak = peaks.Applications.GetValueOrDefault(app.Id)
            }));
        }
        return 0;
    }
    if (args[0] == "--list")
    {
        foreach (var device in snapshot.Devices.Where(device => device.State == AudioDeviceState.Active))
            Console.WriteLine($"{device.Name} | FxSound={device.IsFxSound} | Default={device.Id == snapshot.DefaultDeviceId}");
        Console.WriteLine($"Master: {snapshot.Master} | Groups: {snapshot.Applications.Count} | Error: {snapshot.Error ?? "none"}");
        Require(snapshot.Master is not null, "Core Audio did not provide a master control.");
        _ = await mixer.ReadPeaksAsync();
        return 0;
    }

    var deviceId = args.Length == 2 ? FindOutput(snapshot, args[1]).Id
        : snapshot.SelectedDeviceId ?? throw new InvalidOperationException("No active playback endpoint.");
    if (args[0] == "--switch")
    {
        await VerifyDeviceSwitch(mixer, deviceId);
        return 0;
    }
    await mixer.SelectDeviceAsync(deviceId);
    var updates = Channel.CreateUnbounded<MixerSnapshot>();
    mixer.Changed += update => updates.Writer.TryWrite(update);
    switch (args[0])
    {
        case "--master":
            await VerifyMaster(mixer, updates.Reader, deviceId);
            break;
        case "--sessions":
            await VerifySession(mixer, updates.Reader, deviceId);
            break;
        case "--hdmi":
            await VerifyPhysicalHdmi(mixer, updates.Reader, deviceId);
            break;
        case "--hdmi-reconnect":
            await VerifyHdmiReconnect(mixer, updates.Reader, deviceId);
            break;
        case "--hdmi-tone":
            await PlayHdmiTone(mixer, deviceId);
            break;
        default:
            throw new ArgumentException("Expected --list, --switch, --master, --sessions, --hdmi, --hdmi-reconnect or --hdmi-tone.");
    }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"FAIL: {error}");
    return 1;
}

static void VerifyDeviceSelection()
{
    var hdmi = new AudioDevice("hdmi", "HDMI", AudioDeviceState.Active, false);
    var fxSound = new AudioDevice("fx", "FxSound", AudioDeviceState.Active, true);
    var disconnected = hdmi with { State = AudioDeviceState.Unplugged };
    Require(MixerDeviceSelection.Resolve([hdmi, fxSound], "hdmi", "fx") == "hdmi", "Explicit HDMI selection.");
    Require(MixerDeviceSelection.Resolve([disconnected, fxSound], "hdmi", "fx") == "fx", "Fallback during HDMI loss.");
    Require(MixerDeviceSelection.Resolve([disconnected], "hdmi", "hdmi") is null, "No available output during suspension.");
    Require(MixerDeviceSelection.Resolve([hdmi, fxSound], "hdmi", "fx") == "hdmi", "HDMI recovery with explicit selection.");
    Require(MixerDeviceSelection.Resolve([hdmi, fxSound], null, "fx") == "fx", "Windows default is respected.");
}

static void VerifyOpenApplicationProjection()
{
    var browser = new OpenApplication("browser", "Browser", null);
    var editor = new OpenApplication("editor", "Editor", null);
    var seen = new HashSet<string> { browser.Id, editor.Id };
    var browserSession = new AudioApplication(browser.Id, "Browser", null, new(0.8f, false), false, false, true, 1);
    var initial = MixerApplications.Combine([browser, editor], [browserSession], seen);
    Require(initial.Count == 2 && initial[browser.Id].Audio == browserSession && initial[editor.Id].Audio is null,
        "The initial application list did not merge window and audio identities.");

    var afterClose = MixerApplications.Combine([], [browserSession with { IsActive = false }], seen);
    Require(afterClose.Count == 0, "A closed application's dormant audio session remained visible.");
    var background = MixerApplications.Combine([], [browserSession], seen);
    Require(background.Count == 1 && !background[browser.Id].HasWindow, "An active background session was hidden.");
    Console.WriteLine("PASS: startup applications, one channel per identity, closure and active background audio");

    var pinned = new ChannelPreference(editor.Id, editor.Name, null, false, true);
    Require(MixerApplications.IsVisible(initial[editor.Id], null, onlyAudioChannels: false)
        && !MixerApplications.IsVisible(initial[editor.Id], pinned, onlyAudioChannels: true),
        "The audio filter did not hide an open silent application.");
    var paused = initial[browser.Id] with { Audio = browserSession with { IsActive = false } };
    var hiddenBrowser = new ChannelPreference(browser.Id, browser.Name, null, false, false) { Hidden = true };
    Require(MixerApplications.IsVisible(paused, null, onlyAudioChannels: true)
        && MixerApplications.IsVisible(null, pinned, onlyAudioChannels: false)
        && !MixerApplications.IsVisible(null, pinned with { Hidden = true }, onlyAudioChannels: false)
        && !MixerApplications.IsVisible(paused, hiddenBrowser, onlyAudioChannels: true),
        "Visibility did not preserve available paused sessions or honor explicit hiding.");
    Console.WriteLine("PASS: audio-only filter, explicit hiding, paused sessions and pinned channels");

    var left = hiddenBrowser with { Id = "left", Hidden = false };
    var right = left with { Id = "right" };
    ChannelPreference[] layout = [pinned, left, hiddenBrowser, right];
    Require(MixerApplications.Move(layout, "left", "right").Select(item => item.Id)
        .SequenceEqual(["editor", "browser", "right", "left"]), "Dragging right did not persist the requested visible order.");
    Require(MixerApplications.Move(layout, "right", "left").Select(item => item.Id)
        .SequenceEqual(["editor", "right", "left", "browser"]), "Dragging left did not persist the requested visible order.");
    Require(ReferenceEquals(MixerApplications.Move(layout, "left", "editor"), layout)
        && ReferenceEquals(MixerApplications.Move(layout, "left", "browser"), layout),
        "A move crossed the pinned boundary or moved a channel into the hidden drawer.");
    Console.WriteLine("PASS: channel reordering in both directions preserves pinned and hidden groups");
}

static AudioDevice FindOutput(MixerSnapshot snapshot, string name) => snapshot.Devices.Single(device =>
    device.State == AudioDeviceState.Active && device.Name.Contains(name, StringComparison.OrdinalIgnoreCase));

static async Task VerifyDeviceSwitch(WindowsAudioMixer mixer, string targetId)
{
    var before = await mixer.GetSnapshotAsync();
    Require(before.SelectedDeviceId != targetId, "Choose a device other than the current output for this test.");
    await mixer.SelectDeviceAsync(targetId);
    var switched = await mixer.GetSnapshotAsync();
    Require(switched.SelectedDeviceId == targetId && switched.Master is not null,
        "The mixer did not attach to the selected device.");
    Require(switched.DefaultDeviceId == before.DefaultDeviceId, "The Windows default audio output changed.");
    await mixer.SelectDeviceAsync(null);
    var restored = await mixer.GetSnapshotAsync();
    Require(restored.SelectedDeviceId == before.SelectedDeviceId && restored.Master is not null,
        "The mixer did not return to the original output.");
    Console.WriteLine("PASS: live device switch and reattachment without changing the Windows default");
}

static async Task VerifyMaster(WindowsAudioMixer mixer, ChannelReader<MixerSnapshot> updates, string deviceId)
{
    using var enumerator = new MMDeviceEnumerator();
    using var device = enumerator.GetDevice(deviceId);
    var external = device.AudioEndpointVolume;
    var original = new AudioLevel(external.MasterVolumeLevelScalar, external.Mute);
    var requested = original.Volume >= 0.03f ? original.Volume - 0.03f : original.Volume + 0.03f;
    var secondLevel = original.Volume >= 0.015f ? original.Volume - 0.015f : original.Volume + 0.015f;
    Require(Near((await mixer.GetSnapshotAsync()).Master?.Volume, original.Volume), "Initial master did not match Windows.");
    try
    {
        await mixer.SetMasterVolumeAsync(deviceId, requested);
        var effective = external.MasterVolumeLevelScalar;
        Require(!Near(effective, original.Volume), "Windows did not report a volume change.");
        await Observe(updates, update => update.SelectedDeviceId == deviceId && Near(update.Master?.Volume, effective));

        external.MasterVolumeLevelScalar = secondLevel;
        var externalLevel = external.MasterVolumeLevelScalar;
        Require(!Near(externalLevel, effective), "The external control did not produce a distinct master level.");
        await Observe(updates, update => update.SelectedDeviceId == deviceId && Near(update.Master?.Volume, externalLevel));

        if (!original.Muted)
        {
            await mixer.SetMasterMuteAsync(deviceId, true);
            Require(external.Mute, "Mixer mute did not reach Windows.");
            await Observe(updates, update => update.Master?.Muted == true);
            external.Mute = false;
            await Observe(updates, update => update.Master?.Muted == false);
        }

        await RequireUnavailable(() => mixer.SetMasterVolumeAsync("stale-device-id", requested));
        Console.WriteLine($"PASS: bidirectional master on {device.FriendlyName} (mute tested: {!original.Muted})");
    }
    finally
    {
        if (!Near(external.MasterVolumeLevelScalar, original.Volume))
            external.MasterVolumeLevelScalar = original.Volume;
        if (external.Mute != original.Muted)
            external.Mute = original.Muted;
        Require(Math.Abs(external.MasterVolumeLevelScalar - original.Volume) < 0.006f && external.Mute == original.Muted,
            "Could not restore the initial Windows master level.");
    }
}

static async Task VerifySession(WindowsAudioMixer mixer, ChannelReader<MixerSnapshot> updates, string deviceId)
{
    using var enumerator = new MMDeviceEnumerator();
    using var device = enumerator.GetDevice(deviceId);
    string applicationId;
    using (var player = new WasapiPlayerBuilder().WithDevice(device).Build())
    {
        player.Init(new QuietTestSignal());
        player.Play();
        var visible = await Observe(updates, update => update.Applications.Any(IsTestApp));
        var application = visible.Applications.Single(IsTestApp);
        applicationId = application.Id;
        var original = application.Level;
        try
        {
            Require(application.SessionCount == 1, "Audio session was duplicated.");
            var requested = original.Volume >= 0.1f ? original.Volume - 0.1f : 0.15f;
            await mixer.SetApplicationVolumeAsync(deviceId, applicationId, requested);
            Require(Near(player.Volume, requested), "Session change did not reach the audio client.");
            await Observe(updates, update => update.Applications.Any(app => app.Id == applicationId && Near(app.Level.Volume, requested)));

            player.Volume = 0.5f;
            await Observe(updates, update => update.Applications.Any(app => app.Id == applicationId && Near(app.Level.Volume, 0.5f)));
            if (!original.Muted)
            {
                // Core Audio can publish a level change before the next audio buffer reaches the meter.
                var peak = 0f;
                for (var sample = 0; sample < 20 && peak <= 0; sample++)
                {
                    peak = (await mixer.ReadPeaksAsync()).Applications.GetValueOrDefault(applicationId);
                    if (peak <= 0)
                        await Task.Delay(50);
                }
                Require(peak > 0, "No session peak was measured.");
            }
            await mixer.SetApplicationMuteAsync(deviceId, applicationId, !original.Muted);
            await Observe(updates, update => update.Applications.Any(app => app.Id == applicationId && app.Level.Muted != original.Muted));
        }
        finally
        {
            await mixer.SetApplicationVolumeAsync(deviceId, applicationId, original.Volume);
            await mixer.SetApplicationMuteAsync(deviceId, applicationId, original.Muted);
        }
    }
    await Observe(updates, update => update.Applications.All(app => app.Id != applicationId || !app.IsActive));
    Console.WriteLine($"PASS: session creation, activation, volume, mute, metering and closure on {device.FriendlyName}");
}

static bool IsTestApp(AudioApplication app) => app.IsActive && string.Equals(
    Path.GetFileNameWithoutExtension(app.ExecutablePath), "VolumeDeck.Tests", StringComparison.OrdinalIgnoreCase);

static async Task VerifyPhysicalHdmi(WindowsAudioMixer mixer, ChannelReader<MixerSnapshot> updates, string deviceId)
{
    var before = await mixer.GetSnapshotAsync();
    Require(before.SelectedDeviceId == deviceId && before.Master is not null, "HDMI must be available before the test.");
    using var power = new PowerResumeSignal();
    Console.WriteLine("Waiting for Windows to suspend and resume. Timeout: 5 minutes.");
    await power.Resumed.WaitAsync(TimeSpan.FromMinutes(5));

    // Discard snapshots taken before wake before checking the live endpoint.
    while (updates.TryRead(out _)) { }

    var after = await mixer.GetSnapshotAsync();
    bool IsRecovered(MixerSnapshot update) => update.SelectedDeviceId == deviceId && update.Master is not null;
    if (!IsRecovered(after))
        after = await Observe(updates, IsRecovered, TimeSpan.FromSeconds(20));
    Require(after.PreferredDeviceId == deviceId, "The mixer forgot the selected HDMI endpoint.");
    Require((await mixer.ReadPeaksAsync()).DeviceId == deviceId, "Meters stayed attached to a different endpoint.");
    Console.WriteLine("PASS: selected HDMI and its master control are available after resume.");
}

static async Task VerifyHdmiReconnect(WindowsAudioMixer mixer, ChannelReader<MixerSnapshot> updates, string deviceId)
{
    var initial = await mixer.GetSnapshotAsync();
    Require(initial.SelectedDeviceId == deviceId && initial.Master is not null, "HDMI must be available before unplugging.");
    Console.WriteLine("READY: unplug HDMI and wait for confirmation.");
    var fallback = await Observe(updates, update => update.SelectedDeviceId != deviceId
        && !update.Devices.Any(device => device.Id == deviceId && device.State == AudioDeviceState.Active), TimeSpan.FromMinutes(5));
    Require(fallback.PreferredDeviceId == deviceId, "The mixer forgot HDMI after unplugging.");
    Require(fallback.SelectedDeviceId is null || fallback.Master is not null,
        "The fallback endpoint has no master control.");
    Console.WriteLine($"UNPLUGGED: HDMI inactive. Fallback: {fallback.Devices.FirstOrDefault(device => device.Id == fallback.SelectedDeviceId)?.Name ?? "none"}.");

    var recovered = await Observe(updates, update => update.SelectedDeviceId == deviceId && update.Master is not null,
        TimeSpan.FromMinutes(5));
    Require(recovered.PreferredDeviceId == deviceId, "The mixer did not retain its preference for HDMI.");
    Require((await mixer.ReadPeaksAsync()).DeviceId == deviceId, "Meters stayed attached to a different endpoint.");
    Console.WriteLine("PASS: HDMI recovered its master and meter after reconnection.");
}

static async Task PlayHdmiTone(WindowsAudioMixer mixer, string deviceId)
{
    var snapshot = await mixer.GetSnapshotAsync();
    Require(snapshot.SelectedDeviceId == deviceId && snapshot.Master is { Muted: false, Volume: > 0 },
        "The selected endpoint needs an audible master level for this check.");
    using var enumerator = new MMDeviceEnumerator();
    using var device = enumerator.GetDevice(deviceId);
    using var player = new WasapiPlayerBuilder().WithDevice(device).Build();
    player.Init(new QuietTestSignal(1024));
    player.Play();
    var peak = 0f;
    for (var sample = 0; sample < 60; sample++)
    {
        await Task.Delay(100);
        var peaks = await mixer.ReadPeaksAsync();
        Require(peaks.DeviceId == deviceId, "The playback endpoint changed during the tone.");
        peak = Math.Max(peak, peaks.Master);
    }
    Require(peak > 0, "The selected endpoint reported no signal.");
    Console.WriteLine($"PASS: the selected endpoint measured the test tone, peak {peak:P1}.");
}

static async Task<MixerSnapshot> Observe(ChannelReader<MixerSnapshot> updates, Func<MixerSnapshot, bool> condition,
    TimeSpan? timeout = null)
{
    using var cancellation = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(8));
    try
    {
        await foreach (var update in updates.ReadAllAsync(cancellation.Token))
            if (condition(update))
                return update;
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
    {
        throw new TimeoutException("Windows Core Audio did not publish the expected state.");
    }
    throw new InvalidOperationException("The event stream ended early.");
}

static async Task RequireUnavailable(Func<Task> operation)
{
    try { await operation(); }
    catch (InvalidOperationException) { return; }
    throw new InvalidOperationException("A command targeted an obsolete output.");
}

static bool Near(float? reported, float expected) => reported is float actual && Math.Abs(actual - expected) < 0.0005f;

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

internal sealed class QuietTestSignal(short amplitude = 16) : WaveProvider16
{
    private int sample;

    public override int Read(Span<short> buffer)
    {
        for (var index = 0; index < buffer.Length; index++)
        {
            buffer[index] = (short)(amplitude * Math.Sin(2 * Math.PI * sample * 440 / WaveFormat.SampleRate));
            sample = (sample + 1) % WaveFormat.SampleRate;
        }
        return buffer.Length;
    }
}
