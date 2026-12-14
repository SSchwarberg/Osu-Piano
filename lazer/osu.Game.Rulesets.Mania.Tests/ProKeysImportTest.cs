using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using osu.Game.Rulesets.Piano;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class ProKeysImportTest
{
    [Test]
    public void ImportsOnlyProKeysDifficultiesOnTheSharedTempoMap()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using (var midi = File.Create(Path.Combine(folder.FullName, "notes.mid")))
            {
                midi.Write(Convert.FromHexString("4D546864000000060001000600F0")); // format 1, 6 tracks, 240 PPQN
                track(midi, "", Convert.FromHexString("00FF510307A1208170FF51030F4240"));
                foreach (string difficulty in new[] { "E", "M", "H", "X" })
                    track(midi, $"PART REAL_KEYS_{difficulty}", Convert.FromHexString(
                        "0090006400800000" + // range marker
                        "00903064004864007464" + // C3, C5 and overdrive, with running status
                        "3C904800" + // C5 tap, velocity-zero note-off
                        "832480300000807400")); // C3 hold ends at tick 480
                track(midi, "PART KEYS", Convert.FromHexString("0090306478803000"));
            }
            File.WriteAllBytes(Path.Combine(folder.FullName, "song.wav"), new byte[44]);
            File.WriteAllText(Path.Combine(folder.FullName, "song.ini"), "[song]\nname = Range study\nartist = Test artist");
            using var song = PianoSong.Prepare(folder.FullName);
            Assert.That(song.Count, Is.EqualTo(4));
            Assert.That(Directory.GetFiles(song.Directory, "*.wav"), Has.Length.EqualTo(1));
            var charts = Directory.GetFiles(song.Directory, "*.osu").Select(File.ReadAllLines).ToArray();
            Assert.That(charts.Select(lines => lines.Single(s => s.StartsWith("Version:"))),
                Is.EquivalentTo(new[] { "Easy", "Medium", "Hard", "Expert" }.Select(d => $"Version:Pro Keys {d}")));
            foreach (var lines in charts)
            {
                Assert.That(lines, Does.Contain("CircleSize:25"));
                Assert.That(lines, Does.Contain("Title:Range study"));
                Assert.That(lines, Does.Contain("Source:Rock Band 3"));
                Assert.That(lines, Does.Contain("500,1000,4,1,0,0,1,0"));
                Assert.That(lines.Skip(Array.IndexOf(lines, "[HitObjects]") + 1),
                    Is.EqualTo(new[] { "10,192,0,128,0,1500:0:0:0:0:", "501,192,0,1,0" }));
            }
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private static void track(Stream midi, string name, byte[] events)
    {
        using var payload = new MemoryStream();
        payload.Write(new byte[] { 0, 0xff, 3, (byte)name.Length });
        payload.Write(Encoding.ASCII.GetBytes(name));
        payload.Write(events);
        payload.Write(new byte[] { 0, 0xff, 0x2f, 0 });
        midi.Write("MTrk"u8);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, (int)payload.Length);
        midi.Write(length);
        payload.WriteTo(midi);
    }
}
