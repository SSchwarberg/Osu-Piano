using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace osu.Game.Rulesets.Piano;

internal sealed class PianoSong : IDisposable
{
    public string Directory { get; } = System.IO.Directory.CreateTempSubdirectory("osu-piano-").FullName;
    internal string? PackTitle { get; private init; }
    private const string packManifest = "song-pack.txt";
    public int Count { get; private set; }

    internal static bool IsChartFile(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".bmson" or ".mid" or ".midi" or ".musicxml" or ".mxl" => true,
        ".xml" => MusicXmlSong.IsScoreXml(path),
        _ => false
    };

    // Keep the difficulties of one song together when a user selects a format or example-pack folder.
    internal static string[] FindSongFolders(string root)
    {
        var found = new List<string>();
        var children = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden, IgnoreInaccessible = true };
        collect(Path.GetFullPath(root), 0);
        return found.ToArray();

        void collect(string path, int depth)
        {
            if (File.Exists(Path.Combine(path, packManifest)) || System.IO.Directory.EnumerateFiles(path, "*", children).Any(IsChartFile))
            {
                found.Add(path);
                return;
            }
            if (depth == 2) return;
            foreach (string child in System.IO.Directory.EnumerateDirectories(path, "*", children).Order(StringComparer.Ordinal))
                collect(child, depth + 1);
        }
    }

    internal static IEnumerable<string[]> ImportGroups(string folder)
    {
        if (File.Exists(Path.Combine(folder, packManifest)))
        {
            var children = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden };
            var scores = System.IO.Directory.EnumerateDirectories(folder, "*", children)
                .SelectMany(dir => System.IO.Directory.EnumerateFiles(dir, "*.musicxml", children))
                .Order(StringComparer.Ordinal).ToArray();
            if (scores.Length > 0) yield return scores;
            yield break;
        }
        var charts = System.IO.Directory.GetFiles(folder).Where(IsChartFile).Order(StringComparer.Ordinal)
            .ToLookup(path => Path.GetExtension(path).ToLowerInvariant() is ".xml" or ".mxl" or ".musicxml");
        foreach (var score in charts[true]) yield return [score];
        if (charts[false].Any()) yield return charts[false].ToArray();
    }

    public static PianoSong Prepare(string folder) => PrepareFiles(folder, File.Exists(Path.Combine(folder, packManifest))
        ? ImportGroups(folder).Single() : System.IO.Directory.GetFiles(folder).Order(StringComparer.Ordinal));

    internal static PianoSong PrepareFiles(string folder, IEnumerable<string> charts, bool allowEmpty = false)
    {
        string manifest = Path.Combine(folder, packManifest);
        string? packTitle = File.Exists(manifest) ? File.ReadAllText(manifest).Trim() : null;
        if (packTitle != null && (packTitle.Length is 0 or > 100 || packTitle.Any(char.IsControl)))
            throw new InvalidDataException("Invalid song pack title.");
        var song = new PianoSong { PackTitle = packTitle };
        try
        {
            var files = System.IO.Directory.GetFiles(folder).Order(StringComparer.Ordinal).ToArray();
            string? background = files.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).Equals("background", StringComparison.OrdinalIgnoreCase)
                && Path.GetExtension(p).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png");
            var parent = new DirectoryInfo(folder).Parent;
            if (background == null && parent != null && MusicXmlSong.KeyboardSizes.Any(size => parent.Name == $"{size}-Keys"))
            {
                string shared = Path.Combine(parent.FullName, "background.jpg");
                if (File.Exists(shared)) background = shared;
            }
            if (background != null)
            {
                song.background = "bg-" + FileHash(background) + Path.GetExtension(background).ToLowerInvariant();
                File.Copy(background, Path.Combine(song.Directory, song.background));
            }
            else
            {
                song.background = "piano-background.jpg";
                using var image = typeof(PianoSong).Assembly.GetManifestResourceStream("osu.Game.Rulesets.Piano.Resources.Import.piano-background.jpg")
                                  ?? throw new InvalidDataException("Missing default piano artwork.");
                using var destination = File.Create(Path.Combine(song.Directory, song.background));
                image.CopyTo(destination);
            }
            foreach (string path in charts)
            {
                switch (Path.GetExtension(path).ToLowerInvariant())
                {
                    case ".musicxml":
                    case ".mxl":
                    case ".xml" when MusicXmlSong.IsScoreXml(path):
                        MusicXmlSong.Write(path, song);
                        break;
                    case ".bmson":
                        BmsonSong.Write(path, song);
                        break;
                    case ".midi":
                    case ".mid":
                        ProKeysSong.Write(path, files, song);
                        break;
                }
            }
            if (song.Count == 0 && !allowEmpty)
                throw new InvalidDataException("No playable 24K/48K bmson, Rock Band 3 Pro Keys or MusicXML charts in this folder.");
            return song;
        }
        catch
        {
            song.Dispose();
            throw;
        }
    }

    private string? background;
    internal MusicXmlEdition? Edition { get; set; }

    internal static string FileHash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public void WriteChart(string audio, string title, string artist, string creator, string difficulty,
                           string source, string tags, int columns, IEnumerable<(double Time, double Beat)> timing,
                           IEnumerable<(int Lane, double Start, double End)> notes, PianoBackingNote[]? backing = null)
    {
        string filename = source == "MusicXML" && Edition != null ? Edition.ChartFilename : $"chart-{Count}.osu";
        using var writer = File.CreateText(Path.Combine(Directory, filename));
#if !PIANO_STANDALONE
        if (backing is not { Length: > 0 })
        {
            writer.WriteLine("osu file format v14");
            writer.WriteLine($"\n[General]\nAudioFilename:{audio}\nMode:piano");
        }
        else
#endif
        {
            writer.WriteLine($"{PianoFileDecoder.Header}{columns}");
            writer.WriteLine($"\n[General]\nAudioFilename:{audio}");
            if (backing != null)
                foreach (var note in backing) writer.WriteLine(note);
        }
        writer.WriteLine($"\n[Metadata]\nTitle:{clean(title)}\nArtist:{clean(artist)}\nCreator:{clean(creator)}\nVersion:{clean(difficulty)}");
        writer.WriteLine($"Source:{source}\nTags:{tags}");
        writer.WriteLine($"\n[Difficulty]\nCircleSize:{columns}\nOverallDifficulty:5\nHPDrainRate:5\nSliderMultiplier:1.4\nSliderTickRate:1");
        if (background != null)
            writer.WriteLine($"\n[Events]\n0,0,\"{background}\",0,0");
        writer.WriteLine("\n[TimingPoints]");
        foreach (var (time, beat) in timing)
            writer.WriteLine(FormattableString.Invariant($"{time:R},{beat:R},4,1,0,0,1,0"));
        writer.WriteLine("\n[HitObjects]");
        foreach (var (lane, start, end) in notes)
        {
            int x = (2 * lane - 1) * 256 / columns;
            int startMs = checked((int)Math.Round(start));
            string hit = start == end ? "1,0" : $"128,0,{Math.Max(startMs + 1, checked((int)Math.Round(end)))}:0:0:0:0:";
            writer.WriteLine(FormattableString.Invariant($"{x},192,{startMs},{hit}"));
        }
        Count++;
    }

    private static string clean(string value) => value.Replace('\r', ' ').Replace('\n', ' ').Trim();

    public void Dispose() => System.IO.Directory.Delete(Directory, true);
}
