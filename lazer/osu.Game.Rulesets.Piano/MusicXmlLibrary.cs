using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Platform;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Extensions;
using osu.Game.Overlays.Notifications;
using Realms;

namespace osu.Game.Rulesets.Piano;

internal sealed record MusicXmlEdition(string Title, string Artist, string Difficulty, int Columns, string ScoreHash, bool IsPack = false)
{
    private static string id(params string[] parts) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', parts)))).ToLowerInvariant();

    internal string Tags => (IsPack ? "musicxml piano pack-" : "musicxml piano work-") + id(Artist.Trim().Normalize().ToUpperInvariant(), Title.Trim().Normalize().ToUpperInvariant());
    internal static string? PreviousPackTitle(string title)
    {
        if (title == "25K Beginner Classics #1") return "25K Beginner Classics";
        if (title == "25K Beginner Game Songs #1") return "25K Beginner Gaming Legends";
        int index = Array.FindIndex(MusicXmlSong.KeyboardSizes, size => title == $"{size}K Song Pack 1");
        return index < 0 ? null : $"Song pack {index + 1}";
    }

    internal string ChartFilename => "chart-" + id(Difficulty, Columns.ToString(CultureInfo.InvariantCulture), ScoreHash) + ".osu";
}

internal static class MusicXmlLibrary
{
    private static readonly SemaphoreSlim importLock = new(1);
    private static readonly Lazy<Dictionary<(string, string, string, int), string[]>> previousCharts = new(readCatalog);

    private static Dictionary<(string, string, string, int), string[]> readCatalog()
    {
        using var stream = typeof(MusicXmlLibrary).Assembly.GetManifestResourceStream("osu.Game.Rulesets.Piano.Resources.Import.LegacyMusicXml.tsv");
        // The optional catalogue only identifies obsolete singleton imports from older packs.
        if (stream == null) return [];
        using var reader = new StreamReader(stream);
        var result = new Dictionary<(string, string, string, int), string[]>();
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split('\t');
            result.Add((fields[0], fields[1], fields[2], int.Parse(fields[3], CultureInfo.InvariantCulture)), fields[4..]);
        }
        return result;
    }

    internal static async Task<Live<BeatmapSetInfo>?> Import(PianoSong song, IModelImporter<BeatmapSetInfo> importer, RealmAccess realm, Storage storage)
    {
        var edition = song.Edition!;
        string tags = edition.Tags;
        string? legacyTags = edition.IsPack && MusicXmlEdition.PreviousPackTitle(edition.Title) is { } previous
            ? (edition with { Title = previous }).Tags : null;
        await importLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var matches = realm.Run(r =>
            {
                r.Refresh();
                var charts = r.All<BeatmapInfo>();
                var siblings = charts.Filter("Metadata.Tags == $0 OR Metadata.Tags == $1", tags, legacyTags ?? tags).AsEnumerable()
                    .Select(b => b.BeatmapSet!).Where(s => !s.DeletePending && !s.Protected && s.OnlineID <= 0 &&
                        s.Beatmaps.All(b => (b.Metadata.Tags == tags || b.Metadata.Tags == legacyTags) && b.Metadata.Source == "MusicXML" && b.Ruleset.ShortName == "piano"))
                    .DistinctBy(s => s.ID).ToList();
                string[]? hashes = null;
                if (!edition.IsPack)
                    previousCharts.Value.TryGetValue((edition.Title, edition.Artist, edition.Difficulty, edition.Columns), out hashes);
                var obsolete = siblings.SelectMany(s => s.Beatmaps)
                    .Where(b => (b.DifficultyName == edition.Difficulty && b.Difficulty.CircleSize == edition.Columns) ||
                                hashes?.Contains(b.MD5Hash, StringComparer.OrdinalIgnoreCase) == true).ToArray();
                var retained = siblings.SelectMany(s => s.Beatmaps).Except(obsolete).ToArray();
                var removedFiles = obsolete.SelectMany(b => new[] { b.Path, b.Metadata.AudioFile, b.Metadata.BackgroundFile })
                    .Except(retained.SelectMany(b => new[] { b.Path, b.Metadata.AudioFile, b.Metadata.BackgroundFile })).ToHashSet();
                // A pack manifest describes the complete set, including removed or replaced songs.
                var files = edition.IsPack ? [] : siblings.SelectMany(s => s.Files.Where(f => !removedFiles.Contains(f.Filename))
                    .Select(f => (f.Filename, Path: f.File.GetStoragePath()))).ToArray();
                // Only replace exact, unmodified singleton charts from the older distributed packs.
                if (hashes != null)
                {
                    foreach (var hash in hashes)
                    {
                        var originals = charts.Where(b => b.MD5Hash == hash).AsEnumerable().Select(b => b.BeatmapSet!)
                            .Where(s => !s.DeletePending && !s.Protected && s.OnlineID <= 0 && s.Beatmaps.Count == 1 &&
                                s.Beatmaps[0].Ruleset.ShortName == "piano" && s.Beatmaps[0].Metadata.Source == "MusicXML");
                        siblings.AddRange(originals);
                    }
                }
                return (Sets: siblings.DistinctBy(s => s.ID).Select(s => s.Detach()).ToArray(), Files: files);
            });

            var fileStore = storage.GetStorageForDirectory("files");
            foreach (var file in matches.Files)
            {
                string destination = Path.GetFullPath(Path.Combine(song.Directory, file.Filename));
                if (!destination.StartsWith(song.Directory + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new InvalidDataException("Unexpected path in imported piano set.");
                if (File.Exists(destination)) continue;
                using var source = fileStore.GetStream(file.Path) ?? throw new FileNotFoundException("A stored piano difficulty or asset is missing.", file.Filename);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                using var target = File.Create(destination);
                source.CopyTo(target);
            }

            var task = new ImportTask(song.Directory);
            if (matches.Sets.Length == 0)
                return (await importer.Import(new ProgressNotification(), [task]).ConfigureAwait(false)).SingleOrDefault();

            Live<BeatmapSetInfo>? updated = null;
            foreach (var old in matches.Sets)
            {
                updated = await importer.ImportAsUpdate(new ProgressNotification(), new ImportTask(song.Directory), old).ConfigureAwait(false);
                if (updated == null) throw new InvalidDataException("Could not update the existing piano set.");
            }
            return updated;
        }
        finally
        {
            importLock.Release();
        }
    }
}
