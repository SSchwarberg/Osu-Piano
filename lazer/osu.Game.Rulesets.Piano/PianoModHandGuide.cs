using osu.Framework.Bindables;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Game.Configuration;
using osu.Game.Rulesets.Mods;

namespace osu.Game.Rulesets.Piano;

// DrawablePianoRuleset builds one shared guide for all selected aids.
public abstract class PianoModHandGuide : PianoModTraining, IApplicableMod
{
}

public sealed class PianoModHandPositionPreview : PianoModHandGuide
{
    public override bool Ranked => true;
    public override string Name => "Hand Position Preview";
    public override string Acronym => "HPP";
    public override LocalisableString Description => "Match note colours to your fingers and follow the arrows before each hand shift.";
    public override IconUsage? Icon => FontAwesome.Solid.HandPaper;

    [SettingSource("Show position numbers", "Positions 1 to 5 run from left to right on both hands.")]
    public BindableBool ShowFingers { get; } = new(true);

    [SettingSource("Look ahead (seconds)")]
    public BindableInt LookAhead { get; } = new(3) { MinValue = 1, MaxValue = 5 };
}

// Keep old score and replay settings readable without a second selectable guide.
internal sealed class PianoLegacyHandMovement : Mod
{
    public override string Name => "Hand Movement Guide";
    public override string Acronym => "HMG";
    public override LocalisableString Description => "Movement hints from a previous version of Hand Position Preview.";
    public override ModType Type => ModType.System;
    public override bool UserPlayable => false;
    public override bool Ranked => true;
    public override IconUsage? Icon => FontAwesome.Solid.ArrowsAltH;

    [SettingSource("Look ahead (seconds)")]
    public BindableInt LookAhead { get; } = new(3) { MinValue = 1, MaxValue = 5 };
}

public sealed class PianoModAdaptiveLearning : PianoModHandGuide, IApplicableFailOverride
{
    internal bool Retrying { get; set; }
    public bool PerformFail() => !Retrying;
    public bool RestartOnFail => false;

    public override string Name => "Adaptive Learning";
    public override string Acronym => "AL";
    public override LocalisableString Description => "Rewind after a miss and replay the passage with its earlier score restored.";
    public override IconUsage? Icon => FontAwesome.Solid.GraduationCap;

    [SettingSource("Rewind (seconds)", "Start near a break in the music before the missed note.")]
    public BindableInt RewindSeconds { get; } = new(4) { MinValue = 2, MaxValue = 10 };

    [SettingSource("Retries per passage", "Continue the song after this many retries.")]
    public BindableInt Retries { get; } = new(2) { MinValue = 1, MaxValue = 5 };
}
