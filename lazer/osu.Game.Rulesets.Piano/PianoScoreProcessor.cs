using System;
using System.Collections.Generic;
using System.Linq;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Mania.Scoring;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;

namespace osu.Game.Rulesets.Piano;

// ManiaScoreProcessor hardcodes a ManiaRuleset, so inheriting it would skip Piano's
// mod multipliers. Keep the score state and multiplier here and reuse mania's scoring rules.
internal sealed partial class PianoScoreProcessor(PianoRuleset ruleset) : ScoreProcessor(ruleset)
{
    private readonly ManiaScoring mania = new();
    private PianoModPedalChallenge? pedal;

    public override void ApplyBeatmap(IBeatmap beatmap)
    {
        pedal = Mods.Value.OfType<PianoModPedalChallenge>().FirstOrDefault();
        if (pedal != null) pedal.Factor = 1;
        base.ApplyBeatmap(beatmap);
    }

    internal void SetPedalFactor(double factor)
    {
        if (pedal == null || pedal.Factor == factor) return;
        pedal.Factor = factor;
        // Recalculate the displayed score immediately, including between notes.
        Mods.TriggerChange();
    }

    internal void RestorePedalFactor(ScoreInfo info)
    {
        // Mania replays contain note lanes only. Recover the recorded penalty
        // independently of other mods without synthesising any pedal input.
        if (pedal == null || info.TotalScoreWithoutMods <= 0 || Beatmap.Value == null) return;
        var calculator = Ruleset.CreateScoreMultiplierCalculator(new ScoreMultiplierContext(Beatmap.Value.BeatmapInfo.Difficulty));
        double baseline = info.TotalScoreWithoutMods * calculator.CalculateFor(Mods.Value.Where(mod => mod != pedal));
        if (baseline > 0) SetPedalFactor(Math.Clamp(info.TotalScore / baseline, 0.9, 1));
    }

    protected override IEnumerable<HitObject> EnumerateHitObjects(IBeatmap beatmap) => mania.OrderedObjects(beatmap);
    protected override double GetComboScoreChange(JudgementResult result) => mania.ComboChange(result);
    public override int GetBaseScoreForResult(HitResult result) => mania.GetBaseScoreForResult(result);
    public override ScoreRank RankFromScore(double accuracy, IReadOnlyDictionary<HitResult, int> results) => mania.RankFromScore(accuracy, results);

    protected override double ComputeTotalScore(double comboProgress, double accuracyProgress, double bonusPortion) =>
        mania.Total(Accuracy.Value, comboProgress, accuracyProgress, bonusPortion);

    protected override void Dispose(bool isDisposing)
    {
        if (isDisposing) mania.Dispose();
        base.Dispose(isDisposing);
    }

    private sealed partial class ManiaScoring : ManiaScoreProcessor
    {
        public IEnumerable<HitObject> OrderedObjects(IBeatmap beatmap) => EnumerateHitObjects(beatmap);
        public double ComboChange(JudgementResult result) => GetComboScoreChange(result);

        public double Total(double accuracy, double comboProgress, double accuracyProgress, double bonusPortion)
        {
            Accuracy.Value = accuracy;
            return ComputeTotalScore(comboProgress, accuracyProgress, bonusPortion);
        }
    }
}

internal sealed class PianoScoreMultiplierCalculator : ManiaScoreMultiplierCalculator
{
    public PianoScoreMultiplierCalculator(ScoreMultiplierContext context) : base(context)
    {
        Single<PianoModAutoplayLeft>(PianoModTraining.ScoreFactor);
        Single<PianoModAutoplayRight>(PianoModTraining.ScoreFactor);
        Single<PianoModStopMotion>(PianoModTraining.ScoreFactor);
        Single<PianoModAdaptiveLearning>(PianoModTraining.ScoreFactor);
        Single<PianoModPedalChallenge>(mod => mod.Factor);
    }
}
