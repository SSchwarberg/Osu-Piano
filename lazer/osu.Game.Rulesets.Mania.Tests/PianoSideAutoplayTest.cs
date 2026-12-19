using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Input.States;
using osu.Framework.Timing;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Mania.Mods;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mania.Objects.Drawables;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Piano;
using osu.Game.Rulesets.Scoring;
using osu.Game.Utils;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class PianoSideAutoplayTest
{
    [TestCase(48, 72, 12)]
    [TestCase(48, 84, 24)]
    [TestCase(36, 96, 36)]
    [TestCase(21, 108, 39)]
    [TestCase(41, 72, 19)]
    [TestCase(48, 59, 6)]
    [TestCase(48, 60, 6)]
    [TestCase(59, 62, 2)]
    public void SidesMeetAtNearestOctaveOrMiddle(int first, int last, int split)
    {
        foreach (bool midi in new[] { false, true })
        {
            var profile = PianoProfile.Default with { Keys = PianoProfile.MidiRange(first, last), MidiPresetLayout = midi };
            var left = new PianoBeatmap(profile);
            var right = new PianoBeatmap(profile);
            new PianoModAutoplayLeft().ApplyToBeatmap(left);
            new PianoModAutoplayRight().ApplyToBeatmap(right);
            Assert.That(left.FirstRightLane, Is.EqualTo(split));
            Assert.That(right.FirstRightLane, Is.EqualTo(split));
            for (int i = 0; i < profile.Keys.Length; i++)
            {
                Assert.That(left.AutoplayLanes![i], Is.EqualTo(i < split));
                Assert.That(right.AutoplayLanes![i], Is.EqualTo(i >= split));
            }
        }
    }

    [Test]
    public void SparseMidiUsesDisplayedPitchOrderAndSingleKeyStaysManual()
    {
        var map = new PianoBeatmap(PianoProfile.Default with { Keys = [new(64, "D"), new(48, "F"), new(59, "J"), new(72, "K")] });
        new PianoModAutoplayLeft().ApplyToBeatmap(map);
        Assert.That(map.AutoplayLanes, Is.EqualTo(new[] { false, true, true, false }));
        var single = new PianoBeatmap(PianoProfile.Default with { Keys = [new(60, "D")] });
        new PianoModAutoplayRight().ApplyToBeatmap(single);
        Assert.That(single.AutoplayLanes, Is.Null);
    }

    [Test]
    public void OnlyAutomatedColumnsAreDimmed()
    {
        var map = new PianoBeatmap(PianoProfile.ComputerKeyboard);
        var mod = new PianoModAutoplayRight();
        mod.ApplyToBeatmap(map);
        using var drawable = new DrawablePianoRuleset(new PianoRuleset(), map, [mod]);
        foreach (var column in drawable.Playfield.Stages.Single().Columns)
            Assert.That(column.Colour.TopLeft.Linear.R, column.Index < 12 ? Is.EqualTo(1f) : Is.InRange(0.1f, 0.9f));
    }

    [Test]
    public void AutomatedAndManualNotesReceiveNormalJudgements()
    {
        var map = new PianoBeatmap(PianoProfile.Default);
        var left = new Note { Column = 0, StartTime = 100 };
        var right = new Note { Column = 12, StartTime = 100 };
        map.HitObjects.AddRange([left, right]);
        foreach (var note in map.HitObjects) note.ApplyDefaults(map.ControlPointInfo, map.Difficulty);
        var mod = new PianoModAutoplayRight();
        mod.ApplyToBeatmap(map);
        var clock = new FramedClock(new ManualClock { CurrentTime = 100 });
        clock.ProcessFrame();
        using var manual = new SilentNote(left) { Clock = clock };
        using var auto = new SilentNote(right) { Clock = clock };
        manual.SetLane();
        auto.SetLane();
        using var bindings = new Bindings(manual, auto)
        {
            Autoplay = new PianoModSideAutoplay.Playback(map.HitObjects, map.AutoplayLanes!)
        };
        bindings.PlayUntil(100, new InputState());
        Assert.That(auto.Result.Type, Is.EqualTo(HitResult.Perfect));
        Assert.That(manual.Judged, Is.False);
        bindings.TriggerPressed(ManiaAction.Key1);
        Assert.That(manual.Result.Type, Is.EqualTo(HitResult.Perfect));

        using var score = new PianoRuleset().CreateScoreProcessor();
        score.Mods.Value = [mod];
        score.ApplyBeatmap(map);
        score.ApplyResult(auto.Result);
        score.ApplyResult(manual.Result);
        Assert.That(score.Accuracy.Value, Is.EqualTo(1));
        Assert.That(score.Combo.Value, Is.EqualTo(2));
        Assert.That(score.TotalScore.Value, Is.EqualTo(250000));
    }

    [Test]
    public void MixedChordKeepsManualKeyIndependentThroughHoldAndRepeats()
    {
        var state = new InputState();
        using var listener = new Listener();
        using var bindings = new Bindings(listener)
        {
            Autoplay = new PianoModSideAutoplay.Playback([
                new HoldNote { StartTime = 100, Duration = 300, Column = 0 },
                new Note { StartTime = 100, Column = 1 },
                new Note { StartTime = 140, Column = 1 },
                new Note { StartTime = 100, Column = 2 }
            ], [true, true, false])
        };
        bindings.TriggerPressed(ManiaAction.Key1);
        bindings.PlayUntil(99, state);
        Assert.That(listener.Events, Is.Empty);
        bindings.TriggerPressed(ManiaAction.Key3);
        bindings.PlayUntil(100, state);
        bindings.PlayUntil(100, state);
        bindings.TriggerReleased(ManiaAction.Key1);
        Assert.That(listener.Events, Is.EqualTo(new[] { 3, 1, 2 }));
        bindings.PlayUntil(140, state);
        bindings.TriggerReleased(ManiaAction.Key3);
        bindings.PlayUntil(399, state);
        Assert.That(listener.Events, Is.EqualTo(new[] { 3, 1, 2, -2, 2, -3, -2 }));
        bindings.PlayUntil(400, state);
        Assert.That(listener.Events.Last(), Is.EqualTo(-1));
    }

    [Test]
    public void BackingDoesNotAddJudgementsOrAffectScore()
    {
        var map = new PianoBeatmap(PianoProfile.Default)
        {
            Backing = [new PianoBackingNote(48, 100, 800), new PianoBackingNote(56, 300, 900)]
        };
        var note = new Note { StartTime = 100, Column = 0 };
        map.HitObjects.Add(note);
        note.ApplyDefaults(map.ControlPointInfo, map.Difficulty);
        using var score = new PianoRuleset().CreateScoreProcessor();
        score.ApplyBeatmap(map);
        score.ApplyResult(new JudgementResult(note, note.Judgement) { Type = HitResult.Perfect });
        Assert.That(score.TotalScore.Value, Is.EqualTo(1000000));
        Assert.That(score.Accuracy.Value, Is.EqualTo(1));
        Assert.That(score.Combo.Value, Is.EqualTo(1));
    }

    [Test]
    public void ReplaySuppliesBothHandsWithoutExtraPresses()
    {
        using var listener = new Listener();
        using var bindings = new Bindings(listener)
        {
            Autoplay = new PianoModSideAutoplay.Playback([new Note { StartTime = 100, Column = 0 }], [true, false]),
            HasReplay = new BindableBool(true)
        };
        bindings.PlayUntil(500, new InputState());
        bindings.TriggerPressed(ManiaAction.Key1);
        bindings.TriggerReleased(ManiaAction.Key1);
        Assert.That(listener.Events, Is.EqualTo(new[] { 1, -1 }));
    }

    [Test]
    public void StopMotionOnlyWaitsForManualAttacks()
    {
        var manual = new Note { StartTime = 200, Column = 0 };
        var wait = new PianoModStopMotion.Playback([new Note { StartTime = 100, Column = 1 }, manual], [false, true]);
        Assert.That(wait.LimitTime(300), Is.EqualTo(200));
        wait.Judge(manual);
        wait.Update(new StopwatchClock(), _ => Assert.Fail(), false);
        Assert.That(wait.LimitTime(300), Is.EqualTo(300));
    }

    [Test]
    public void TrainingQuartersLiveAndMaximumScoreWithoutChangingAccuracy()
    {
        var piano = new PianoRuleset();
        var map = new PianoBeatmap(PianoProfile.Default);
        map.HitObjects.Add(new Note { StartTime = 100, Column = 0 });
        map.HitObjects.Add(new Note { StartTime = 100, Column = 12 });
        foreach (var note in map.HitObjects) note.ApplyDefaults(map.ControlPointInfo, map.Difficulty);
        var mods = piano.GetModsFor(PianoModTraining.Category).ToArray();
        Assert.That(mods.Select(m => m.Acronym), Is.EquivalentTo(new[] { "APL", "APR", "SM", "HPP", "AL" }));
        Assert.That(ModUtils.CheckCompatibleSet([new PianoModAutoplayLeft(), new PianoModAutoplayRight()]), Is.False);
        foreach (var mod in mods)
        {
            bool visual = mod is PianoModHandPositionPreview;
            Assert.That(mod.Ranked, Is.EqualTo(visual));
            Assert.That(mod.UserPlayable && mod.HasImplementation, Is.True);
            Assert.That(ModUtils.CheckCompatibleSet([mod, new PianoModAutoplay()]), Is.False);
            check([mod], visual ? 1 : 0.25);
            if (mod is PianoModSideAutoplay) check([mod, new PianoModStopMotion()], 0.0625);
        }
        Assert.That(piano.CreateModFromAcronym("HMG")?.UserPlayable, Is.False);
        check([new PianoModHandPositionPreview(), new PianoModAdaptiveLearning()], 0.25);
        check([], 1);
        check([new ManiaModNoRelease()], 0.9);

        void check(Mod[] selected, double factor)
        {
            Assert.That(ModUtils.CheckCompatibleSet(selected), Is.True);
            using var score = piano.CreateScoreProcessor();
            score.Mods.Value = selected;
            score.ApplyBeatmap(map);
            Assert.That(score.MaximumTotalScore, Is.EqualTo(1000000 * factor));
            foreach (var note in map.HitObjects)
                score.ApplyResult(new JudgementResult(note, note.Judgement) { Type = note.Column == 0 ? HitResult.Perfect : HitResult.Miss });
            Assert.That(score.Accuracy.Value, Is.EqualTo(0.5));
            Assert.That(score.TotalScoreWithoutMods.Value, Is.EqualTo(181250));
            Assert.That(score.TotalScore.Value, Is.EqualTo(System.Math.Round(181250 * factor)));
        }
    }

    private partial class SilentNote(Note note) : DrawableNote(note)
    {
        public void SetLane() => ((Bindable<ManiaAction>)Action).Value = (ManiaAction)HitObject.Column;
        public override void PlaySamples() { }
    }

    private partial class Bindings(params Drawable[] listeners) : DrawablePianoRuleset.ProfileBindings(SimultaneousBindingMode.Unique)
    {
        protected override IEnumerable<Drawable> KeyBindingInputQueue => listeners;
    }

    private partial class Listener : Component, IKeyBindingHandler<ManiaAction>
    {
        public readonly List<int> Events = new();

        public bool OnPressed(KeyBindingPressEvent<ManiaAction> e)
        {
            Events.Add(1 + (int)e.Action);
            return false;
        }

        public void OnReleased(KeyBindingReleaseEvent<ManiaAction> e) => Events.Add(-1 - (int)e.Action);
    }
}
