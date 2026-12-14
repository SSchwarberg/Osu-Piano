using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Commons.Music.Midi;

namespace osu.Game.Rulesets.Piano;

internal static class ProKeysSong
{
    private sealed record Note(int Lane, long Start, long End);

    public static void Write(string midiPath, string[] files, PianoSong song)
    {
        using var stream = File.OpenRead(midiPath);
        var midi = MidiMusic.Read(stream);
        var tempos = new SortedDictionary<long, int> { [0] = 500000 };
        var charts = new Dictionary<string, List<Note>>();
        foreach (var track in midi.Tracks)
        {
            string? difficulty = null;
            foreach (var message in track.Messages)
            {
                var e = message.Event;
                if (e.StatusByte != MidiEvent.Meta || e.MetaType != 3) continue;
                difficulty = Encoding.UTF8.GetString(e.ExtraData, e.ExtraDataOffset, e.ExtraDataLength).TrimEnd('\0') switch
                {
                    "PART REAL_KEYS_E" => "Easy",
                    "PART REAL_KEYS_M" => "Medium",
                    "PART REAL_KEYS_H" => "Hard",
                    "PART REAL_KEYS_X" => "Expert",
                    _ => null
                };
                break;
            }

            long tick = 0;
            var pressed = new Dictionary<(byte Channel, byte Pitch), long>();
            var notes = new List<Note>();
            foreach (var message in track.Messages)
            {
                tick = checked(tick + message.DeltaTime);
                var e = message.Event;
                if (e.StatusByte == MidiEvent.Meta && e.MetaType == 0x51)
                {
                    if (e.ExtraDataLength != 3) throw new InvalidDataException("Invalid MIDI tempo event.");
                    var data = e.ExtraData.AsSpan(e.ExtraDataOffset, 3);
                    int tempo = data[0] << 16 | data[1] << 8 | data[2];
                    if (tempo == 0) throw new InvalidDataException("Invalid MIDI tempo.");
                    tempos[tick] = tempo;
                    continue;
                }
                if (difficulty == null || e.Msb is < 48 or > 72) continue;
                var key = (e.Channel, e.Msb);
                if (e.EventType == MidiEvent.NoteOn && e.Lsb > 0)
                {
                    if (!pressed.TryAdd(key, tick))
                        throw new InvalidDataException($"Overlapping Pro Keys note {e.Msb} in {difficulty}.");
                }
                else if (e.EventType is MidiEvent.NoteOn or MidiEvent.NoteOff && pressed.Remove(key, out long start))
                {
                    // Short authored gems become taps. Retain the full duration of sustains.
                    long end = (tick - start) * 3 > midi.DeltaTimeSpec ? tick : start;
                    notes.Add(new Note(e.Msb - 47, start, end));
                }
            }
            if (difficulty == null) continue;
            if (pressed.Count != 0) throw new InvalidDataException($"Unclosed Pro Keys note in {difficulty}.");
            if (notes.Count > 0 && !charts.TryAdd(difficulty, notes))
                throw new InvalidDataException($"Duplicate Pro Keys track for {difficulty}.");
        }
        if (charts.Count == 0) return;
        if (midi.DeltaTimeSpec <= 0 || midi.Format > 1)
            throw new InvalidDataException("Pro Keys requires a MIDI file with a shared beat-based clock.");

        // Integrate one shared tempo map for all difficulties, including holds crossing tempo changes.
        var ticks = charts.Values.SelectMany(notes => notes).SelectMany(n => new[] { n.Start, n.End }).Concat(tempos.Keys).Distinct().Order();
        var times = new Dictionary<long, double>();
        double ms = 0;
        long previous = 0;
        int microsecondsPerBeat = tempos[0];
        foreach (long tick in ticks)
        {
            ms += (tick - previous) * (double)microsecondsPerBeat / (1000 * midi.DeltaTimeSpec);
            times.Add(tick, ms);
            if (tempos.TryGetValue(tick, out int next)) microsecondsPerBeat = next;
            previous = tick;
        }

        string audio = findAudio(midiPath, files);
        string importedAudio = $"pro-keys-{song.Count}{Path.GetExtension(audio).ToLowerInvariant()}";
        File.Copy(audio, Path.Combine(song.Directory, importedAudio));
        string title = Path.GetFileNameWithoutExtension(midiPath);
        if (title.Equals("notes", StringComparison.OrdinalIgnoreCase))
            title = new DirectoryInfo(Path.GetDirectoryName(midiPath)!).Name;
        var info = songInfo(files);
        foreach (var (difficulty, notes) in charts)
            song.WriteChart(importedAudio, info.GetValueOrDefault("name", title), info.GetValueOrDefault("artist", "Unknown"),
                info.GetValueOrDefault("charter", "Unknown"), $"Pro Keys {difficulty}", "Rock Band 3", "rb3 pro-keys",
                25, tempos.Select(t => (times[t.Key], t.Value / 1000.0)),
                notes.OrderBy(n => n.Start).ThenBy(n => n.Lane).Select(n => (n.Lane, times[n.Start], times[n.End])));
    }

    private static string findAudio(string midiPath, string[] files)
    {
        var candidates = files.Where(p => Path.GetExtension(p).ToLowerInvariant() is ".ogg" or ".mp3" or ".wav" or ".flac")
                              .Where(p => !string.Equals(Path.GetFileNameWithoutExtension(p), "preview", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (candidates.Length == 1) return candidates[0];
        var matched = candidates.Where(p => string.Equals(Path.GetFileNameWithoutExtension(p), Path.GetFileNameWithoutExtension(midiPath), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matched.Length == 1) return matched[0];
        throw new InvalidDataException($"Provide one stereo mix for {Path.GetFileName(midiPath)} (OGG, MP3, WAV or FLAC), or name it after the MIDI file.");
    }

    private static Dictionary<string, string> songInfo(string[] files)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? ini = files.FirstOrDefault(p => Path.GetFileName(p).Equals("song.ini", StringComparison.OrdinalIgnoreCase));
        if (ini == null) return result;
        bool inSong = false;
        foreach (string line in File.ReadLines(ini))
        {
            string text = line.Trim();
            if (text.StartsWith('[')) inSong = text.Equals("[song]", StringComparison.OrdinalIgnoreCase);
            else if (inSong)
            {
                int split = text.IndexOf('=');
                if (split <= 0) continue;
                string value = text[(split + 1)..].Trim();
                if (value.Length > 0) result[text[..split].Trim()] = value;
            }
        }
        return result;
    }
}
