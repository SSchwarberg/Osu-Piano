using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Platform;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Extensions;
using osu.Game.Overlays.Notifications;
using Realms;

namespace osu.Game.Rulesets.Piano;

internal sealed class PianoImport(IModelImporter<BeatmapSetInfo> importer, RealmAccess realm, Storage storage,
                                  Action<Live<BeatmapSetInfo>> imported)
{
    private static readonly SemaphoreSlim importGate = new(1);

    internal static void NotifyImported(BeatmapManager beatmaps, OsuGame game, Live<BeatmapSetInfo> set)
    {
        beatmaps.PostNotification?.Invoke(new ProgressCompletionNotification
        {
            Text = $"Imported {set.GetDisplayString()}! Click to view.",
            Activated = () => { game.PresentBeatmap(set.Value); return true; }
        });
    }

    public static bool IsZip(string path) => Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase);

    internal static async Task<string> Run(string path, IModelImporter<BeatmapSetInfo> importer, RealmAccess realm, Storage storage,
                                           Action<Live<BeatmapSetInfo>> imported, string? downloadHash = null)
    {
        await importGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var session = new PianoImport(importer, realm, storage, imported);
            return await Task.Run(() => session.run(path, downloadHash)).ConfigureAwait(false);
        }
        finally
        {
            importGate.Release();
        }
    }

    private DirectoryInfo? temp;
    private int count;
    private long remaining = 4L * 1024 * 1024 * 1024;
    private readonly List<string> failures = new();
    private readonly HashSet<string> seen = new();
    private readonly HashSet<(string Title, string Scores)> packagedSources = new();

    private static string sourceFingerprint(IEnumerable<string> paths) =>
        string.Join("/", paths.Select(PianoSong.FileHash).Order(StringComparer.Ordinal));

    private async Task<string> run(string path, string? downloadHash)
    {
        try
        {
            if (File.Exists(path) && (IsZip(path) || Path.GetExtension(path).Equals(".osz", StringComparison.OrdinalIgnoreCase)))
            {
                temp = Directory.CreateTempSubdirectory("piano-zip-");
                string root = temp.CreateSubdirectory("contents").FullName;
                if (downloadHash != null)
                {
                    PianoDownload.Extract(path, root, downloadHash);
                    await importSet(root, Directory.GetFiles(root).Where(isChartPath).ToArray()).ConfigureAwait(false);
                }
                else
                {
                    extract(path, root);
                    await visit(root).ConfigureAwait(false);
                }
            }
            else
            {
                foreach (string folder in PianoSong.FindSongFolders(path))
                    await importFolder(folder).ConfigureAwait(false);
            }
            string summary = count == 0 ? $"No suitable piano songs found in {Path.GetFileName(path)}." : $"Imported {count} chart(s).";
            return failures.Count == 0 ? summary : $"{summary} {failures[0]}" + (failures.Count == 1 ? "" : $" (+{failures.Count - 1} more skipped)");
        }
        finally
        {
            temp?.Delete(true);
        }
    }

    private void extract(string file, string destination)
    {
        using var archive = ZipFile.OpenRead(file);
        if (!archive.Entries.Any(e => Path.GetExtension(e.Name).ToLowerInvariant() is ".osu" or ".osz" or ".xml" or ".mxl" or ".musicxml" or ".mid" or ".midi" or ".bmson"))
            return;
        foreach (var entry in archive.Entries)
        {
            remaining -= entry.Length;
            if (remaining < 0) throw new InvalidDataException("This ZIP exceeds the 4 GiB expanded import limit.");
        }
        archive.ExtractToDirectory(destination);
    }

    private async Task visit(string folder)
    {
        var files = Directory.GetFiles(folder);
        var native = files.Where(isChartPath).ToArray();
        if (native.Length > 0 && native.All(isPianoChart))
        {
            await attempt(folder, () => importSet(folder, native)).ConfigureAwait(false);
            return; // A compiled set may also contain editable copies under Sources/.
        }
        if (File.Exists(Path.Combine(folder, "song-pack.txt")))
        {
            await importFolder(folder).ConfigureAwait(false);
            return;
        }
        if (files.Any(PianoSong.IsChartFile)) await importFolder(folder).ConfigureAwait(false);
        foreach (string file in files.Where(f => Path.GetExtension(f).Equals(".osz", StringComparison.OrdinalIgnoreCase)))
            await attempt(file, async () =>
            {
                var nested = temp!.CreateSubdirectory(Guid.NewGuid().ToString("N"));
                try
                {
                    extract(file, nested.FullName);
                    var charts = Directory.GetFiles(nested.FullName).Where(isChartPath).ToArray();
                    if (charts.Length == 0 || !charts.All(isPianoChart)) return;
                    await importSet(nested.FullName, charts).ConfigureAwait(false);
                    var sources = Path.Combine(nested.FullName, "Sources");
                    if (Directory.Exists(sources))
                    {
                        var scores = Directory.GetFiles(sources, "*.musicxml");
                        if (scores.Length == charts.Length)
                        {
                            using var reader = File.OpenText(charts[0]);
                            var title = fields(reader, "[Metadata]").GetValueOrDefault("Title", "");
                            packagedSources.Add((title, sourceFingerprint(scores)));
                        }
                    }
                }
                finally { nested.Delete(true); }
            }).ConfigureAwait(false);
        foreach (string dir in Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal))
            await visit(dir).ConfigureAwait(false);
    }

    private async Task importFolder(string folder)
    {
        foreach (var group in PianoSong.ImportGroups(folder))
            await attempt(folder, async () =>
            {
                string manifest = Path.Combine(folder, "song-pack.txt");
                if (packagedSources.Count > 0 && File.Exists(manifest) &&
                    packagedSources.Contains((File.ReadAllText(manifest).Trim(), sourceFingerprint(group)))) return;
                using var song = PianoSong.PrepareFiles(folder, group, allowEmpty: true);
                if (song.Count == 0) return;
                await importSet(song.Directory, Directory.GetFiles(song.Directory, "*.osu"), song).ConfigureAwait(false);
            }).ConfigureAwait(false);
    }

    private async Task importSet(string directory, string[] charts, PianoSong? song = null)
    {
        // The release ZIP includes both the ready-to-play sets and their editable scores.
        string fingerprint = string.Join("/", charts.Select(PianoSong.FileHash).Order(StringComparer.Ordinal));
        if (seen.Contains(fingerprint)) return;
        var set = song?.Edition != null
            ? await MusicXmlLibrary.Import(song, importer, realm, storage).ConfigureAwait(false)
            : await importRevision(directory, charts, importer, realm).ConfigureAwait(false);
        if (set == null) throw new InvalidDataException("lazer could not import the prepared beatmap.");
#if PIANO_STANDALONE
        if (set.PerformRead(s => s.Beatmaps.Any(b => b.Ruleset.ShortName != "piano")))
            set.PerformWrite(s =>
            {
                var piano = s.Realm!.Find<RulesetInfo>("piano") ?? throw new InvalidOperationException("osu!piano is unavailable.");
                foreach (var b in s.Beatmaps) b.Ruleset = piano;
            });
#endif
        seen.Add(fingerprint);
        count += charts.Length;
        imported(set);
    }

    private async Task attempt(string item, Func<Task> action)
    {
        try { await action().ConfigureAwait(false); }
        catch (Exception ex) { failures.Add($"{Path.GetFileName(item)} — {PianoFolderDrop.DescribeFailure(ex)}"); }
    }

    private static bool isChartPath(string path) => Path.GetExtension(path).Equals(".osu", StringComparison.OrdinalIgnoreCase);

    internal static bool IsPianoEntry(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open());
        return isPianoChart(reader);
    }

    private static bool isPianoChart(string path)
    {
        using var reader = File.OpenText(path);
        return isPianoChart(reader);
    }

    private static bool isPianoChart(StreamReader reader)
    {
        string? header = reader.ReadLine();
        if (header?.StartsWith(PianoFileDecoder.Header, StringComparison.Ordinal) == true) return true;
        if (header?.StartsWith("osu file format v", StringComparison.Ordinal) != true) return false;
        return fields(reader, "[General]").GetValueOrDefault("Mode") == "piano";
    }

    private static Dictionary<string, string> fields(StreamReader reader, string section)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool reading = false;
        while (reader.ReadLine() is { } raw)
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                if (reading) break;
                reading = line == section;
            }
            else if (reading)
            {
                int split = line.IndexOf(':');
                if (split > 0) result[line[..split].Trim()] = line[(split + 1)..].Trim();
            }
        }
        return result;
    }

    private static bool sameFiles(string directory, Dictionary<string, string> existing)
    {
        var files = Directory.GetFiles(directory, "*", SearchOption.AllDirectories);
        if (files.Length != existing.Count) return false;
        return files.All(path => existing.TryGetValue(Path.GetRelativePath(directory, path).Replace(Path.DirectorySeparatorChar, '/'), out string? hash)
                                 && string.Equals(hash, PianoSong.FileHash(path), StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<Live<BeatmapSetInfo>?> importRevision(string directory, string[] charts, IModelImporter<BeatmapSetInfo> importer, RealmAccess realm)
    {
        var incoming = charts.Select(path =>
        {
            using var reader = File.OpenText(path);
            var metadata = fields(reader, "[Metadata]");
            return (Source: metadata.GetValueOrDefault("Source", ""), Artist: metadata.GetValueOrDefault("Artist", ""),
                    Title: metadata.GetValueOrDefault("Title", ""), Difficulty: metadata.GetValueOrDefault("Version", ""));
        }).ToArray();
        var works = incoming.Select(chart => (chart.Source, chart.Artist, chart.Title)).ToHashSet();
        // A public ranked download contains one difficulty, even when its title belongs to a larger pack.
        bool singleRankedDownload = charts.Length == 1 && Path.GetFileName(charts[0]) == "ranked.osu";
        var first = works.First();
        string? previousTitle = !singleRankedDownload && works.Count == 1 && first.Source == "MusicXML" && first.Artist == "Various Artists"
            ? MusicXmlEdition.PreviousPackTitle(first.Title) : null;
        var chartNames = charts.Select(Path.GetFileName).ToHashSet();
        var matches = realm.Run(r =>
        {
            r.Refresh();
            return r.All<BeatmapInfo>().Filter("(Metadata.Title == $0 OR Metadata.Title == $1) AND Metadata.Artist == $2", first.Title, previousTitle ?? first.Title, first.Artist)
                .AsEnumerable().Select(b => b.BeatmapSet!).DistinctBy(s => s.ID)
                .Where(s => !s.DeletePending && !s.Protected && s.OnlineID <= 0)
                .Where(s => !singleRankedDownload || (s.Beatmaps.Count == 1 && s.Beatmaps[0].DifficultyName == incoming[0].Difficulty))
                .Where(s => s.Beatmaps.Count > 0 && s.Beatmaps.All(b => b.Ruleset.ShortName == "piano") &&
                    (works.SetEquals(s.Beatmaps.Select(b => (b.Metadata.Source, b.Metadata.Artist, b.Metadata.Title))) ||
                     (previousTitle != null && s.Beatmaps.All(b => b.Metadata.Title == previousTitle && b.Metadata.Source == first.Source &&
                         b.Metadata.Artist == first.Artist) && chartNames.SetEquals(s.Beatmaps.Select(b => b.Path)))))
                .Select(s => (Set: s.Detach(), Files: s.Files.ToDictionary(f => f.Filename, f => f.File.Hash, StringComparer.Ordinal))).ToArray();
        });
        var notification = new ProgressNotification();
        // ImportAsUpdate runs an online metadata refresh even for a byte-for-byte
        // repeat. Let the normal importer reuse and verify that set locally.
        if (matches.Length == 0 || (matches.Length == 1 && sameFiles(directory, matches[0].Files)))
            return (await importer.Import(notification, [new ImportTask(directory)]).ConfigureAwait(false)).SingleOrDefault();
        Live<BeatmapSetInfo>? set = null;
        foreach (var match in matches)
            set = await importer.ImportAsUpdate(notification, new ImportTask(directory), match.Set).ConfigureAwait(false)
                  ?? throw new InvalidDataException("Could not update the existing piano set.");
        return set;
    }
}
