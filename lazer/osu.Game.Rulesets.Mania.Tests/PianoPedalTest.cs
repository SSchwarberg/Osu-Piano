using System;
using System.Linq;
using System.Text.Json;
using Commons.Music.Midi;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Input.Events;
using osu.Framework.Input.States;
using osu.Framework.Testing;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Piano;
using osu.Game.Rulesets.Piano.Skinning;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;
using osu.Game.Utils;
using osuTK.Input;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class PianoPedalTest
{
    private static PianoBeatmap chord()
    {
        var map = new PianoBeatmap(PianoProfile.Default);
        foreach (var (time, lane) in new[] { (500, 0), (800, 4), (1100, 7), (2500, 2) })
        {
            var note = new Note { StartTime = time, Column = lane };
            note.ApplyDefaults(map.ControlPointInfo, map.Difficulty);
            map.HitObjects.Add(note);
        }
        return map;
    }

    [Test]
    public void ChallengeIsSelectableWithItsOwnIconAndEnablesGuideOnlyForThisPlay()
    {
        var piano = new PianoRuleset();
        var mod = piano.GetModsFor(ModType.DifficultyIncrease).OfType<PianoModPedalChallenge>().Single();
        Assert.That(piano.CreateModFromAcronym("PC"), Is.TypeOf<PianoModPedalChallenge>());
        Assert.That(mod.UserPlayable && mod.HasImplementation && mod.Icon.HasValue, Is.True);
        Assert.That(ModUtils.CheckCompatibleSet([mod, new PianoModAutoplay()]), Is.False);
        using var icons = PrismaHud.CreateTrainingIcons([mod, new PianoModHandPositionPreview()]);
        Assert.That(icons.Children.Select(i => i.Mod.Acronym), Is.EquivalentTo(new[] { "PC", "HPP" }));
        var map = chord();
        using var drawable = new DrawablePianoRuleset(piano, map, [mod]);
        Assert.That(drawable.Playfield.ChildrenOfType<PianoPedalOverlay>().Single().IsGuide, Is.True);
        Assert.That(map.Profile.Pedal, Is.EqualTo(PianoPedalMode.Off));
    }

    [Test]
    public void ChallengeRequiresTimedPressContinuousHoldAndLift()
    {
        var challenge = new PianoPedalChallenge(chord());
        var span = challenge.Guide.Spans.Single();
        challenge.Update(10, true);
        challenge.Update(span.Press, true);
        challenge.Update(span.Release, false);
        challenge.Update(2000, false);
        Assert.That(challenge.Factor, Is.EqualTo(0.9));
        challenge.Rewind(0);
        challenge.Update(span.Press, true);
        challenge.Update(span.Press + 200, false);
        challenge.Update(span.Release - 50, true);
        challenge.Update(span.Release, false);
        challenge.Update(2000, false);
        Assert.That(challenge.Factor, Is.EqualTo(0.95));
        challenge.Rewind(0);
        challenge.Update(span.Press - 120, true);
        challenge.Update(span.Release + 120, false);
        Assert.That(challenge.Hits, Is.EqualTo(2));
        Assert.That(challenge.Factor, Is.EqualTo(1));
    }

    [Test]
    public void NoPenaltyWhenPlayEndsBeforeTheLift()
    {
        var map = chord();
        map.HitObjects.RemoveAt(3);
        var challenge = new PianoPedalChallenge(map);
        challenge.Update(5000, false);
        Assert.That(challenge.Count, Is.Zero);
        Assert.That(challenge.Factor, Is.EqualTo(1));
    }

    [Test]
    public void PedalPenaltyCombinesWithTrainingAndSurvivesReplayWithoutChangingNoteAccuracy()
    {
        var map = chord();
        using var score = new PianoScoreProcessor(new PianoRuleset());
        score.Mods.Value = [new PianoModPedalChallenge(), new PianoModAdaptiveLearning()];
        score.ApplyBeatmap(map);
        foreach (var note in map.HitObjects)
            score.ApplyResult(new JudgementResult(note, note.Judgement) { Type = HitResult.Perfect });
        score.SetPedalFactor(0.95);
        Assert.That(score.TotalScore.Value, Is.EqualTo(237500));
        Assert.That(score.Accuracy.Value, Is.EqualTo(1));
        Assert.That(score.Combo.Value, Is.EqualTo(4));
        var info = new ScoreInfo();
        score.PopulateScore(info);
        score.SetPedalFactor(1);
        Assert.That(score.TotalScore.Value, Is.EqualTo(250000));
        score.RestorePedalFactor(info);
        Assert.That(score.TotalScore.Value, Is.EqualTo(237500));
    }

    [Test]
    public void ProfilePreservesPedalSettingsAndRejectsSharedBindings()
    {
        var profile = PianoProfile.Default with { Pedal = PianoPedalMode.Guide, PedalKey = "F" };
        var saved = JsonSerializer.Deserialize<PianoProfile>(JsonSerializer.Serialize(profile))!;
        saved.Validate();
        Assert.That(saved.Pedal, Is.EqualTo(PianoPedalMode.Guide));
        Assert.That(saved.PedalKey, Is.EqualTo("F"));
        Assert.That(PianoProfile.Default.Pedal, Is.EqualTo(PianoPedalMode.Off));
        var conflict = profile with { Keys = [new PianoKey(60, "D", "F")] };
        Assert.Throws<ArgumentException>(() => conflict.Validate());
        (conflict with { PedalKey = null }).Validate();
    }

    [Test]
    public void ControllerTracksSustainPerChannelAcrossPackets()
    {
        var source = new PianoPedalInput.Controller();
        void send(params byte[] bytes) => source.Receive(null, new MidiReceivedEventArgs
        {
            Data = [0xff, .. bytes, 0x7f], Start = 1, Length = bytes.Length
        });
        send(0x90, 64, 127, 0xb0, 67, 127, 64, 63);
        Assert.That(source.Down, Is.False);
        send(64, 0xf8);
        send(64);
        Assert.That(source.Down, Is.True);
        send(0xb5, 64, 127, 0xb0, 64, 0);
        Assert.That(source.Down, Is.True);
        send(0xb5, 121, 0);
        Assert.That(source.Down, Is.False);
        send(0xb2, 64, 127, 64, 0);
        Assert.That(source.Down, Is.False);
    }

    [Test]
    public void KeyboardFallbackTracksOnlyTheConfiguredKeyAndResetsOnPause()
    {
        using var input = new PianoPedalInput(PianoProfile.Default with { Pedal = PianoPedalMode.Free });
        var state = new InputState();
        input.Update(null, true);
        Assert.That(input.Handle(new KeyDownEvent(state, Key.A, false)), Is.False);
        Assert.That(input.Down, Is.False);
        Assert.That(input.Handle(new KeyDownEvent(state, Key.Space, false)), Is.True);
        Assert.That(input.Down, Is.True);
        input.Handle(new KeyUpEvent(state, Key.Space));
        Assert.That(input.Down, Is.False);
        input.Handle(new KeyDownEvent(state, Key.Space, false));
        input.Update(null, false);
        input.Update(null, true);
        Assert.That(input.Down, Is.False);
        using var midi = new PianoPedalInput(PianoProfile.Default with { Pedal = PianoPedalMode.Guide, PedalKey = null });
        midi.Update(null, true);
        Assert.That(midi.Handle(new KeyDownEvent(state, Key.Space, false)), Is.False);
    }

    [Test]
    public void OnlyTheGuideUsesTheFullNoteArea()
    {
        foreach (var mode in new[] { PianoPedalMode.Off, PianoPedalMode.Free, PianoPedalMode.Guide })
        {
            var map = new PianoBeatmap(PianoProfile.Default with { Pedal = mode });
            map.HitObjects.Add(new Note { StartTime = 500, Column = 12 });
            using var drawable = new DrawablePianoRuleset(new PianoRuleset(), map, []);
            var overlay = drawable.Playfield.ChildrenOfType<PianoPedalOverlay>().SingleOrDefault();
            if (mode == PianoPedalMode.Off)
                Assert.That(overlay, Is.Null);
            else
                Assert.That(overlay!.RelativeSizeAxes, Is.EqualTo(mode == PianoPedalMode.Guide ? Axes.Y : Axes.None));
        }
    }

    [Test]
    public void GuideGroupsArpeggiosAndReleasesBeforeNewChordsAndRests()
    {
        var map = new PianoBeatmap(PianoProfile.Default);
        foreach (var (time, lane) in new[] { (0, 0), (300, 4), (600, 7), (1200, 5), (1210, 9), (1220, 12), (4000, 4) })
            map.HitObjects.Add(new Note { StartTime = time, Column = lane });
        var original = map.HitObjects.ToArray();
        var guide = new PianoPedalGuide(map);
        Assert.That(guide.Spans.Length, Is.EqualTo(1));
        Assert.That(guide.Spans[0], Is.EqualTo(new PianoPedalGuide.Span(70, 960)));
        Assert.That(guide.FirstVisible(1300), Is.EqualTo(1));
        Assert.That(guide.FirstVisible(0), Is.Zero);
        Assert.That(map.HitObjects, Is.EqualTo(original));
        new PianoModAutoplayLeft().ApplyToBeatmap(map);
        Assert.That(new PianoPedalGuide(map).Spans, Is.Empty);
    }

    [Test]
    public void OrdinaryMelodiesAndRepetitionsStayDry()
    {
        foreach (var pitches in new[] {
            new[] { 0, 2, 4, 5, 7, 9, 11, 12 },
            new[] { 4, 4, 4, 4, 4, 4 },
            new[] { 19, 16, 19, 16, 19, 16 },
            new[] { 16, 15, 16, 15, 16, 11, 14, 12, 9 }
        })
        {
            var map = new PianoBeatmap(PianoProfile.Default);
            for (int i = 0; i < pitches.Length; i++)
                map.HitObjects.Add(new Note { StartTime = 350 * i, Column = pitches[i] });
            Assert.That(new PianoPedalGuide(map).Spans, Is.Empty);
        }
    }

    [Test]
    public void RestsOverlappingHoldsAndClashingBassDoNotNeedSustain()
    {
        foreach (var notes in new ManiaHitObject[][]
        {
            [new Note { Column = 0 }, new Note { Column = 4, StartTime = 300 }, new Note { Column = 7, StartTime = 1800 }],
            [new HoldNote { Column = 0, Duration = 1300 }, new HoldNote { Column = 4, StartTime = 300, Duration = 900 },
                new Note { Column = 7, StartTime = 600 }],
            [new HoldNote { Column = 1, Duration = 2000 }, new Note { Column = 12, StartTime = 300 },
                new Note { Column = 16, StartTime = 600 }, new Note { Column = 19, StartTime = 900 }]
        })
        {
            var map = new PianoBeatmap(PianoProfile.Default);
            map.HitObjects.AddRange(notes);
            Assert.That(new PianoPedalGuide(map).Spans, Is.Empty);
        }
    }

    [Test]
    public void InvertedMinorArpeggiosLeaveRoomForAReleaseAndCanBeRewound()
    {
        var map = new PianoBeatmap(PianoProfile.Default);
        for (int i = 0; i < 30; i++)
            map.HitObjects.Add(new Note { Column = new[] { 4, 9, 12 }[i % 3], StartTime = 320 * i });
        var guide = new PianoPedalGuide(map);
        Assert.That(guide.Spans.Length, Is.GreaterThan(1));
        for (int i = 1; i < guide.Spans.Length; i++)
        {
            Assert.That(guide.Spans[i].Press - guide.Spans[i - 1].Release, Is.GreaterThanOrEqualTo(650));
            Assert.That(guide.FirstVisible(guide.Spans[i - 1].Release), Is.EqualTo(i));
        }
        Assert.That(guide.FirstVisible(0), Is.Zero);
    }
}
