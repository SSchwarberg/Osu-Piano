using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mods;

namespace osu.Game.Rulesets.Piano;

public sealed class PianoModAutoplayLeft : PianoModSideAutoplay
{
    public override string Name => "Auto-Play Left";
    public override string Acronym => "APL";
    public override LocalisableString Description => "Play the right side while the left plays automatically.";
    public override IconUsage? Icon => FontAwesome.Solid.ArrowLeft;
    public override Type[] IncompatibleMods => [.. base.IncompatibleMods, typeof(PianoModAutoplayRight)];
    protected override bool Left => true;
}

public sealed class PianoModAutoplayRight : PianoModSideAutoplay
{
    public override string Name => "Auto-Play Right";
    public override string Acronym => "APR";
    public override LocalisableString Description => "Play the left side while the right plays automatically.";
    public override IconUsage? Icon => FontAwesome.Solid.ArrowRight;
    public override Type[] IncompatibleMods => [.. base.IncompatibleMods, typeof(PianoModAutoplayLeft)];
    protected override bool Left => false;
}

public abstract class PianoModSideAutoplay : PianoModTraining, IApplicableToBeatmap
{
    protected abstract bool Left { get; }

    public void ApplyToBeatmap(IBeatmap beatmap)
    {
        // Converted difficulty also applies these mods to a reference mania beatmap.
        if (beatmap is not PianoBeatmap map) return;
        var keys = map.Profile.Keys;
        if (keys.Length < 2) return;

        var (lanes, split) = HandSplit(map);
        map.AutoplaySplit = split;
        map.AutoplayLanes = new bool[lanes.Length];
        for (int i = 0; i < lanes.Length; i++)
            map.AutoplayLanes[lanes[i]] = (i < split) == Left;
    }

    internal static (int[] Lanes, int Split) HandSplit(PianoBeatmap map)
    {
        var keys = map.Profile.Keys;
        // MIDI columns are positioned by pitch, even for custom bindings in a different order.
        var lanes = Enumerable.Range(0, keys.Length).ToArray();
        if (map.Profile.Layout == PianoLayout.Midi)
            lanes = lanes.OrderBy(i => keys[i].Pitch).ToArray();

        // A single octave can include its closing C. For longer ranges, measure
        // both sides in keys and choose the most balanced octave boundary.
        int split = keys.Max(k => k.Pitch) - keys.Min(k => k.Pitch) <= 12
            ? map.FirstRightLane
            : Enumerable.Range(1, lanes.Length - 1)
                        .Where(i => keys[lanes[i - 1]].Pitch / 12 != keys[lanes[i]].Pitch / 12)
                        .MinBy(i => Math.Abs(2 * i - lanes.Length));

        return (lanes, split);
    }

    internal sealed class Playback(IEnumerable<ManiaHitObject> notes, bool[] lanes)
    {
        private readonly (double Time, ManiaAction Key, bool Down)[] events =
            PianoModAutoplay.KeyEvents(notes.Where(note => lanes[note.Column])).ToArray();
        private int next;

        public void Rewind(double time)
        {
            while (next > 0 && events[next - 1].Time >= time) next--;
        }

        public bool Owns(ManiaAction key) => (uint)key < lanes.Length && lanes[(int)key];

        public ReadOnlySpan<(double Time, ManiaAction Key, bool Down)> TakeUntil(double time)
        {
            int start = next;
            while (next < events.Length && events[next].Time <= time) next++;
            return events.AsSpan(start, next - start);
        }
    }
}
