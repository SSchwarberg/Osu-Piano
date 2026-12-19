using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using ManagedBass;
using System.Xml;
using System.Xml.Linq;

namespace osu.Game.Rulesets.Piano;

internal static class MusicXmlSong
{
    private sealed record Note(int Pitch, decimal Start, decimal End, bool Tenuto);

    private static XElement readXml(Stream stream)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 16_000_000
        });
        return XElement.Load(reader);
    }

    private static XElement readScore(string path)
    {
        using var file = File.OpenRead(path);
        if (!Path.GetExtension(path).Equals(".mxl", StringComparison.OrdinalIgnoreCase)) return readXml(file);
        using var archive = new ZipArchive(file);
        using var manifest = archive.GetEntry("META-INF/container.xml")?.Open()
                             ?? throw new InvalidDataException("The MXL score manifest is missing.");
        var rootfile = readXml(manifest).Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile");
        using var score = archive.GetEntry((string?)rootfile?.Attribute("full-path") ?? "")?.Open()
                          ?? throw new InvalidDataException("The MXL archive does not contain its declared score.");
        return readXml(score);
    }

    internal static bool IsScoreXml(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 16_000_000 });
            reader.MoveToContent();
            return reader.LocalName is "score-partwise" or "score-timewise";
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) { return false; }
    }

    public static void Write(string path, PianoSong song)
    {
        var score = readScore(path);
        var ns = score.Name.Namespace;
        bool timewise = score.Name.LocalName == "score-timewise";
        if (!timewise && score.Name.LocalName != "score-partwise") throw new InvalidDataException("Expected a MusicXML score.");
        if (score.Descendants(ns + "repeat").Any() || score.Descendants(ns + "sound").Any(s => s.Attribute("dacapo") != null || s.Attribute("dalsegno") != null))
            throw new InvalidDataException("Expand repeats and jumps in the score before importing it.");

        var parts = score.Element(ns + "part-list")?.Elements(ns + "score-part").ToArray() ?? [];
        var piano = parts.Where(p => p.Descendants().Any(e => e.Name.LocalName is "part-name" or "instrument-name" or "instrument-sound" &&
                                                (e.Value.Contains("piano", StringComparison.OrdinalIgnoreCase) || e.Value.Contains("klavier", StringComparison.OrdinalIgnoreCase)))
                                      || p.Descendants(ns + "midi-program").Any(e => (int)e is >= 1 and <= 8)).ToArray();
        if (piano.Length == 0 && parts.Length == 1) piano = parts;
        if (piano.Length == 0) return;

        var backing = new List<Note>();
        string? backingId = score.Descendants(ns + "miscellaneous-field")
            .FirstOrDefault(e => (string?)e.Attribute("name") == "osu-piano-accompaniment")?.Value.Trim();
        if (backingId != null && !parts.Any(p => (string?)p.Attribute("id") == backingId))
            throw new InvalidDataException("The accompaniment part was not found.");

        var notes = new List<Note>();
        var tempos = new SortedDictionary<decimal, double> { [0] = 120 };
        foreach (var part in parts)
        {
            var id = (string?)part.Attribute("id");
            var measures = timewise
                ? score.Elements(ns + "measure").Select(m => m.Elements(ns + "part").Single(p => (string?)p.Attribute("id") == id))
                : score.Elements(ns + "part").Single(p => (string?)p.Attribute("id") == id).Elements(ns + "measure");
            readPart(measures, ns, backingId != null && id == backingId ? backing : piano.Contains(part) ? notes : null, tempos);
        }
        if (notes.Count == 0) return;

        int columns = keyboardSize(score, path);
        int firstPitch = PianoProfile.FirstMidiPitch(columns);
        if (notes.Concat(backing).Any(n => n.Pitch < firstPitch || n.Pitch >= firstPitch + columns))
            throw new InvalidDataException($"The score contains notes outside the declared {columns}-key range.");

        var beats = tempos.Keys.ToArray();
        var lengths = tempos.Values.Select(bpm => 60000 / bpm).ToArray();
        var times = new double[beats.Length];
        for (int i = 1; i < beats.Length; i++) times[i] = times[i - 1] + (double)(beats[i] - beats[i - 1]) * lengths[i - 1];
        double time(decimal beat)
        {
            int i = Array.BinarySearch(beats, beat);
            if (i < 0) i = ~i - 1;
            return times[i] + (double)(beat - beats[i]) * lengths[i];
        }

        // A physical key can only hold one sounding note. Merge unisons and end an
        // overlapping voice at the next attack on that key.
        var playable = new List<Note>();
        foreach (var lane in notes.GroupBy(n => n.Pitch))
        {
            var attacks = lane.GroupBy(n => n.Start).Select(g => g.MaxBy(n => n.End)!).OrderBy(n => n.Start).ToArray();
            for (int i = 0; i < attacks.Length; i++)
            {
                var n = attacks[i];
                playable.Add(i + 1 == attacks.Length ? n : n with { End = Math.Min(n.End, attacks[i + 1].Start) });
            }
        }
        var played = playable.OrderBy(n => n.Start)
            .Select(n => (n.Pitch, Start: time(n.Start), End: time(n.End), Beats: n.End - n.Start, n.Tenuto)).ToArray();
        var chart = new List<(int Lane, double Start, double End)>(played.Length);
        foreach (var lane in played.GroupBy(n => n.Pitch))
        {
            double nextStart = double.PositiveInfinity;
            foreach (var note in lane.Reverse())
            {
                // A release and a new press in the same replay frame collapse into one held key.
                double end = Math.Min(note.End, nextStart - 65);
                // Tenuto requests the written length even on a short beat.
                bool tap = end - note.Start < 180 || (!note.Tenuto && note.Beats <= 1 && end - note.Start <= 650);
                chart.Add((note.Pitch - firstPitch + 1, note.Start, tap ? note.Start : end));
                nextStart = note.Start;
            }
        }

        string audio = $"score-{song.Count}.wav";
        string tone = KeyboardTone.FromScore(score.Descendants(ns + "miscellaneous-field")
            .FirstOrDefault(e => (string?)e.Attribute("name") == "osu-piano-tone")?.Value);
        // Preview the playable arrangement with the same tap, hold and release
        // lengths and reference strike as keyboard autoplay.
        var preview = chart.GroupBy(n => n.Lane).SelectMany(lane =>
        {
            var ordered = lane.OrderBy(n => n.Start).ToArray();
            return ordered.Select((n, i) =>
            {
                double start = Math.Round(n.Start);
                double next = i + 1 == ordered.Length ? double.PositiveInfinity : Math.Round(ordered[i + 1].Start);
                double duration = n.End > n.Start ? Math.Max(1, Math.Round(n.End) - start) : 0;
                return (Pitch: firstPitch + n.Lane - 1, Start: start, End: PianoModAutoplay.ReleaseTime(start, duration, next));
            });
        }).ToArray();
        // The preview contains both parts. Only the player's part becomes hit objects.
        var accompaniment = backing.OrderBy(n => n.Start).Select(n =>
        {
            int start = checked((int)Math.Round(time(n.Start)));
            return new PianoBackingNote(n.Pitch, start, Math.Max(start + 1, checked((int)Math.Round(time(n.End)))));
        }).ToArray();
        render(Path.Combine(song.Directory, audio), preview, tone, accompaniment);
        string basename = Path.GetFileNameWithoutExtension(path);
        string title = (string?)score.Element(ns + "work")?.Element(ns + "work-title") ?? (string?)score.Element(ns + "movement-title") ?? basename;
        string artist = score.Descendants(ns + "creator").FirstOrDefault(e => (string?)e.Attribute("type") == "composer")?.Value ?? "Unknown";
        string difficulty = score.Descendants(ns + "miscellaneous-field")
            .FirstOrDefault(e => (string?)e.Attribute("name") == "osu-piano-difficulty")?.Value.Trim() ?? basename;
        string rendered = Path.Combine(song.Directory, audio);
        audio = $"audio-{(tone.Length == 0 ? "" : tone + "-")}{PianoSong.FileHash(rendered)}.wav";
        string destination = Path.Combine(song.Directory, audio);
        if (File.Exists(destination)) File.Delete(rendered);
        else File.Move(rendered, destination);
        string creator = score.Descendants(ns + "creator").FirstOrDefault(e => (string?)e.Attribute("type") == "arranger")?.Value ?? artist;
        if (song.PackTitle != null)
        {
            difficulty = difficulty == basename ? title : $"{difficulty} · {title}";
            title = song.PackTitle;
            artist = "Various Artists";
        }
        song.Edition = new MusicXmlEdition(title, artist, difficulty, columns, PianoSong.FileHash(path), song.PackTitle != null);
        song.WriteChart(audio, title, artist, creator, difficulty, "MusicXML", song.Edition.Tags, columns,
            times.Zip(lengths), chart.OrderBy(n => n.Start), accompaniment);
    }

    private static int keyboardSize(XElement score, string path)
    {
        var ns = score.Name.Namespace;
        string? declared = (string?)score.Element(ns + "identification")?.Element(ns + "miscellaneous")?
            .Elements(ns + "miscellaneous-field").FirstOrDefault(e => (string?)e.Attribute("name") == "osu-piano-keys");
        if (declared != null)
        {
            if (int.TryParse(declared, out int size) && KeyboardSizes.Contains(size)) return size;
            throw new InvalidDataException($"Unsupported osu-piano-keys value: {declared}.");
        }

        // Older repertoire packs identify the intended instrument only by the size folder.
        var folder = new FileInfo(path).Directory;
        foreach (int size in KeyboardSizes)
        {
            string name = $"{size}-Tasten";
            string english = $"{size}-Keys";
            if (folder?.Name == name || folder?.Parent?.Name == name || folder?.Name == english || folder?.Parent?.Name == english) return size;
        }
        return 88;
    }

    internal static readonly int[] KeyboardSizes = [25, 32, 37, 49, 61, 73, 76, 88];

    private static void readPart(IEnumerable<XElement> measures, XNamespace ns, List<Note>? notes, SortedDictionary<decimal, double> tempos)
    {
        decimal measureStart = 0, divisions = 1;
        var ties = new Dictionary<(int Pitch, string Voice), int>();
        foreach (var measure in measures)
        {
            decimal cursor = measureStart, lastStart = cursor, end = cursor;
            foreach (var item in measure.Elements())
            {
                switch (item.Name.LocalName)
                {
                    case "attributes":
                        divisions = (decimal?)item.Element(ns + "divisions") ?? divisions;
                        if (divisions <= 0) throw new InvalidDataException("Invalid MusicXML divisions.");
                        if (notes != null && item.Element(ns + "transpose") != null) throw new InvalidDataException("Export the piano part in concert pitch.");
                        break;
                    case "direction":
                    case "sound":
                        var sound = item.Name.LocalName == "sound" ? item : item.Element(ns + "sound");
                        var marking = item.Descendants(ns + "metronome").FirstOrDefault();
                        double? tempo = (double?)sound?.Attribute("tempo") ?? metronomeTempo(marking, ns);
                        if (tempo is double bpm)
                        {
                            decimal offset = (decimal?)(sound?.Element(ns + "offset") ?? item.Element(ns + "offset")) ?? 0;
                            if (!(bpm > 0 && double.IsFinite(bpm)) || cursor + offset / divisions < 0) throw new InvalidDataException("Invalid MusicXML tempo.");
                            tempos[cursor + offset / divisions] = bpm;
                        }
                        break;
                    case "backup":
                    case "forward":
                    case "note":
                        if (item.Element(ns + "grace") != null) break;
                        decimal duration = (decimal)item.Element(ns + "duration")! / divisions;
                        if (duration <= 0) throw new InvalidDataException("Invalid MusicXML duration.");
                        bool chord = item.Element(ns + "chord") != null;
                        decimal start = chord ? lastStart : cursor;
                        if (!chord) cursor += item.Name.LocalName == "backup" ? -duration : duration;
                        if (cursor < measureStart - 0.0000001m) throw new InvalidDataException("A voice starts before its measure.");
                        end = Math.Max(end, cursor);
                        if (item.Name.LocalName != "note") break;
                        lastStart = start;
                        end = Math.Max(end, start + duration);
                        if (notes == null || item.Element(ns + "pitch") is not { } pitch) break;
                        int step = ((string?)pitch.Element(ns + "step")) switch
                        {
                            "C" => 0, "D" => 2, "E" => 4, "F" => 5, "G" => 7, "A" => 9, "B" => 11,
                            _ => throw new InvalidDataException("Invalid MusicXML pitch.")
                        };
                        decimal midi = 12 * (1 + (int)pitch.Element(ns + "octave")!) + step + ((decimal?)pitch.Element(ns + "alter") ?? 0);
                        if (midi is < 21 or > 108 || midi != decimal.Truncate(midi)) throw new InvalidDataException("Piano notes must fall on keys A0–C8.");
                        var key = ((int)midi, (string?)item.Element(ns + "voice") ?? "1");
                        var types = item.Elements(ns + "tie").Select(t => (string?)t.Attribute("type")).ToArray();
                        bool tenuto = item.Descendants(ns + "articulations").Elements(ns + "tenuto").Any();
                        int index = notes.Count;
                        if (types.Contains("stop"))
                        {
                            if (!ties.Remove(key, out index) || Math.Abs(notes[index].End - start) > 0.0000001m) throw new InvalidDataException("Unmatched MusicXML tie.");
                            notes[index] = notes[index] with { End = start + duration, Tenuto = notes[index].Tenuto || tenuto };
                        }
                        else
                        {
                            notes.Add(new Note((int)midi, start, start + duration, tenuto));
                        }
                        if (types.Contains("start")) ties.Add(key, index);
                        break;
                }
            }
            measureStart = end;
        }
        if (ties.Count != 0) throw new InvalidDataException("Unclosed MusicXML tie.");
    }

    private static double? metronomeTempo(XElement? marking, XNamespace ns)
    {
        if (!double.TryParse((string?)marking?.Element(ns + "per-minute"), System.Globalization.CultureInfo.InvariantCulture, out double bpm)) return null;
        double length = (string?)marking?.Element(ns + "beat-unit") switch
        {
            "whole" => 4, "half" => 2, "quarter" => 1, "eighth" => 0.5, "16th" => 0.25, "32nd" => 0.125, _ => 0
        };
        return length == 0 ? null : bpm * length * (2 - Math.Pow(0.5, marking!.Elements(ns + "beat-unit-dot").Count()));
    }

    // The bundled acoustic piano samples are mono PCM at 32 kHz after Vorbis decoding.
    private const int sampleRate = 32000;

    private static short[] readPianoSample(int pitch, int velocity, int frames, string tone)
    {
        string layer = tone.Length > 0 ? tone + "." : velocity <= 60 ? "soft." : velocity > 90 ? "bright." : "";
        string resource = $"osu.Game.Rulesets.Piano.Resources.Samples.Piano.{layer}key{pitch}.ogg";
        using var source = typeof(MusicXmlSong).Assembly.GetManifestResourceStream(resource)
                           ?? throw new InvalidDataException($"Missing preview sample for MIDI note {pitch}.");
        using var encoded = new MemoryStream();
        source.CopyTo(encoded);
        var pin = GCHandle.Alloc(encoded.GetBuffer(), GCHandleType.Pinned);
        int handle = 0;
        try
        {
            handle = Bass.CreateStream(pin.AddrOfPinnedObject(), 0, encoded.Length, BassFlags.Decode);
            if (handle == 0) throw new InvalidDataException($"Cannot decode piano sample ({Bass.LastError}).");
            int length = (int)Math.Min(frames, Bass.ChannelGetLength(handle) / sizeof(short));
            if (length <= 0) throw new InvalidDataException("Empty piano sample.");
            var pcm = new short[length];
            int bytes = Bass.ChannelGetData(handle, pcm, length * sizeof(short));
            if (bytes != length * sizeof(short)) throw new InvalidDataException("Incomplete piano sample.");
            return pcm;
        }
        finally
        {
            if (handle != 0) Bass.StreamFree(handle);
            pin.Free();
        }
    }

    private static void render(string path, (int Pitch, double Start, double End)[] melody, string tone, PianoBackingNote[] backing)
    {
        var notes = melody.Select(n => (n.Pitch, n.Start, n.End, Gain: 1d))
                          .Concat(backing.Select(n => (n.Pitch, Start: (double)n.Start, End: (double)n.End, Gain: MusicXmlKeyboard.BackingGain))).ToArray();
        const int rate = sampleRate;
        const int release = rate * 130 / 1000;
        double end = notes.Max(n => n.End);
        if (!double.IsFinite(end) || end > 30 * 60 * 1000) throw new InvalidDataException("The score exceeds 30 minutes.");
        if (!Bass.Init(0) && Bass.LastError != Errors.Already)
            throw new InvalidDataException($"Could not initialise piano preview decoding ({Bass.LastError}).");
        var samples = new float[(int)Math.Ceiling(end * rate / 1000) + release];
        foreach (var group in notes.GroupBy(n => n.Pitch))
        {
            int needed = (int)Math.Ceiling(group.Max(n => n.End - n.Start) * rate / 1000) + release + 1;
            var piano = readPianoSample(group.Key, MusicXmlKeyboard.ReferenceVelocity, needed, tone);
            foreach (var note in group)
            {
                int start = (int)(note.Start * rate / 1000);
                int held = (int)(note.End * rate / 1000) - start;
                int count = Math.Min(held + release, piano.Length);
                for (int i = 0; i < count; i++)
                {
                    double damper = i < held ? 1 : 1 - (i - held) / (double)release;
                    samples[start + i] += (float)(piano[i] * damper * damper * note.Gain);
                }
            }
        }
        double gain = 30000 / Math.Max(1, samples.Max(s => Math.Abs(s)));
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8); writer.Write(36 + samples.Length * 2); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(rate);
        writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(samples.Length * 2);
        foreach (float sample in samples) writer.Write((short)(gain * sample));
    }
}
