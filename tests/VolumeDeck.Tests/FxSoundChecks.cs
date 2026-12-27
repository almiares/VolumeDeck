using System.Text;
using VolumeDeck.Core;
using VolumeDeck.Integrations.FxSound;

internal static class FxSoundChecks
{
    public static async Task RunAsync()
    {
        const string report = """
            {"version":"1.2.17.0","power":true,"selected_output":"USB Speakers","selected_preset":"Music",
             "output_devices":["USB Speakers","Monitor HDMI"],
             "presets":{"built_in":[{"name":"Music","modified":false}],
                        "user_defined":[{"name":"My evening mix","modified":true}]}}
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(report));
        var response = await FxSoundStatusJson.ParseAsync(stream, default) ?? throw new InvalidOperationException("Status did not parse.");
        Check(response.State.Presets[1] == new FxSoundPreset("My evening mix", true, true), "Custom presets were not identified.");
        using var invalid = new MemoryStream("{\"version\":\"1.2.17.0\"}"u8.ToArray());
        Check(await FxSoundStatusJson.ParseAsync(invalid, default) is null, "Incomplete status was trusted.");

        var fake = new FakeTransport(response);
        var integration = new FxSoundCli(fake);
        var first = await integration.RefreshAsync();
        Check(first is { Availability: FxSoundAvailability.Ready, State.Preset: "Music" }, "Initial state was not reported.");

        fake.Response = response with { State = response.State with { Output = "Monitor HDMI" } };
        Check((await integration.RefreshAsync()).State?.Output == "Monitor HDMI", "An external output change was not refreshed.");
        var confirmed = await integration.SelectOutputAsync("USB Speakers");
        Check(confirmed.Outcome == FxSoundChangeOutcome.Confirmed && fake.Writes.Single() == "--output=\"USB Speakers\"",
            "Output selection was not sent or confirmed with the documented syntax.");

        fake.Writes.Clear();
        Check((await integration.SelectPresetAsync("My evening mix")).Outcome == FxSoundChangeOutcome.Confirmed
            && fake.Writes.Single() == "--preset=\"My evening mix\"", "A custom preset was not selected without editing it.");
        fake.Writes.Clear();
        Check((await integration.SetProcessingAsync(false)).Outcome == FxSoundChangeOutcome.ModifiedPreset && fake.Writes.Count == 0,
            "A changed preset was left via the integration.");

        fake.Response = response;
        Check((await integration.SetProcessingAsync(false)).Outcome == FxSoundChangeOutcome.Confirmed
            && fake.Writes.Single() == "--power=0", "The power change was not confirmed.");
        fake.Writes.Clear();
        Check((await integration.SelectPresetAsync("My evening mix")).Outcome == FxSoundChangeOutcome.RequiresProcessing
            && fake.Writes.Count == 0, "A preset command was sent with processing off.");
        Check((await integration.SetProcessingAsync(true)).Outcome == FxSoundChangeOutcome.Confirmed
            && fake.Writes.Single() == "--power=1", "The power-on command was not confirmed.");
        fake.Writes.Clear();
        fake.Response = response with { State = response.State with { Outputs = ["USB Speakers", "USB Speakers", "Unsafe\"Name"] } };
        Check((await integration.SelectOutputAsync("USB Speakers")).Outcome == FxSoundChangeOutcome.UnknownChoice
            && (await integration.SelectOutputAsync("Unsafe\"Name")).Outcome == FxSoundChangeOutcome.UnknownChoice
            && fake.Writes.Count == 0, "Ambiguous or unrepresentable output names were sent.");

        fake.Response = response;
        fake.IgnoreWrites = true;
        Check((await integration.SelectOutputAsync("Monitor HDMI")).Outcome == FxSoundChangeOutcome.Unconfirmed
            && fake.Writes.Count == 1, "An ignored command was retried or treated as confirmed.");
        fake.Response = null;
        fake.Writes.Clear();
        Check((await integration.SetProcessingAsync(false)).Outcome == FxSoundChangeOutcome.Unavailable && fake.Writes.Count == 0,
            "A command was sent with no fresh status.");
        var previousReads = fake.Reads;
        fake.Availability = FxSoundAvailability.UnsupportedVersion;
        Check((await integration.RefreshAsync()).Availability == FxSoundAvailability.UnsupportedVersion && fake.Reads == previousReads,
            "An unsupported installation was queried.");
        fake.Availability = FxSoundAvailability.NotRunning;
        Check((await integration.RefreshAsync()).Availability == FxSoundAvailability.NotRunning && fake.Reads == previousReads,
            "A closed installation was queried.");
        Console.WriteLine("PASS: FxSound 1.2.17 status, commands, confirmation, optional availability and preset safeguards");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class FakeTransport(FxSoundResponse initial) : IFxSoundTransport
    {
        public FxSoundResponse? Response { get; set; } = initial;
        public FxSoundAvailability Availability { get; set; } = FxSoundAvailability.Ready;
        public List<string> Writes { get; } = [];
        public bool IgnoreWrites { get; set; }
        public int Reads { get; private set; }

        public FxSoundInstallation Locate() => new(Availability, FxSoundCli.SupportedVersion);
        public Task<FxSoundResponse?> ReadFreshStatusAsync(FxSoundInstallation installation, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Response);
        }

        public Task<bool> SendAsync(FxSoundInstallation installation, string arguments, CancellationToken cancellationToken)
        {
            Writes.Add(arguments);
            if (!IgnoreWrites && Response is { } response)
            {
                var state = response.State;
                var updated = arguments switch
                {
                    "--power=0" => state with { ProcessingEnabled = false },
                    "--power=1" => state with { ProcessingEnabled = true },
                    "--output=\"USB Speakers\"" => state with { Output = "USB Speakers" },
                    "--preset=\"My evening mix\"" => state with { Preset = "My evening mix" },
                    _ => throw new InvalidOperationException("Unexpected command.")
                };
                Response = response with { State = updated };
            }
            return Task.FromResult(true);
        }
    }
}
