using System;
using System.IO;
using System.IO.Compression;
using NUnit.Framework;
using osu.Game.Rulesets.Piano;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class PianoDownloadTest
{
    [TestCase("v1.0.10", "1.0.9", true)]
    [TestCase("1.0.4", "1.0.4.0", false)]
    [TestCase("v1.0.3", "1.0.4", false)]
    [TestCase("v1.0.4", "1.0.4-beta.2", true)]
    public void StableReleaseLink(string tag, string installed, bool newer)
    {
        var release = PianoUpdater.ParseRelease(tag, installed);
        Assert.That(release.Url, Is.EqualTo($"https://github.com/SSchwarberg/Osu-Piano/releases/tag/{tag}"));
        Assert.That(release.IsNewer, Is.EqualTo(newer));
    }

    [TestCase("v1.0.5-beta.1")]
    [TestCase("https://example.org")]
    [TestCase("v1.0.5/other")]
    public void InvalidReleaseTag(string tag) =>
        Assert.Throws<InvalidDataException>(() => PianoUpdater.ParseRelease(tag, "1.0.3"));

    [TestCase("audio.ogg", true, true)]
    [TestCase("audio.ogg", false, false)]
    [TestCase("nested.zip", true, false)]
    [TestCase("unrelated.dll", true, false)]
    [TestCase("extra/../cover.png", true, false)]
    [TestCase("nested/song.osu", true, false)]
    [TestCase("CHART.OSU", true, false)]
    public void ValidateBeforeExtraction(string name, bool correctHash, bool accepted)
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(temp.FullName, "pack.zip");
            string output = temp.CreateSubdirectory("output").FullName;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("chart.osu").Open()))
                    writer.WriteLine("osu!piano v1 columns=25");
                zip.CreateEntry(name);
            }

            string hash = correctHash ? PianoSong.FileHash(path) : new string('0', 64);
            if (accepted)
            {
                PianoDownload.Extract(path, output, hash);
                Assert.That(File.Exists(Path.Combine(output, "chart.osu")), Is.True);
            }
            else
            {
                Assert.Throws<InvalidDataException>(() => PianoDownload.Extract(path, output, hash));
                Assert.That(Directory.GetFileSystemEntries(output), Is.Empty);
            }
        }
        finally
        {
            temp.Delete(true);
        }
    }
}
