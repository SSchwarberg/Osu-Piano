using System.Linq;
using osu.Framework.Bindables;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Game.Beatmaps;
using osu.Game.Configuration;
using osu.Game.Rulesets.Mods;

namespace osu.Game.Rulesets.Piano;

// Scoped to this replay's player and difficulty calculation. The user's active profile stays available for subsequent plays.
public sealed class PianoReplayLayout : Mod, IApplicableToBeatmapConverter
{
    public override string Name => "Recorded piano layout";
    public override string Acronym => "PRL";
    public override LocalisableString Description => "Use the recording's lane pitches.";
    public override IconUsage? Icon => FontAwesome.Solid.Film;
    public override ModType Type => ModType.System;
    public override bool UserPlayable => false;

    [SettingSource("MIDI pitches")]
    public Bindable<string> Pitches { get; } = new(string.Empty);

    [SettingSource("Prefer white keys")]
    public BindableBool PreferWhiteKeys { get; } = new();

    [SettingSource("Middle key on right")]
    public BindableBool MiddleKeyOnRight { get; } = new();

    [SettingSource("Space repeated notes")]
    public BindableBool SpaceRepeats { get; } = new();

    public void ApplyToBeatmapConverter(IBeatmapConverter beatmapConverter)
    {
        if (beatmapConverter is PianoConverter converter && !string.IsNullOrEmpty(Pitches.Value))
            converter.UseRecordedKeys(Pitches.Value.Split(',').Select(int.Parse).ToArray(), PreferWhiteKeys.Value, MiddleKeyOnRight.Value, SpaceRepeats.Value);
    }
}
