using System;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Game.Rulesets.Mods;

namespace osu.Game.Rulesets.Piano;

public sealed class PianoModPedalChallenge : Mod, IApplicableMod
{
    public override string Name => "Pedal Challenge";
    public override string Acronym => "PC";
    public override ModType Type => ModType.DifficultyIncrease;
    public override LocalisableString Description => "Press and lift the sustain pedal on cue. Misses cost up to 10% of your score.";
    public override IconUsage? Icon => FontAwesome.Solid.ShoePrints;
    public override bool Ranked => true;
    public override bool ValidForMultiplayer => false;
    public override bool ValidForMultiplayerAsFreeMod => false;
    public override Type[] IncompatibleMods => [typeof(ModAutoplay)];

    // Gameplay uses a per-play clone. Never persist the running penalty as a mod setting.
    internal double Factor { get; set; } = 1;
}

// Score edges, not the sampled down state. Holding the pedal across an entire
// song cannot earn presses, and tapping early cannot earn the matching lift.
internal sealed class PianoPedalChallenge
{
    internal const double Window = 180;
    internal readonly PianoPedalGuide Guide;
    private readonly int[] points;
    private bool down;
    private bool pressed;
    private bool holding;
    internal int Judged { get; private set; }
    internal int Hits { get; private set; }
    internal int Count => points.Length;
    internal int LastPoints => Judged == 0 ? 0 : points[Judged - 1];
    internal double Factor => Count == 0 ? 1 : 1 - 0.1 * (2 * Judged - Hits) / (2 * Count);

    internal PianoPedalChallenge(PianoBeatmap map)
    {
        Guide = new PianoPedalGuide(map, challenge: true);
        points = new int[Guide.Spans.Length];
    }

    internal void Update(double time, bool pedalDown)
    {
        while (Judged < Count && time > Guide.Spans[Judged].Release + Window)
            finish(pressed ? 1 : 0);

        bool changed = down != pedalDown;
        down = pedalDown;
        if (!changed || Judged == Count) return;
        var span = Guide.Spans[Judged];
        if (down)
        {
            if (Math.Abs(time - span.Press) <= Window) holding = pressed = true;
        }
        else if (holding)
        {
            holding = false;
            if (time >= span.Release - Window) finish(2);
        }
    }

    private void finish(int earned)
    {
        points[Judged++] = earned;
        Hits += earned;
        pressed = holding = false;
    }

    internal void Rewind(double time)
    {
        while (Judged > 0 && Guide.Spans[Judged - 1].Release + Window >= time)
            Hits -= points[--Judged];
        pressed = holding = down = false;
    }
}
