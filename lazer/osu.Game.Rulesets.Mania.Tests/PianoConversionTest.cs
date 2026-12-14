using System;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using osu.Framework.Input.Bindings;
using osu.Game.Rulesets.Mania.Beatmaps;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Piano;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class PianoConversionTest
{
    [Test]
    public void OnlyTheOriginalHomeRowMigratesToThe25KeyPreset()
    {
        var home = PianoProfile.Default;
        Assert.That(home.IsMidiPreset, Is.True);
        Assert.That(home.Keys, Is.EqualTo(PianoProfile.MidiRange(48, 72)));
        var midi = home with { Name = "Home row" };
        Assert.That(midi.UpgradeStarter().Name, Is.EqualTo("25-key MIDI"));
        var old = midi with { Keys = [new(60, "D"), new(62, "F"), new(64, "J"), new(65, "K")], MidiPresetLayout = null };
        Assert.That(old.UpgradeStarter().Keys, Is.EqualTo(home.Keys));
        foreach (var custom in new[] { old with { Id = Guid.NewGuid() }, old with { Name = "My piano" },
                     old with { Keys = [new(60, "A")] }, old with { MidiPresetLayout = false } })
            Assert.That(custom.UpgradeStarter(), Is.SameAs(custom));
    }

    [Test]
    public void ComputerStarterIsPlayableOnInstallAndUpgradesPreserveUserChoices()
    {
        var fresh = PianoLibrary.Default;
        fresh.Validate();
        var computer = fresh.Selected;
        Assert.That(computer.Name, Is.EqualTo("Computer keyboard"));
        Assert.That(fresh.ForKeyCount(25), Is.SameAs(computer));
        Assert.That(computer.Notes, Is.EqualTo(Enumerable.Range(48, 25)));
        Assert.That(computer.Keys.All(k => !k.Input.StartsWith("Midi")), Is.True);
        Assert.That(new[] { 64, 62, 60 }.Select(p => computer.Keys.Single(k => k.Pitch == p).Input), Is.EqualTo(new[] { "E", "W", "Q" }));

        var midi = PianoProfile.Default with { Name = "Home row" };
        var custom = midi with { Id = Guid.NewGuid(), Name = "My layout" };
        var upgraded = new PianoLibrary(custom.Id, [custom, midi]) { OfflineMode = true }.UpgradeStarters();
        Assert.That(upgraded.Selected, Is.SameAs(custom));
        Assert.That(upgraded.Profiles.Select(p => p.Id), Is.EqualTo(new[] { custom.Id, midi.Id, computer.Id }));
        Assert.That(upgraded.Profiles[1].Name, Is.EqualTo("25-key MIDI"));
        Assert.That(upgraded.OfflineMode, Is.True);
        var deleted = upgraded with { Profiles = [custom, upgraded.Profiles[1]] };
        var restored = JsonSerializer.Deserialize<PianoLibrary>(JsonSerializer.Serialize(deleted))!;
        Assert.That(restored.UpgradeStarters().Profiles.Length, Is.EqualTo(2));
    }

    [Test]
    public void EveryRangeSurvivesProfileRoundTrip()
    {
        for (int size = 1; size <= 88; size++)
        {
            var keys = PianoProfile.MidiRange(20 + size, 21);
            var profile = new PianoProfile(Guid.NewGuid(), $"{size}K", keys);
            var library = new PianoLibrary(profile.Id, [profile]);
            var restored = JsonSerializer.Deserialize<PianoLibrary>(JsonSerializer.Serialize(library))!;
            restored.Validate();
            Assert.That(restored.Selected.Keys, Is.EqualTo(keys));
            for (int i = 0; i < size; i++)
            {
                Assert.That(PianoProfile.ParsePitch(PianoProfile.NoteName(keys[i].Pitch)), Is.EqualTo(21 + i));
                Assert.That((int)Enum.Parse<InputKey>(keys[i].Input), Is.EqualTo((int)InputKey.MidiA0 + i));
            }
        }
    }

    [Test]
    public void ConversionKeepsTimeAndReleasesAcrossEveryKeyCount()
    {
        var source = new ManiaBeatmap(new StageDefinition(4));
        source.BeatmapInfo.Ruleset = new ManiaRuleset().RulesetInfo;
        source.HitObjects.Add(new HoldNote { Column = 0, StartTime = 100, Duration = 300 });
        source.HitObjects.Add(new Note { Column = 0, StartTime = 200 });
        source.HitObjects.Add(new Note { Column = 3, StartTime = 401 });
        for (int size = 1; size <= 88; size++)
        {
            var profile = new PianoProfile(Guid.NewGuid(), "Test", PianoProfile.MidiRange(21, 20 + size));
            var result = (PianoBeatmap)new PianoConverter(source, new PianoRuleset(), profile).Convert();
            Assert.That(result.TotalColumns, Is.EqualTo(size));
            Assert.That(result.HitObjects.Select(h => h.Column), Is.All.InRange(0, size - 1));
            var hold = (HoldNote)result.HitObjects[0];
            Assert.That(hold.EndTime, Is.EqualTo(400));

            if (size == 1)
                Assert.That(result.HitObjects.Count, Is.EqualTo(1));
            else
                Assert.That(result.HitObjects[1].Column, Is.Not.EqualTo(hold.Column));
        }
        Assert.That(source.HitObjects[1].Column, Is.Zero);
    }

    [Test]
    public void NativeMapsResolveProfilesInSavedPriorityOrder()
    {
        PianoProfile profile(int size, string name) => new(Guid.NewGuid(), name, PianoProfile.MidiRange(21, 20 + size));
        var small = profile(24, "24");
        var first = profile(48, "First");
        var second = profile(48, "Second");
        var wide = profile(61, "61");
        var library = new PianoLibrary(small.Id, [wide, first, second, small]);
        var ruleset = new PianoRuleset();
        var source = new ManiaBeatmap(new StageDefinition(48));
        source.BeatmapInfo.Ruleset = ruleset.RulesetInfo;
        source.HitObjects.Add(new Note { Column = 47 });
        PianoBeatmap convert(PianoLibrary saved) => (PianoBeatmap)new PianoConverter(source, ruleset, saved).Convert();

        Assert.That(convert(library).Profile.Id, Is.EqualTo(first.Id));
        Assert.That(convert(library with { Profiles = [second, wide, first, small] }).Profile.Id, Is.EqualTo(second.Id));
        Assert.That(convert(library with { Active = second.Id }).Profile.Id, Is.EqualTo(second.Id));
        Assert.That(convert(library with { Active = wide.Id }).Profile.Id, Is.EqualTo(first.Id));
        var trimmed = convert(library with { Profiles = [small, wide] });
        Assert.That(trimmed.Profile.Id, Is.EqualTo(wide.Id));
        Assert.That(trimmed.Profile.Keys, Is.EqualTo(PianoProfile.MidiRange(36, 83)));
        var fallback = convert(library with { Profiles = [small] });
        Assert.That(fallback.Profile.Keys, Is.EqualTo(PianoProfile.MidiRange(36, 83)));

        source.BeatmapInfo.Ruleset = new ManiaRuleset().RulesetInfo;
        Assert.That(convert(library).Profile, Is.SameAs(small));
    }

    [TestCase(0, 31)]
    [TestCase(9, 23)]
    public void Missing32KeyProfileUsesCOctavesAndPreservesMusicXmlPitches(int low, int high)
    {
        var ruleset = new PianoRuleset();
        var source = new ManiaBeatmap(new StageDefinition(32));
        source.BeatmapInfo.Ruleset = ruleset.RulesetInfo;
        source.Metadata.Source = "MusicXML";
        source.HitObjects.Add(new Note { Column = low });
        source.HitObjects.Add(new HoldNote { Column = high, StartTime = 100, Duration = 200 });
        var result = (PianoBeatmap)new PianoConverter(source, ruleset, PianoLibrary.Default).Convert();
        Assert.That(result.Profile.Notes, Is.EqualTo(Enumerable.Range(48, 32)));
        Assert.That(Enumerable.Range(0, 32).Where(result.Profile.StartsOctave), Is.EqualTo(new[] { 12, 24 }));
        Assert.That(result.HitObjects.Select(h => result.SamplePitches[h.Column]), Is.EqualTo(new[] { 41 + low, 41 + high }));
    }

    [Test]
    public void DoubleKeyboardRetains49KeyProfileBindingsAndAddsFourWheelActions()
    {
        var ruleset = new PianoRuleset();
        var source = new ManiaBeatmap(new StageDefinition(52));
        source.BeatmapInfo.Ruleset = ruleset.RulesetInfo;
        source.HitObjects.AddRange(Enumerable.Range(0, 52).Select(i => new Note { Column = i }));
        var profile = PianoProfile.Default with { Keys = PianoProfile.MidiPreset(49) };
        var result = (PianoBeatmap)new PianoConverter(source, ruleset, profile).Convert();
        Assert.That(result.Profile.Keys.Take(48), Is.EqualTo(profile.Keys.Take(48)));
        Assert.That(result.Profile.Keys.Skip(48).Select(k => k.Input), Is.EqualTo(new[] { "Up", "Down", "Left", "Right" }));
        Assert.That(result.HitObjects.Select(h => h.Column), Is.EqualTo(Enumerable.Range(0, 52)));
    }

    [Test]
    public void ProKeysUsesChartPitchesOnFullSizeKeyboard()
    {
        var ruleset = new PianoRuleset();
        var source = new ManiaBeatmap(new StageDefinition(25));
        source.BeatmapInfo.Ruleset = ruleset.RulesetInfo;
        source.Metadata.Source = "Rock Band 3";
        var profile = PianoProfile.Default with { Keys = PianoProfile.MidiPreset(88) };
        var result = (PianoBeatmap)new PianoConverter(source, ruleset, profile).Convert();
        Assert.That(result.Profile.Keys, Is.EqualTo(PianoProfile.MidiRange(48, 72)));
    }

    [TestCase(25, 48)]
    [TestCase(37, 48)]
    [TestCase(49, 36)]
    [TestCase(61, 36)]
    [TestCase(88, 21)]
    public void MidiPresetKeysAndOctaves(int size, int first)
    {
        var profile = new PianoProfile(Guid.NewGuid(), "MIDI", PianoProfile.MidiPreset(size), true);
        Assert.That(profile.Notes, Is.EqualTo(Enumerable.Range(first, size)));
        for (int i = 0; i < size; i++)
        {
            bool boundary = i > 0 && (first + i) % 12 == 0;
            Assert.That(profile.StartsOctave(i), Is.EqualTo(boundary));
            Assert.That((profile with { MidiPresetLayout = false }).StartsOctave(i), Is.False);
        }
        Assert.That((profile with { MidiPresetLayout = null }).IsMidiPreset, Is.True);
    }

    [Test]
    public void EachHandChangesOctaveOnlyAfterItsOwnRest()
    {
        int[] pitches = Enumerable.Range(21, 88).ToArray();
        var allocator = new PianoLaneAllocator(pitches);
        int play(int pitch, int time, int end) => pitches[allocator.Allocate((pitch - 21 + 0.5) / 88, time, end)];
        Assert.That(play(36, 100, 1000), Is.EqualTo(36));
        Assert.That(play(72, 100, 100), Is.EqualTo(72));
        Assert.That(play(86, 449, 449), Is.EqualTo(74));
        Assert.That(play(86, 799, 799), Is.EqualTo(86));
        Assert.That(play(51, 1349, 1349), Is.EqualTo(39));
        Assert.That(play(51, 1699, 1699), Is.EqualTo(51));
    }

    [Test]
    public void RepeatedNotesRestAfterTapsAndHoldReleases()
    {
        var allocator = new PianoLaneAllocator([60, 62, 64, 65]);
        int held = allocator.Allocate(0, 0, 500);
        int next = allocator.Allocate(0, 501, 501);
        Assert.That(next, Is.GreaterThanOrEqualTo(0).And.Not.EqualTo(held));
        int third = allocator.Allocate(0, 550, 550);
        Assert.That(third, Is.GreaterThanOrEqualTo(0).And.Not.EqualTo(next).And.Not.EqualTo(held));
        Assert.That(allocator.Allocate(0, 500 + PianoLaneAllocator.LaneRestMilliseconds, 700), Is.EqualTo(held));
    }

    [Test]
    public void DenseChordsStayWithinTwoHands()
    {
        var keys = PianoProfile.MidiRange(21, 108);
        var allocator = new PianoLaneAllocator(keys.Select(k => k.Pitch).ToArray());
        var lanes = Enumerable.Range(0, 88).Select(i => allocator.Allocate((i + 0.5) / 88, 10, 100)).Where(i => i >= 0).ToArray();
        Assert.That(lanes.Distinct().Count(), Is.EqualTo(lanes.Length));
        foreach (var hand in lanes.GroupBy(i => i >= 44))
        {
            Assert.That(hand.Count(), Is.LessThanOrEqualTo(5));
            Assert.That(hand.Max() - hand.Min(), Is.LessThanOrEqualTo(12));
        }
        Assert.That(allocator.Allocate(1, 450, 450), Is.EqualTo(87));
    }
}
