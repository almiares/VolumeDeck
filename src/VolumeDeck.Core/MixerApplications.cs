namespace VolumeDeck.Core;

public sealed record OpenApplication(string Id, string Name, string? ExecutablePath);

public sealed record MixerApplication(OpenApplication Identity, AudioApplication? Audio, bool HasWindow);

public static class MixerApplications
{
    public static bool IsVisible(MixerApplication? application, ChannelPreference? preference, bool onlyAudioChannels)
    {
        return preference?.Hidden != true && (onlyAudioChannels
            ? application?.Audio is not null
            : application is not null || preference?.Pinned == true);
    }

    public static IReadOnlyList<ChannelPreference> Move(IReadOnlyList<ChannelPreference> layout, string source, string target)
    {
        var reordered = layout.ToList();
        var from = reordered.FindIndex(channel => channel.Id == source);
        var to = reordered.FindIndex(channel => channel.Id == target);
        if (from < 0 || to < 0 || from == to || reordered[from].Pinned != reordered[to].Pinned
            || reordered[from].Hidden != reordered[to].Hidden)
            return layout;

        var channel = reordered[from];
        reordered.RemoveAt(from);
        reordered.Insert(to, channel);
        return reordered.ToArray();
    }

    public static IReadOnlyDictionary<string, MixerApplication> Combine(IReadOnlyList<OpenApplication> open,
        IReadOnlyList<AudioApplication> audio, IReadOnlySet<string> seenWithWindow)
    {
        var result = open.ToDictionary(app => app.Id, app => new MixerApplication(app, null, true));
        foreach (var session in audio)
        {
            if (result.TryGetValue(session.Id, out var app))
                result[session.Id] = app with { Audio = session };
            else if (session.IsActive || !seenWithWindow.Contains(session.Id))
                result[session.Id] = new(new(session.Id, session.Name, session.ExecutablePath), session, false);
        }
        return result;
    }
}
