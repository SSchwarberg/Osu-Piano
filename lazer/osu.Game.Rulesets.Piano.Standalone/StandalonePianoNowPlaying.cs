using System;
using System.Collections.Generic;
using osu.Framework.Bindables;
using osu.Game.Online.Chat;
using osu.Game.Users;

namespace osu.Game.Rulesets.Piano;

internal sealed class StandalonePianoNowPlaying : IDisposable
{
    private readonly Bindable<Channel> currentChannel;
    private readonly string playing;
    private readonly string keyCount;

    public StandalonePianoNowPlaying(Bindable<Channel> currentChannel, UserActivity.InSoloGame activity, string website, string ruleset, int keys)
    {
        this.currentChannel = currentChannel;
        string title = activity.BeatmapID > 0
            ? $"[{website}/b/{activity.BeatmapID} {activity.BeatmapDisplayTitle}]"
            : activity.BeatmapDisplayTitle;
        playing = $"is playing {title} <{ruleset}>";
        keyCount = $" |{keys}K|";
        currentChannel.BindValueChanged(channelChanged, true);
    }

    private void channelChanged(ValueChangedEvent<Channel> change)
    {
        if (change.OldValue != null)
            change.OldValue.NewMessagesArrived -= addKeyCount;
        if (change.NewValue != null)
            change.NewValue.NewMessagesArrived += addKeyCount;
    }

    // Stock lazer publishes the local echo synchronously, before constructing the chat request.
    private void addKeyCount(IEnumerable<Message> messages)
    {
        foreach (var message in messages)
        {
            if (message is not LocalEchoMessage { IsAction: true } || !message.Content.StartsWith(playing, StringComparison.Ordinal))
                continue;

            var suffix = message.Content.AsSpan(playing.Length);
            if (suffix.IsEmpty || suffix.StartsWith(" +") || suffix.StartsWith(" -"))
                message.Content = message.Content.Insert(playing.Length, keyCount);
        }
    }

    public void Dispose()
    {
        currentChannel.ValueChanged -= channelChanged;
        if (currentChannel.Value != null)
            currentChannel.Value.NewMessagesArrived -= addKeyCount;
    }
}
