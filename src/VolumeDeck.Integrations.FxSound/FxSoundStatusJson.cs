using System.Text.Json;
using VolumeDeck.Core;

namespace VolumeDeck.Integrations.FxSound;

internal static class FxSoundStatusJson
{
    public static async Task<FxSoundResponse?> ParseAsync(Stream json, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(json, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;
            var presets = root.GetProperty("presets");
            var outputs = root.GetProperty("output_devices").EnumerateArray().Select(item =>
                item.GetString() ?? throw new JsonException()).ToArray();
            // Keep duplicate names so the command layer can reject ambiguous CLI choices.
            var presetList = ReadPresets(presets, "built_in", false).Concat(ReadPresets(presets, "user_defined", true)).ToArray();
            return new(RequiredString(root, "version"), new FxSoundState(root.GetProperty("power").GetBoolean(),
                OptionalName(root, "selected_output"), OptionalName(root, "selected_preset"), outputs, presetList));
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    private static string RequiredString(JsonElement element, string key) =>
        element.GetProperty(key).GetString() ?? throw new JsonException();

    private static string? OptionalName(JsonElement element, string key)
    {
        var value = element.GetProperty(key).GetString();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static IEnumerable<FxSoundPreset> ReadPresets(JsonElement presets, string key, bool custom) =>
        presets.GetProperty(key).EnumerateArray().Select(preset => new FxSoundPreset(RequiredString(preset, "name"),
            custom, preset.GetProperty("modified").GetBoolean()));
}
