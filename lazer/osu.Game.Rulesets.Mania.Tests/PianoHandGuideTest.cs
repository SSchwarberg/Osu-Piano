using System.Linq;
using NUnit.Framework;
using osu.Framework.Timing;
using osu.Framework.Testing;
using osu.Game.Beatmaps;
using osu.Game.Configuration;
using osu.Game.Rulesets.Piano.Skinning;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Piano;
using osu.Game.Rulesets.Scoring;
using osu.Game.Utils;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class PianoHandGuideTest
{
    [Test]
    public void SongCardUsesIndividualTitlesOnlyForPianoPacks()
    {
        var info = new BeatmapInfo
        {
            Metadata = new BeatmapMetadata { Title = "25K Beginner Classics #1", Source = "MusicXML", Tags = "musicxml piano pack-123" },
            DifficultyName = "Beginner 4 · In the Hall of the Mountain King"
        };
        Assert.That(PrismaHud.PackSongTitle(info), Is.EqualTo("In the Hall of the Mountain King"));
        info.DifficultyName = "Für Elise";
        Assert.That(PrismaHud.PackSongTitle(info), Is.EqualTo("Für Elise"));
        info.Metadata.Tags = "musicxml piano work-123";
        Assert.That(PrismaHud.PackSongTitle(info), Is.Null);
        info.Metadata.Tags = "pack-123";
        info.Metadata.Source = "Other game";
        Assert.That(PrismaHud.PackSongTitle(info), Is.Null);
    }

    private static PianoBeatmap song(params ManiaHitObject[] notes)
    {
        var map = new PianoBeatmap(PianoProfile.Default);
        map.HitObjects.AddRange(notes);
        return map;
    }

    private static Note key(double time, int lane) => new() { StartTime = time, Column = lane };

    private static void assertRow(PianoHandGuide guide, bool left, params int[] expected)
    {
        int[] lanes = Enumerable.Range(0, guide.Marks.Length)
                                .Where(l => guide.Left[l] == left && guide.Marks[l].Slot > 0).ToArray();
        Assert.That(lanes, Is.EqualTo(expected));
        Assert.That(lanes.Select(l => guide.Marks[l].Slot), Is.EqualTo(Enumerable.Range(1, expected.Length)));
    }

    [Test]
    public void BothHandsHaveFiveDistinctColoursAndReadLeftToRight()
    {
        var guide = new PianoHandGuide(song(key(100, 4), key(400, 9), key(600, 12), key(900, 16)),
            [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(0);
        assertRow(guide, true, 4, 5, 7, 9, 11);
        assertRow(guide, false, 12, 14, 16, 17, 19);
        Assert.That(Enumerable.Range(1, 5).Select(PianoHandOverlay.SlotColour).Distinct().Count(), Is.EqualTo(5));
    }

    [Test]
    public void BlackKeyGroupUsesThreeInnerFingersOnBothHands()
    {
        var guide = new PianoHandGuide(song(key(100, 6), key(300, 8), key(400, 10), key(400, 18), key(400, 20), key(400, 22)),
            [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(-2000);
        assertRow(guide, true, 4, 5, 7, 9, 11);
        assertRow(guide, false, 17, 19, 21, 23, 24);
        guide.UpdateMarks(100);
        assertRow(guide, true, 4, 6, 8, 10, 11);
        assertRow(guide, false, 17, 18, 20, 22, 24);
        guide.UpdateMarks(1000);
        assertRow(guide, true, 4, 5, 7, 9, 11);
        assertRow(guide, false, 17, 19, 21, 23, 24);
    }

    [Test]
    public void SugarPlumFairyKeepsLeftHandOnE3ThroughTheRest()
    {
        var map = song(new HoldNote { StartTime = 0, Duration = 638, Column = 9 },
            key(638, 14), key(957, 12), key(1277, 10), key(1596, 9),
            new HoldNote { StartTime = 1915, Duration = 638, Column = 8 },
            key(3191, 17), key(3830, 14), key(4468, 17), key(5745, 16), key(6064, 14),
            key(6383, 13), key(7021, 10), key(7340, 9));
        foreach (PianoModHandGuide mod in new PianoModHandGuide[] { new PianoModHandPositionPreview(), new PianoModRewind() })
        {
            var guide = new PianoHandGuide(map, [mod]) { Enabled = true };
            guide.UpdateMarks(1915);
            assertRow(guide, true, 4, 5, 8, 9, 11);
            Assert.That(guide.NoteSlot(8, 1915), Is.EqualTo(3));
            Assert.That(guide.NoteSlot(8, 2553, tail: true), Is.EqualTo(3));
            guide.UpdateMarks(5745);
            assertRow(guide, true, 4, 5, 7, 9, 11);
            Assert.That(guide.Movements[0], Is.Null);
            guide.UpdateMarks(7021);
            assertRow(guide, true, 4, 5, 7, 10, 11);
            Assert.That(guide.NoteSlot(10, 7021), Is.EqualTo(4));
            Assert.That(guide.NoteSlot(9, 7340), Is.EqualTo(4));
            guide.UpdateMarks(7340);
            assertRow(guide, true, 4, 5, 7, 9, 11);
        }
    }

    [Test]
    public void BlackKeysShareANeighbourWithoutUsingAnOutsideFinger()
    {
        foreach (int lane in new[] { 1, 3, 6, 8, 10, 13, 15, 18, 20, 22 })
        {
            int neighbour = lane == 10 ? 9 : lane + 1;
            var guide = new PianoHandGuide(song(key(500, lane), key(4300, neighbour)), [new PianoModHandPositionPreview()]) { Enabled = true };
            int slot = guide.NoteSlot(lane, 500);
            Assert.That(slot, Is.InRange(2, 4));
            Assert.That(guide.NoteSlot(neighbour, 4300), Is.EqualTo(slot));
            guide.UpdateMarks(500);
            Assert.That(guide.Marks[lane].Slot, Is.EqualTo(slot));
            guide.UpdateMarks(2000);
            Assert.That(guide.Marks[neighbour].Slot, Is.EqualTo(slot));
            Assert.That(guide.Movements.All(m => m == null), Is.True);
        }
    }

    [Test]
    public void SharpShiftsAnOtherwiseValidPositionAndKeepsItsColourThroughTheTail()
    {
        var map = song(key(500, 12), key(900, 19), new HoldNote { StartTime = 2400, Duration = 450, Column = 18 });
        var guide = new PianoHandGuide(map, [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(500);
        assertRow(guide, false, 12, 14, 16, 17, 19);
        Assert.That(guide.NoteSlot(19, 900), Is.EqualTo(5));
        Assert.That(guide.Movements[1]?.Direction, Is.EqualTo(1));
        Assert.That(guide.Movements[1]?.Lane, Is.EqualTo(18));
        guide.UpdateMarks(2400);
        assertRow(guide, false, 17, 18, 21, 23, 24);
        Assert.That(guide.NoteSlot(18, 2400), Is.EqualTo(2));
        Assert.That(guide.NoteSlot(18, 2850, true), Is.EqualTo(2));
    }

    [Test]
    public void AllPresetBlackNotesAndMarkersStayOnInnerFingers()
    {
        foreach (int size in new[] { 25, 32, 37, 49, 61, 88 })
        {
            var profile = PianoProfile.Default with { Keys = PianoProfile.MidiPreset(size) };
            var map = new PianoBeatmap(profile);
            for (int i = 0; i < size * 2; i++)
                map.HitObjects.Add(key(i * 500, i < size ? i : size * 2 - i - 1));
            var guide = new PianoHandGuide(map, [new PianoModHandPositionPreview()]) { Enabled = true };
            foreach (var n in map.HitObjects)
            {
                if (!MidiKeyboardLayout.IsSharp(profile.Keys[n.Column].Pitch)) continue;
                guide.UpdateMarks(n.StartTime);
                int finger = guide.NoteSlot(n.Column, n.StartTime);
                Assert.That(finger, Is.InRange(2, 4), $"{size} keys, lane {n.Column}");
                Assert.That(guide.Marks[n.Column].Slot, Is.EqualTo(finger));
            }
        }
    }

    [Test]
    public void MovementUsesCAndFAndKeepsFivePositionsThroughRestsAndFinalHold()
    {
        var guide = new PianoHandGuide(song(key(100, 12), key(500, 16), key(9000, 17), key(9400, 21),
            new HoldNote { StartTime = 9600, Duration = 2000, Column = 24 }), [new PianoModHandPositionPreview()]) { Enabled = true };
        foreach (double time in new double[] { -4000, 100, 4000 })
        {
            guide.UpdateMarks(time);
            assertRow(guide, false, 12, 14, 16, 17, 19);
            assertRow(guide, true);
        }
        foreach (double time in new double[] { 8500, 11000 })
        {
            guide.UpdateMarks(time);
            assertRow(guide, false, 17, 19, 21, 23, 24);
        }
    }

    [Test]
    public void APositionChangesBeforeUsingASixthDistinctKey()
    {
        var guide = new PianoHandGuide(song(Enumerable.Range(0, 5).Select(l => key(0, l)).Append(key(500, 5)).ToArray()),
            [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(0);
        assertRow(guide, true, 0, 1, 2, 3, 4);
        guide.UpdateMarks(500);
        Assert.That(guide.Marks[5].Slot, Is.Positive);
        Assert.That(guide.Marks.Count(m => m.Slot > 0), Is.EqualTo(5));
    }

    [Test]
    public void AdaptiveTargetGetsItsNumberBeforeATightChange()
    {
        var guide = new PianoHandGuide(song(key(100, 12), key(400, 24)), [new PianoModRewind()]) { Enabled = true };
        guide.UpdateMarks(200);
        assertRow(guide, false, 17, 19, 21, 23, 24);
        Assert.That(guide.Marks[24].Light, Is.Positive);
    }

    [Test]
    public void ShortCustomSidesKeepPhysicalOrderAndDoNotBorrowKeys()
    {
        var keys = PianoProfile.MidiRange(60, 67).Reverse().ToArray();
        var map = new PianoBeatmap(new PianoProfile(System.Guid.NewGuid(), "Reversed", keys, false, PianoLayout.Midi));
        map.HitObjects.Add(key(0, 7));
        map.HitObjects.Add(key(0, 0));
        map.HitObjects.Add(key(500, 6));
        var guide = new PianoHandGuide(map, [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(500);
        Assert.That(guide.Marks.Select(m => m.Slot), Is.EqualTo(new[] { 4, 3, 2, 1, 4, 3, 2, 1 }));
        Assert.That(guide.NoteSlot(6, 500), Is.EqualTo(guide.Marks[6].Slot));
    }

    [Test]
    public void FallingNotesUseTheFingerAtTheirAttackEvenAcrossHandChanges()
    {
        var map = song(key(100, 12), key(400, 17), key(700, 24), key(900, 17));
        var guide = new PianoHandGuide(map, [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(0);
        Assert.That(guide.Marks[17].Slot, Is.EqualTo(4));
        Assert.That(guide.NoteSlot(17, 400), Is.EqualTo(4));
        Assert.That(guide.NoteSlot(17, 900), Is.EqualTo(1));
        guide.UpdateMarks(600);
        Assert.That(guide.Marks[17].Slot, Is.EqualTo(1));
        Assert.That(guide.Marks[17].Light, Is.Positive);
        Assert.That(guide.NoteSlot(17, 400), Is.EqualTo(4));
        guide.Enabled = false;
        Assert.That(guide.NoteSlot(17, 900), Is.Zero);
    }

    [Test]
    public void ChordLightsRiseTogetherWhileTheOtherKeysStayDim()
    {
        var guide = new PianoHandGuide(song(key(2000, 12), key(2000, 16), key(2600, 14)),
            [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(800);
        Assert.That(guide.Marks[12].Light, Is.Zero);
        guide.UpdateMarks(1400);
        Assert.That(guide.Marks[12].Light, Is.EqualTo(0.5f));
        Assert.That(guide.Marks[16].Light, Is.EqualTo(0.5f));
        Assert.That(guide.Marks[14].Light, Is.Zero);
        guide.UpdateMarks(2000);
        Assert.That(guide.Marks[12].Light, Is.EqualTo(1));
        Assert.That(guide.Marks[16].Light, Is.EqualTo(1));
        Assert.That(guide.Marks[14].Light, Is.EqualTo(0.5f));
        Assert.That(guide.Marks[19].Light, Is.Zero);
        guide.UpdateMarks(2200);
        Assert.That(guide.Marks[12].Light, Is.Zero);
        guide.UpdateMarks(1400);
        Assert.That(guide.Marks[12].Light, Is.EqualTo(0.5f));
    }

    [Test]
    public void HoldStaysLitWhileOtherHandPreparesItsNextPosition()
    {
        var map = song(new HoldNote { StartTime = 500, Column = 0, Duration = 2500 }, key(500, 12), key(1500, 24));
        var guide = new PianoHandGuide(map, [new PianoModRewind()]) { Enabled = true };
        guide.UpdateMarks(900);
        Assert.That(guide.Marks[0].Light, Is.EqualTo(1));
        Assert.That(guide.Marks[24].Light, Is.EqualTo(0.5f));
        Assert.That(guide.NoteSlot(0, 3000, tail: true), Is.EqualTo(1));
        guide.UpdateMarks(3001);
        Assert.That(guide.Marks[0].Light, Is.GreaterThan(0.99f));
        guide.UpdateMarks(3200);
        Assert.That(guide.Marks[0].Light, Is.Zero);
    }

    [Test]
    public void ActiveTrainingModsHaveDistinctSidebarIcons()
    {
        var mods = new PianoRuleset().GetModsFor(PianoModTraining.Category).ToArray();
        Assert.That(mods.All(m => m.Icon.HasValue), Is.True);
        Assert.That(mods.Select(m => m.Icon).Distinct().Count(), Is.EqualTo(mods.Length));
        using var icons = PrismaHud.CreateTrainingIcons([.. mods, new PianoReplayLayout()]);
        Assert.That(icons.Anchor, Is.EqualTo(osu.Framework.Graphics.Anchor.BottomRight));
        Assert.That(icons.Children.Select(i => i.Mod.Acronym), Is.EquivalentTo(mods.Select(m => m.Acronym)));
    }

    [Test]
    public void GuidesCombineWithTrainingAndUseOneOverlay()
    {
        var map = song(key(500, 12));
        var piano = new PianoRuleset();
        var mods = piano.GetModsFor(PianoModTraining.Category).Where(m => m is not PianoModAutoplayRight).ToArray();
        Assert.That(ModUtils.CheckCompatibleSet(mods), Is.True);
        Assert.That(mods.All(m => !m.ValidForMultiplayer), Is.True);
        using var drawable = new DrawablePianoRuleset(piano, map, mods);
        Assert.That(drawable.Playfield.ChildrenOfType<PianoHandOverlay>().Count(), Is.EqualTo(1));
    }

    [Test]
    public void OpeningUsesPhysicalPitchAndSkipsAutomaticHand()
    {
        var map = song(key(100, 4), key(100, 16), key(500, 14), key(900, 12));
        map.SamplePitchOffset = 12;
        new PianoModAutoplayLeft().ApplyToBeatmap(map);
        var guide = new PianoHandGuide(map, [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(0);
        Assert.That(guide.NoteSlot(4, 100), Is.Zero);
        Assert.That(guide.Marks[4].Slot, Is.Zero);
        Assert.That(guide.Marks[16].Light, Is.Positive);
        Assert.That(guide.Marks[16].Slot, Is.EqualTo(3));
        Assert.That(guide.Marks[14].Slot, Is.EqualTo(2));
        Assert.That(guide.Marks[12].Slot, Is.EqualTo(1));
        guide.UpdateMarks(900);
        Assert.That(guide.Marks[12].Light, Is.EqualTo(1));
    }

    [Test]
    public void MovementWarnsBeforeChangingPositionInEitherDirection()
    {
        var map = song(key(100, 12), key(500, 16), key(4100, 23), key(5500, 12));
        var guide = new PianoHandGuide(map, [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(1000);
        Assert.That(guide.Movements[1], Is.Null);
        guide.UpdateMarks(1100);
        Assert.That(guide.Movements[1], Is.EqualTo(new PianoHandGuide.Movement(23, 3, 1100, 4100)));
        guide.UpdateMarks(2000);
        Assert.That(guide.Marks[12].Slot, Is.Zero);
        Assert.That(guide.Marks[23].Slot, Is.Positive);
        Assert.That(guide.Movements[1]?.Direction, Is.EqualTo(1));
        guide.UpdateMarks(4100);
        Assert.That(guide.Movements[1]?.Lane, Is.EqualTo(12));
        Assert.That(guide.Movements[1]?.Direction, Is.EqualTo(-1));
        guide.UpdateMarks(500);
        Assert.That(guide.Movements[1], Is.Null);
    }

    [Test]
    public void SimultaneousShiftsPointAtEachHandsOwnIncomingNote()
    {
        var guide = new PianoHandGuide(song(key(100, 0), key(100, 24), key(2500, 11), key(2500, 12)),
            [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(500);
        Assert.That(guide.Movements[0], Is.EqualTo(new PianoHandGuide.Movement(11, 2, 100, 2500)));
        Assert.That(guide.Movements[1], Is.EqualTo(new PianoHandGuide.Movement(12, -3, 100, 2500)));
    }

    [Test]
    public void ShiftDistanceUsesWhiteKeysInPitchOrderAndColumnsOnFlatLayouts()
    {
        var reversed = new PianoBeatmap(PianoProfile.Default with { Keys = PianoProfile.Default.Keys.Reverse().ToArray() });
        reversed.HitObjects.Add(key(100, 12)); // C4
        reversed.HitObjects.Add(key(2500, 0)); // C5
        var guide = new PianoHandGuide(reversed, [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(500);
        Assert.That(guide.Movements[1], Is.EqualTo(new PianoHandGuide.Movement(0, 3, 100, 2500)));

        var flat = new PianoBeatmap(PianoProfile.ComputerKeyboard);
        flat.HitObjects.Add(key(100, 12));
        flat.HitObjects.Add(key(2500, 24));
        guide = new PianoHandGuide(flat, [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(500);
        Assert.That(guide.Movements[1]?.Shift, Is.EqualTo(8));
    }

    [Test]
    public void CompactShiftShowsDistanceInBothDirectionsWithoutAStyleSetting()
    {
        var preview = new PianoModHandPositionPreview();
        Assert.That(preview.GetSettingsSourceProperties().Count(), Is.EqualTo(2));
        using var cue = new PianoHandOverlay.ShiftCue(false);
        var distance = cue.Children.OfType<osu.Game.Graphics.Sprites.OsuSpriteText>().Single();
        cue.Set(new PianoHandGuide.Movement(21, 2, 0, 1000), 500);
        Assert.That(distance.Text.ToString(), Is.EqualTo("2"));
        Assert.That(distance.X, Is.Positive);
        float width = cue.Width;
        cue.Set(new PianoHandGuide.Movement(12, -3, 1000, 2000), 1500);
        Assert.That(distance.Text.ToString(), Is.EqualTo("3"));
        Assert.That(distance.X, Is.Negative);
        Assert.That(cue.Width, Is.EqualTo(width));
        cue.Set(new PianoHandGuide.Movement(24, 12, 2000, 3000), 2500);
        Assert.That(distance.Text.ToString(), Is.EqualTo("12"));
        Assert.That(cue.Width, Is.GreaterThan(width));
    }

    [Test]
    public void RewindUsesTheRewindIdentifier()
    {
        var mod = new PianoRuleset().GetModsFor(PianoModTraining.Category).Single(m => m.Acronym == "RW");
        Assert.That(mod.Name, Is.EqualTo("Rewind"));
    }

    [Test]
    public void ShiftCuesSwitchSidesBeforeReachingEitherSidebar()
    {
        // Second white key from either edge, with both panels open, moving or collapsed.
        foreach (float left in new[] { 228f, 130f, 24f })
        foreach (float right in new[] { 1138f, 1236f, 1342f })
        {
            float key = (right - left) / 15;
            foreach (float width in new[] { 94f, 106f })
            {
                float l = PianoHandOverlay.ShiftX((left, right), left + key, left + 2 * key, width, 1);
                float r = PianoHandOverlay.ShiftX((left, right), right - 2 * key, right - key, width, -1);
                float margin = width / 2 + 12;
                Assert.That(l, Is.InRange(left + margin, right - margin));
                Assert.That(r, Is.InRange(left + margin, right - margin));
                Assert.That(l - width / 2, Is.GreaterThanOrEqualTo(left + 2 * key));
                Assert.That(r + width / 2, Is.LessThanOrEqualTo(right - 2 * key));
            }
        }
        Assert.That(PianoHandOverlay.ShiftX((228, 1138), 500, 560, 68, 1), Is.EqualTo(458));
        Assert.That(PianoHandOverlay.ShiftX((228, 1138), 500, 560, 68, -1), Is.EqualTo(602));
    }

    [Test]
    public void FingerSlidesFromItsCurrentPositionAndSnapsOnSeek()
    {
        using var marker = new PianoHandOverlay.Marker(true, 1);
        marker.Place(0, false, new(0, 0), 0, false);
        marker.Place(5, false, new(100, 0), 100, false);
        Assert.That(marker.X, Is.Zero);
        marker.Place(5, false, new(100, 0), 150, false);
        float halfway = marker.X;
        Assert.That(halfway, Is.InRange(1, 99));
        marker.Place(3, true, new(60, 25), 160, false);
        Assert.That(marker.X, Is.EqualTo(halfway));
        marker.Place(3, true, new(60, 25), 290, false);
        Assert.That(marker.Position, Is.EqualTo(new osuTK.Vector2(60, 25)));
        marker.Place(0, false, new(0, 0), 0, true);
        Assert.That(marker.Position, Is.EqualTo(osuTK.Vector2.Zero));
    }

    [Test]
    public void KorobeinikiSlidesBeforeBackToBackHoldsAndArrivesEvenWhenStopped()
    {
        // 25K, E4 -> A4 -> G#4. The last two attacks use the same finger.
        var guide = new PianoHandGuide(song(key(53878, 12),
            new HoldNote { StartTime = 54490, Column = 16, Duration = 612 },
            new HoldNote { StartTime = 55102, Column = 21, Duration = 1225 },
            new HoldNote { StartTime = 56327, Column = 20, Duration = 1836 },
            key(58776, 16)), [new PianoModHandPositionPreview()]) { Enabled = true };
        using var marker = new PianoHandOverlay.Marker(false, 4);
        float draw(double time)
        {
            guide.UpdateMarks(time);
            int lane = Enumerable.Range(12, 13).Single(l => guide.Marks[l].Slot == 4);
            marker.Place(lane, lane == 20, new(lane, 0), time, false, guide.Marks[lane].Arrival);
            return marker.X;
        }

        Assert.That(guide.NoteSlot(21, 55102), Is.EqualTo(4));
        Assert.That(guide.NoteSlot(20, 56327), Is.EqualTo(4));
        Assert.That(draw(54970), Is.EqualTo(17));
        Assert.That(guide.Movements[1]?.Shift, Is.EqualTo(2));
        Assert.That(draw(55030), Is.GreaterThan(17).And.LessThan(21));
        Assert.That(draw(55102), Is.EqualTo(21));
        Assert.That(draw(55102), Is.EqualTo(21));
        Assert.That(guide.Marks[21].Light, Is.EqualTo(1));
        Assert.That(draw(56195), Is.EqualTo(21));
        Assert.That(guide.Movements[1], Is.Null);
        Assert.That(draw(56260), Is.GreaterThan(20).And.LessThan(21));
        Assert.That(draw(56327), Is.EqualTo(20));
        Assert.That(guide.Marks[20].Light, Is.EqualTo(1));
    }

    [Test]
    public void FastShiftDoesNotSkipAStoppedAttackOrNeedAnotherFrameToArrive()
    {
        var guide = new PianoHandGuide(song(key(100, 12), key(180, 24), key(260, 12)),
            [new PianoModHandPositionPreview()]) { Enabled = true };
        using var marker = new PianoHandOverlay.Marker(false, 1);
        foreach (int time in new[] { 100, 100, 180, 180, 260 })
        {
            guide.UpdateMarks(time);
            int lane = time == 180 ? 17 : 12;
            var mark = guide.Marks[lane];
            Assert.That(mark.Slot, Is.EqualTo(1));
            marker.Place(lane, false, new(lane, 0), time, false, mark.Arrival);
            Assert.That(marker.X, Is.EqualTo(lane));
        }
    }

    [Test]
    public void PassingSharpMovesTheRingFingerWithoutDisplacingTheMiddleFinger()
    {
        var guide = new PianoHandGuide(song(key(0, 0), new HoldNote { StartTime = 500, Column = 1, Duration = 500 },
            key(1000, 2), key(1500, 4), key(2000, 5), key(2500, 7)), [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(700);
        assertRow(guide, true, 0, 1, 4, 5, 7);
        Assert.That(guide.NoteSlot(1, 500), Is.EqualTo(2));
        Assert.That(guide.NoteSlot(2, 1000), Is.EqualTo(2));
        Assert.That(guide.NoteSlot(4, 1500), Is.EqualTo(3));
        guide.UpdateMarks(1000);
        assertRow(guide, true, 0, 2, 4, 5, 7);
    }

    [Test]
    public void AccidentalsInChordsAndOverlappingHoldsKeepSeparateFingers()
    {
        foreach (var map in new[] {
            song(key(500, 1), key(500, 2)),
            song(new HoldNote { StartTime = 200, Column = 1, Duration = 700 }, key(500, 2)),
            song(new HoldNote { StartTime = 200, Column = 2, Duration = 700 }, key(500, 1)) })
        {
            var guide = new PianoHandGuide(map, [new PianoModHandPositionPreview()]) { Enabled = true };
            guide.UpdateMarks(500);
            Assert.That(guide.Marks[1].Slot, Is.Positive);
            Assert.That(guide.Marks[2].Slot, Is.GreaterThan(guide.Marks[1].Slot));
        }
    }

    [Test]
    public void SeparateBlackKeyIsOnlyNeededDuringTheChord()
    {
        var map = song(key(0, 8), key(200, 9), key(500, 8), key(500, 9), key(2000, 8), key(2400, 9), key(2900, 11));
        var guide = new PianoHandGuide(map, [new PianoModHandPositionPreview()]) { Enabled = true };
        guide.UpdateMarks(0);
        assertRow(guide, true, 4, 5, 7, 8, 11);
        guide.UpdateMarks(500);
        Assert.That(guide.Marks[8].Slot, Is.Positive);
        Assert.That(guide.Marks[9].Slot, Is.GreaterThan(guide.Marks[8].Slot));
        guide.UpdateMarks(2000);
        assertRow(guide, true, 4, 5, 7, 8, 11);
        Assert.That(guide.NoteSlot(8, 2000), Is.EqualTo(guide.NoteSlot(9, 2400)));
        guide.UpdateMarks(2400);
        assertRow(guide, true, 4, 5, 7, 9, 11);
    }

    [Test]
    public void PreviewControlsNumbersAndMovementLeadIndependently()
    {
        var map = song(key(100, 12), key(2500, 24));
        var preview = new PianoModHandPositionPreview { LookAhead = { Value = 1 }, ShowFingers = { Value = false } };
        var guide = new PianoHandGuide(map, [preview]) { Enabled = true };
        Assert.That(guide.ShowNumbers, Is.False);
        guide.UpdateMarks(1400);
        Assert.That(guide.Movements[1], Is.Null);
        Assert.That(guide.Marks[12].Slot, Is.Positive);
        guide.UpdateMarks(1500);
        Assert.That(guide.Movements[1]?.Direction, Is.EqualTo(1));
        guide.UpdateMarks(2500);
        Assert.That(guide.Marks[24].Light, Is.EqualTo(1));
        Assert.That(guide.Movements[1], Is.Null);
    }

    private static double finishRetry(PianoAdaptivePlayback playback, double time)
    {
        var clock = new StopwatchClock();
        int seeks = 0, resets = 0;
        double target = 0;
        clock.Start();
        bool tick(double ms) => playback.Update(time, ms, clock, t =>
        {
            seeks++;
            target = t;
            clock.Seek(t);
        }, t =>
        {
            resets++;
            Assert.That(t, Is.EqualTo(target));
        });

        for (int i = 0; playback.Countdown == 0 && i < 300; i++)
        {
            Assert.That(tick(20), Is.True);
            Assert.That(clock.IsRunning, Is.False);
            double next = playback.ReferenceTime!.Value;
            Assert.That(time - next, Is.InRange(0, 350));
            time = next;
        }
        Assert.That(playback.Countdown, Is.EqualTo(2));
        Assert.That(time, Is.EqualTo(target));
        Assert.That(tick(999), Is.True);
        Assert.That(playback.Countdown, Is.EqualTo(2));
        Assert.That(tick(1000), Is.True);
        Assert.That(playback.Countdown, Is.EqualTo(1));
        Assert.That(clock.IsRunning, Is.False);
        Assert.That(playback.ReferenceTime, Is.EqualTo(target));
        Assert.That(tick(1), Is.False);
        Assert.That(clock.IsRunning, Is.True);
        Assert.That(playback.ReferenceTime, Is.Null);
        Assert.That(playback.Pending, Is.False);
        Assert.That(seeks, Is.EqualTo(1));
        Assert.That(resets, Is.EqualTo(1));
        return target;
    }

    [Test]
    public void EarlierMissDuringRetryKeepsCheckpointAndRetryLimit()
    {
        var miss = key(6000, 14);
        var earlier = key(3000, 16);
        var playback = new PianoAdaptivePlayback(song(key(100, 12), earlier, miss), new PianoModRewind());
        playback.Judge(miss, HitResult.Great);
        Assert.That(playback.Pending, Is.False);
        playback.Judge(miss, HitResult.Miss);
        Assert.That(finishRetry(playback, 6200), Is.EqualTo(2000));
        Assert.That(playback.Entry, Is.Null);
        playback.Judge(earlier, HitResult.Miss);
        Assert.That(finishRetry(playback, 3200), Is.EqualTo(2000));
        playback.Judge(miss, HitResult.Miss);
        Assert.That(playback.Pending, Is.False);
    }

    [Test]
    public void CheckpointLeavesAFullSecondBeforeAnOlderNote()
    {
        var miss = key(6000, 14);
        var playback = new PianoAdaptivePlayback(song(key(200, 12), key(2100, 16), key(2850, 17), key(3650, 18), miss), new PianoModRewind());
        playback.Judge(miss, HitResult.Miss);
        double target = finishRetry(playback, 6200);
        Assert.That(target, Is.InRange(420, 1100));
        Assert.That(playback.Entry, Is.Null);
    }

    [Test]
    public void DensePassageWaitsForEntireFirstChordWithoutRestartingTheSong()
    {
        var map = song(Enumerable.Range(0, 100).SelectMany(i => new[] { key(250 * i, 0), key(250 * i, 2) }).ToArray());
        var playback = new PianoAdaptivePlayback(map, new PianoModRewind());
        playback.Judge((Note)map.HitObjects[160], HitResult.Miss);
        double target = finishRetry(playback, 20200);
        Assert.That(target, Is.InRange(15875, 16125));
        var chord = map.HitObjects.OfType<Note>().Where(n => n.StartTime > target).Take(2).ToArray();
        var entry = playback.Entry!;
        var clock = new StopwatchClock();
        clock.Seek(chord[0].StartTime + 10);
        clock.Start();
        entry.Update(clock, t => clock.Seek(t), false);
        Assert.That(clock.IsRunning, Is.False);
        playback.Judge(chord[0], HitResult.Perfect);
        entry.Update(clock, t => clock.Seek(t), false);
        Assert.That(entry.LimitTime(25000), Is.EqualTo(chord[0].StartTime));
        playback.Judge(chord[1], HitResult.Perfect);
        entry.Update(clock, t => clock.Seek(t), false);
        Assert.That(clock.IsRunning, Is.True);
        Assert.That(entry.LimitTime(25000), Is.EqualTo(25000));
    }

    [Test]
    public void CheckpointKeepsEarlyAndLateInputsWithTheirNotes()
    {
        var map = song(Enumerable.Range(0, 100).Select(i => key(200 * i, i % 5)).ToArray());
        var playback = new PianoAdaptivePlayback(map, new PianoModRewind());
        // The two closest midpoints, 11900 and 12100, would split a judgement.
        playback.Judge((Note)map.HitObjects[59], HitResult.Meh, 11910);
        playback.Judge((Note)map.HitObjects[61], HitResult.Meh, 12090);
        playback.Judge((Note)map.HitObjects[80], HitResult.Miss);
        Assert.That(finishRetry(playback, 16200), Is.AnyOf(11700d, 12300d));
    }

    [Test]
    public void RetrySkipsAutomaticNotesAndReplaysMissedHoldsFromTheirHead()
    {
        var hold = new HoldNote { StartTime = 3000, Duration = 5500, Column = 12 };
        var map = song(key(100, 0), hold);
        hold.ApplyDefaults(map.ControlPointInfo, map.Difficulty);
        new PianoModAutoplayLeft().ApplyToBeatmap(map);
        var playback = new PianoAdaptivePlayback(map, new PianoModRewind());
        playback.Judge((Note)map.HitObjects[0], HitResult.Miss);
        Assert.That(playback.Pending, Is.False);
        playback.Judge(hold.Tail, HitResult.Miss);
        Assert.That(finishRetry(playback, 8700), Is.LessThanOrEqualTo(hold.StartTime - 1000));
    }
}
