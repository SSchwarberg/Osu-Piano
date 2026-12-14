using System.IO;
using System.Linq;
using System.Text;
using Decoder = osu.Game.Beatmaps.Formats.Decoder;
using NUnit.Framework;
using osu.Game.Audio;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Formats;
using osu.Game.IO;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Piano;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class PianoEditorTest
{
    [Test]
    public void ResizingPreservesHoldsAndRejectsOverfullChords()
    {
        var chart = new PianoBeatmap(PianoProfile.Default);
        chart.HitObjects.Add(new HoldNote { Column = 23, StartTime = 0, Duration = 500 });
        chart.HitObjects.Add(new Note { Column = 24, StartTime = 250 });
        chart.HitObjects.Add(new Note { Column = 24, StartTime = 500 });

        Assert.That(PianoBeatmap.FitLanes(chart, 2), Is.EqualTo(new[] { 1, 0, 1 }));
        Assert.That(PianoBeatmap.FitLanes(chart, 1), Is.Null);
        Assert.That(PianoBeatmap.FitLanes(chart, 88), Is.EqualTo(new[] { 23, 24, 24 }));
    }

    [Test]
    public void EditorUsesOriginalMusicXmlLanes()
    {
        var ruleset = new PianoRuleset();
        var chart = new PianoBeatmap(PianoProfile.Default with { Keys = PianoProfile.MidiPreset(32) });
        chart.BeatmapInfo.Ruleset = ruleset.RulesetInfo;
        chart.Difficulty.CircleSize = 32;
        chart.Metadata.Source = "MusicXML";
        chart.Metadata.AudioFile = "audio-celesta-track.wav";
        chart.HitObjects.Add(new Note { Column = 9, StartTime = 100 });
        var converter = new PianoConverter(chart, ruleset, PianoLibrary.Default);
        ((PianoEditorLayout)ruleset.EditorConversionMods.Single()).ApplyToBeatmapConverter(converter);
        var editable = (PianoBeatmap)converter.Convert();
        Assert.That(editable.HitObjects.Single().Column, Is.EqualTo(9));
        Assert.That(editable.SamplePitches[9], Is.EqualTo(50));
        Assert.That(editable.LiveTone, Is.EqualTo("celesta"));
    }

    [TestCase("regular")]
    [TestCase("piano")]
    [TestCase("celesta")]
    [TestCase("marimba")]
    [TestCase("tines")]
    [TestCase("pluck")]
    public void SaveAndReopenEveryKeyboardSize(string sound)
    {
        var ruleset = new PianoRuleset();
        for (int keys = 1; keys <= 88; keys++)
        {
            var chart = new PianoBeatmap(PianoProfile.Default with { Keys = PianoProfile.MidiPreset(keys) })
            {
                KeyboardSound = sound
            };
            chart.BeatmapInfo.Ruleset = ruleset.RulesetInfo;
            chart.Difficulty.CircleSize = keys;

            for (int lane = 0; lane < keys; lane++)
                chart.HitObjects.Add(new Note { Column = lane, StartTime = 100, Samples = [new HitSampleInfo(HitSampleInfo.HIT_CLAP)] });
            chart.HitObjects.Add(new HoldNote { Column = keys - 1, StartTime = 250, Duration = 375 });

            using var writer = new StringWriter();
            new LegacyBeatmapEncoder(chart, null, null).Encode(writer);
            using var reader = new LineBufferedReader(new MemoryStream(Encoding.UTF8.GetBytes(writer.ToString())));
            var decoded = Decoder.GetDecoder<Beatmap>(reader).Decode(reader);
            var reopened = (PianoBeatmap)new PianoConverter(decoded, ruleset, PianoLibrary.Default) { ForEditor = true }.Convert();

            Assert.That(reopened.TotalColumns, Is.EqualTo(keys));
            Assert.That(reopened.KeyboardSound, Is.EqualTo(sound));
            Assert.That(reopened.HitObjects.Take(keys).Select(n => n.Column), Is.EqualTo(Enumerable.Range(0, keys)));
            Assert.That(reopened.HitObjects[0].Samples.Select(s => s.Name), Does.Contain(HitSampleInfo.HIT_CLAP));
            Assert.That(reopened.HitObjects[^1], Is.TypeOf<HoldNote>());
            var hold = (HoldNote)reopened.HitObjects[^1];
            Assert.That((hold.Column, hold.StartTime, hold.Duration), Is.EqualTo((keys - 1, 250d, 375d)));
        }
    }
}
