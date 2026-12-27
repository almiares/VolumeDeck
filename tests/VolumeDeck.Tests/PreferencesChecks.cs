using VolumeDeck.Core;
using VolumeDeck.Infrastructure;

internal static class PreferencesChecks
{
    public static async Task RunAsync()
    {
        await CheckSettingsAsync();
        await CheckProfilesAsync();
    }

    private static async Task CheckSettingsAsync()
    {
        var directory = Directory.CreateTempSubdirectory("VolumeDeckTests-");
        var file = Path.Combine(directory.FullName, "settings.json");
        try
        {
            var store = new JsonSettingsStore(file);
            var empty = await store.LoadAsync();
            Require(empty.Status == SettingsLoadStatus.Loaded && empty.Document.Profiles.Count == 0, "First-run defaults.");
            var profile = new VolumeProfile(Guid.NewGuid(), "Test", [new("player", "Player", 0.4f, true)],
                "usb", new AudioLevel(0.3f, false));
            var preferences = new MixerPreferences
            {
                Theme = MixerTheme.Light, Language = LanguageChoice.English, ChannelWidth = 188,
                Window = new("Display2", 20, 30, 920, 580, false), ShowTrayIcon = true,
                CloseBehavior = CloseBehavior.HideToTray, StartWithWindows = true, WindowMode = MixerWindowMode.Borderless,
                OnlyAudioChannels = true
            };
            var channels = new ChannelPreference[] { new("player", "Player", null, true, false),
                new("chat", "Chat", null, false, true) { Hidden = true } };
            var document = new SettingsDocument { Preferences = preferences, Channels = channels, Profiles = [profile] };
            await store.SaveAsync(document);
            var loaded = await new JsonSettingsStore(file).LoadAsync();
            Require(loaded.Document.Preferences == preferences && loaded.Document.Channels.SequenceEqual(channels)
                && loaded.Document.Profiles.Single().Channels.SequenceEqual(profile.Channels)
                && loaded.Document.Profiles.Single().Master == profile.Master, "JSON round-trip for preferences and profiles.");

            await store.SaveAsync(document with { Preferences = preferences with { ChannelWidth = 196 } });
            await File.WriteAllTextAsync(file, "{broken");
            var recovery = new JsonSettingsStore(file);
            var restored = await recovery.LoadAsync();
            Require(restored.Status == SettingsLoadStatus.Recovered && restored.Document.Preferences == preferences,
                "Corrupt JSON did not restore the previous good settings.");
            await recovery.SaveAsync(restored.Document);
            Require((await new JsonSettingsStore(file).LoadAsync()).Status == SettingsLoadStatus.Loaded,
                "Recovered settings could not be saved.");

            const string future = "{\"version\":999,\"preferences\":{\"theme\":\"unknownFutureTheme\"}}";
            await File.WriteAllTextAsync(file, future);
            var readOnly = new JsonSettingsStore(file);
            Require((await readOnly.LoadAsync()).Status == SettingsLoadStatus.UnsupportedVersion, "Future schema not recognized.");
            try { await readOnly.SaveAsync(document); }
            catch (InvalidOperationException) { }
            Require(await File.ReadAllTextAsync(file) == future, "A newer settings file was overwritten.");
            const string earlier = """{"version":1,"preferences":{},"channels":[{"id":"chat","name":"Chat","pinned":true}]}""";
            await File.WriteAllTextAsync(file, earlier);
            var compatible = (await new JsonSettingsStore(file).LoadAsync()).Document;
            Require(!compatible.Preferences.OnlyAudioChannels && !compatible.Channels.Single().Hidden,
                "An earlier settings file changed channel visibility.");
            Console.WriteLine("PASS: settings and profiles JSON round-trip, backup recovery and newer-version protection");
        }
        finally
        {
            foreach (var artifact in directory.EnumerateFiles())
                artifact.Delete();
            directory.Delete();
        }
    }

    private static async Task CheckProfilesAsync()
    {
        var audio = new FakeAudio();
        var profiles = new VolumeProfiles(audio, audio);
        var saved = await profiles.CaptureAsync("Mix");
        Require(saved.MasterDeviceId == "usb" && saved.Channels.Single().Muted, "Profile capture missed current mute state or device.");
        var otherOutput = saved with { MasterDeviceId = "hdmi", Channels =
            [new("player", "Player", 0.7f, false), new("closed", "Closed", 0.5f, true)] };
        Require(await profiles.ApplyAsync(otherOutput) == new ProfileApplyResult(1, 2, 0), "Wrong applied or missing channel counts.");
        Require(audio.Writes.SequenceEqual(["app:player:volume", "app:player:mute"]), "The profile changed an unrelated output or application.");
        audio.Writes.Clear();
        Require(await profiles.ApplyAsync(saved) == new ProfileApplyResult(2, 0, 0), "Matching profile was not applied.");
        Require(audio.Writes.SequenceEqual(["master:usb:volume", "master:usb:mute", "app:player:mute", "app:player:volume"]),
            "A profile did not preserve mute during level changes.");
        Console.WriteLine("PASS: profile capture and device-safe application to available sessions");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class FakeAudio : IAudioSessionProvider, IAudioVolumeController
    {
        public List<string> Writes { get; } = [];
        public event Action<MixerSnapshot>? Changed { add { } remove { } }
        public Task<MixerSnapshot> GetSnapshotAsync() => Task.FromResult(new MixerSnapshot([], "usb", null, "usb",
            new AudioLevel(0.33f, false), [new("player", "Player", null, new AudioLevel(0.42f, true), false, false, true, 1)]));
        public Task<AudioPeaks> ReadPeaksAsync() => throw new NotSupportedException();
        public Task SetMasterVolumeAsync(string deviceId, float volume) => Write($"master:{deviceId}:volume");
        public Task SetMasterMuteAsync(string deviceId, bool muted) => Write($"master:{deviceId}:mute");
        public Task SetApplicationVolumeAsync(string deviceId, string applicationId, float volume) => Write($"app:{applicationId}:volume");
        public Task SetApplicationMuteAsync(string deviceId, string applicationId, bool muted) => Write($"app:{applicationId}:mute");

        private Task Write(string message)
        {
            Writes.Add(message);
            return Task.CompletedTask;
        }
    }
}
