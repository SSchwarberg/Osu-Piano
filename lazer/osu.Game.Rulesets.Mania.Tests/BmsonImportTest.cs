using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using osu.Game.Rulesets.Piano;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class BmsonImportTest
{
    [Test]
    public void FindsSongsWhenSelectingAnExampleCollectionFormatOrSong()
    {
        var pack = Directory.CreateTempSubdirectory();
        try
        {
            var format = pack.CreateSubdirectory("24K-bmson");
            var first = format.CreateSubdirectory("Ode-to-Joy-Middle-Phrase");
            var second = format.CreateSubdirectory("Prelude-in-C-Bars-5-8");
            File.WriteAllText(Path.Combine(first.FullName, "chart.BMSON"), "{}");
            File.WriteAllText(Path.Combine(first.FullName, "hard.bmson"), "{}");
            File.WriteAllText(Path.Combine(second.FullName, "chart.bmson"), "{}");
            var empty = pack.CreateSubdirectory("empty");
            Assert.That(PianoSong.FindSongFolders(pack.FullName), Is.EquivalentTo(new[] { first.FullName, second.FullName }));
            Assert.That(PianoSong.FindSongFolders(format.FullName), Has.Length.EqualTo(2));
            Assert.That(PianoSong.FindSongFolders(first.FullName), Is.EqualTo(new[] { first.FullName }));
            Assert.That(PianoSong.FindSongFolders(empty.FullName), Is.Empty);
        }
        finally
        {
            pack.Delete(true);
        }
    }

    [TestCase(24, false)]
    [TestCase(24, true)]
    [TestCase(48, false)]
    [TestCase(48, true)]
    public void ImportsOriginalLanesAndRendersLayeredAudio(int keys, bool wheels)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            // One second of constant-amplitude mono PCM, so layering and silent gaps are measurable.
            using (var wav = new BinaryWriter(File.Create(Path.Combine(folder.FullName, "key.wav"))))
            {
                wav.Write("RIFF"u8);
                wav.Write(36 + 44100);
                wav.Write("WAVEfmt "u8);
                wav.Write(16);
                wav.Write((short)1);
                wav.Write((short)1);
                wav.Write(22050);
                wav.Write(44100);
                wav.Write((short)2);
                wav.Write((short)16);
                wav.Write("data"u8);
                wav.Write(44100);
                for (int i = 0; i < 22050; i++) wav.Write((short)4000);
            }

            int columns = wheels ? keys + keys / 12 : keys;
            var chord = Enumerable.Range(1, columns).Select(lane => new { x = keys == 48 && !wheels && lane > 24 ? lane + 2 : lane, y = 0, l = 0, c = false }).ToList();
            if (keys == 48)
                chord.Add(new { x = 27, y = 120, l = 0, c = true });
            chord.Add(new { x = 24, y = 240, l = 480, c = true });
            chord.Add(new { x = 0, y = 720, l = 0, c = false });
            var chart = new
            {
                info = new { title = "Test", chart_name = wheels ? $"[{keys}K] Study" : keys == 24 ? "24K Study" : "Study", mode_hint = keys == 24 ? "keyboard-24k" : "keyboard-24k-double", init_bpm = 120 },
                bpm_events = new[] { new { y = 480, bpm = 60 } },
                stop_events = new[] { new { y = 480, duration = 120 } },
                sound_channels = new[] { new { name = "key.wav", notes = chord }, new { name = "key.wav", notes = chord.Take(1).ToList() } }
            };
            File.WriteAllText(Path.Combine(folder.FullName, "test.bmson"), JsonSerializer.Serialize(chart));
            using var song = PianoSong.Prepare(folder.FullName);
            var lines = File.ReadAllLines(Path.Combine(song.Directory, "chart-0.osu"));
            Assert.That(lines, Does.Contain("Mode:piano"));
            Assert.That(lines, Does.Contain($"Version:{chart.info.chart_name}"));
            Assert.That(lines, Does.Contain($"CircleSize:{columns}"));
            var objects = lines.Skip(Array.IndexOf(lines, "[HitObjects]") + 1).ToList();
            Assert.That(objects, Has.Count.EqualTo(columns + (keys == 48 ? 2 : 1)));
            Assert.That(objects.Take(columns).Select(hit => int.Parse(hit.Split(',')[0]) * columns / 512),
                Is.EqualTo(Enumerable.Range(0, columns)));
            if (keys == 48)
                Assert.That(int.Parse(objects[columns].Split(',')[0]) * columns / 512, Is.EqualTo(24));
            Assert.That(objects.Last(), Does.Contain(",500,128,0,2500:"));
            var audio = File.ReadAllBytes(Path.Combine(song.Directory, "audio-0.wav"));
            Assert.That(BitConverter.ToInt16(audio, 44 + 4410 * 4), Is.InRange(7900, 8100));
            Assert.That(BitConverter.ToInt16(audio, 44 + 44100 * 2 * 4), Is.Zero);
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
