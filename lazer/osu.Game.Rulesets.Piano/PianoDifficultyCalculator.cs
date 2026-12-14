using System;
using System.Collections.Generic;
using System.Linq;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Difficulty.Preprocessing;
using osu.Game.Rulesets.Difficulty.Skills;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Mania.Difficulty;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects;

namespace osu.Game.Rulesets.Piano;

internal sealed class PianoDifficultyCalculator(IRulesetInfo ruleset, IWorkingBeatmap working)
    : ManiaDifficultyCalculator(ruleset, working)
{
    public override int Version => 20261202;

    private DifficultyCalculator? maniaReference;
    private List<TimedDifficultyAttributes>? referenceTimeline;

    private static double convertMultiplier(int keys) => keys <= 20
        ? 1 + 0.30 * Math.Clamp(keys - 7, 0, 13) / 13
        : 1.30 + 0.50 * (keys - 20) / 68;

    protected override Skill[] CreateSkills(IBeatmap beatmap, Mod[] mods)
    {
        var skills = base.CreateSkills(beatmap, mods);
        if (WorkingBeatmap.BeatmapInfo.Ruleset.ShortName == "piano")
            return [.. skills, new KeyboardReach(mods, ((PianoBeatmap)beatmap).Profile.Notes)];

        // The host's working beatmap may cache only the Piano conversion.
        // Start the independent mania calculation from the original map.
        maniaReference = new ManiaRuleset().CreateDifficultyCalculator(new FlatWorkingBeatmap(WorkingBeatmap.Beatmap));
        referenceTimeline = null;
        return skills;
    }

    protected override DifficultyAttributes CreateDifficultyAttributes(IBeatmap beatmap, Mod[] mods, Skill[] skills)
    {
        var attributes = base.CreateDifficultyAttributes(beatmap, mods, skills);
        if (maniaReference == null)
            attributes.StarRating *= 1 + skills.OfType<KeyboardReach>().Single().DifficultyValue();
        else
        {
            double regularStars = ReferenceEquals(beatmap, Beatmap) || beatmap.HitObjects.Count == Beatmap.HitObjects.Count
                ? maniaReference.Calculate(mods).StarRating
                : referenceStarsAt(beatmap.HitObjects[^1].GetEndTime(), mods);
            attributes.StarRating = regularStars * convertMultiplier(((PianoBeatmap)Beatmap).TotalColumns);
        }
        return attributes;
    }

    private double referenceStarsAt(double time, Mod[] mods)
    {
        referenceTimeline ??= maniaReference!.CalculateTimed(mods).OrderBy(point => point.Time).ToList();
        int lo = 0;
        int hi = referenceTimeline.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (referenceTimeline[mid].Time <= time) lo = mid + 1;
            else hi = mid;
        }
        return lo == 0 ? 0 : referenceTimeline[lo - 1].Attributes.StarRating;
    }

    private sealed class KeyboardReach(Mod[] mods, int[] pitches) : Skill(mods)
    {
        private double sumSquares;
        private int transitions;

        protected override double ProcessInternal(DifficultyHitObject current)
        {
            int last = pitches[((ManiaHitObject)current.LastObject).Column];
            int pitch = pitches[((ManiaHitObject)current.BaseObject).Column];
            // Chords are already measured by mania strain. Only moving between
            // successive attacks adds a reach premium, scaled by time available.
            if (current.DeltaTime <= 0) return 0;
            double reach = Math.Clamp((Math.Abs(pitch - last) - 4) / 12d, 0, 2)
                           * 300 / (300 + current.DeltaTime);
            sumSquares += reach * reach;
            transitions++;
            return reach;
        }

        public override double DifficultyValue() => transitions == 0 ? 0 : 0.65 * Math.Sqrt(sumSquares / transitions);
    }
}
