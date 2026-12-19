using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Game.Rulesets.Piano;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class PianoArchiveDropTest
{
    private const string piano = "osu!piano v1 columns=25";
    private const string standard = "osu file format v14\n[General]\nMode:3";

    [Test]
    public async Task RepeatedPianoDropHasOneOwnerAndKeepsSource()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            string path = archive(temp, "25K Beginner Game Songs #2.osz", piano, piano);
            int handled = 0;
            for (int i = 1; i <= 2; i++)
            {
                await PianoArchiveDrop.Dispatch([path, path], file =>
                {
                    using var zip = ZipFile.OpenRead(file);
                    Assert.That(zip.Entries.Count, Is.EqualTo(2));
                    handled++;
                    return Task.CompletedTask;
                }, _ => throw new AssertionException("The same file reached the standard importer."));
                Assert.That(handled, Is.EqualTo(i));
                Assert.That(File.Exists(path), Is.True);
            }
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Test]
    public async Task MixedDropPreservesStandardBatch()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            string native = archive(temp, "piano.OSZ", piano);
            string legacy = archive(temp, "legacy.osz", "osu file format v14\n[General]\nMode:piano");
            string mania = archive(temp, "mania.osz", standard);
            string mixed = archive(temp, "mixed.osz", piano, standard);
            string other = archive(temp, "other.olz", standard);
            string collection = archive(temp, "collection.zip", piano);
            var received = new List<string>();
            int batches = 0;
            await PianoArchiveDrop.Dispatch([native, mania, mixed, other, legacy, collection], file =>
            {
                received.Add(file);
                return Task.CompletedTask;
            }, files =>
            {
                Assert.That(files, Is.EqualTo(new[] { mania, mixed, other }));
                batches++;
                return Task.CompletedTask;
            });
            Assert.That(received, Is.EqualTo(new[] { native, legacy, collection }));
            Assert.That(batches, Is.EqualTo(1));
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private static string archive(DirectoryInfo temp, string name, params string[] headers)
    {
        string path = Path.Combine(temp.FullName, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        for (int i = 0; i < headers.Length; i++)
        {
            using var writer = new StreamWriter(zip.CreateEntry($"{i}.osu").Open());
            writer.WriteLine(headers[i]);
        }
        return path;
    }
}
