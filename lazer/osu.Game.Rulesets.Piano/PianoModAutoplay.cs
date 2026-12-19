using System;
using System.Collections.Generic;
using System.Linq;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Mania.Beatmaps;
using osu.Game.Rulesets.Mania.Mods;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mania.Replays;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Replays;

namespace osu.Game.Rulesets.Piano;

public class PianoModAutoplay : ManiaModAutoplay
{
    public override Type[] IncompatibleMods => [.. base.IncompatibleMods, typeof(PianoModTraining)];

    public override ModReplayData CreateReplayData(IBeatmap beatmap, IReadOnlyList<Mod> mods)
        => new(new Generator((ManiaBeatmap)beatmap).Generate(), new ModCreatedUser { Username = "osu!topus" });

    internal static double ReleaseTime(double start, double duration, double next) =>
        Math.Min(start + (duration > 0 ? duration : 200), next - Math.Min(12, (next - start) / 4));

    internal static IEnumerable<(double Time, ManiaAction Key, bool Down)> KeyEvents(IEnumerable<ManiaHitObject> notes)
    {
        var events = new List<(double Time, ManiaAction Key, bool Down)>();
        foreach (var lane in notes.GroupBy(note => note.Column))
        {
            double next = double.PositiveInfinity;
            foreach (var note in lane.OrderByDescending(note => note.StartTime))
            {
                double start = note.StartTime;
                double end = ReleaseTime(start, note is HoldNote hold ? hold.Duration : 0, next);
                events.Add((start, (ManiaAction)lane.Key, true));
                events.Add((end, (ManiaAction)lane.Key, false));
                next = start;
            }
        }
        return events.OrderBy(e => e.Time);
    }

    private sealed class Generator(ManiaBeatmap map) : AutoGenerator<ManiaReplayFrame>(map)
    {
        protected override void GenerateFrames()
        {
            var held = new SortedSet<ManiaAction>();
            foreach (var frame in KeyEvents(map.HitObjects).GroupBy(e => e.Time))
            {
                foreach (var e in frame)
                {
                    if (e.Down) held.Add(e.Key);
                    else held.Remove(e.Key);
                }
                Frames.Add(new ManiaReplayFrame(frame.Key, held.ToArray()));
            }
        }
    }
}
