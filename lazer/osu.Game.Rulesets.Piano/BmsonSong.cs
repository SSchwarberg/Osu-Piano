using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace osu.Game.Rulesets.Piano;

internal static class BmsonSong
{
    public static void Write(string path, PianoSong song)
    {
        using var input = File.OpenRead(path);
        using var document = JsonDocument.Parse(input);
        var chart = document.RootElement;
        var info = chart.GetProperty("info");
        string mode = field(info, "mode_hint");
        int keys = mode switch
        {
            "keyboard-24k" => 24,
            "keyboard-24k-double" or "keyboard-24k-dp" => 48,
            _ => 0
        };
        if (keys == 0) return;
        string folder = Path.GetDirectoryName(path)!;
        string basename = Path.GetFileNameWithoutExtension(path);
        var clock = new PulseClock(chart, info);
        var notes = new SortedDictionary<(long Pulse, int Lane), long>();
        var mix = new BmsonAudio();
        foreach (var channel in chart.GetProperty("sound_channels").EnumerateArray())
        {
            var restarts = new List<double>();
            foreach (var group in channel.GetProperty("notes").EnumerateArray().GroupBy(n => pulse(n, "y")).OrderBy(g => g.Key))
            {
                if (restarts.Count == 0 || group.Any(n => !n.TryGetProperty("c", out var c) || !c.GetBoolean()))
                    restarts.Add(clock.Time(group.Key));

                foreach (var note in group)
                {
                    int lane = note.TryGetProperty("x", out var x) && x.ValueKind != JsonValueKind.Null ? x.GetInt32() : 0;
                    // A release keysound is already present in the mix and adds no new key press.
                    if (lane == 0 || (note.TryGetProperty("up", out var up) && up.GetBoolean())) continue;
                    if (lane < 1 || lane > keys / 24 * 26)
                        throw new InvalidDataException($"Invalid {keys}K lane {lane} in {basename}.");
                    if (keys == 48)
                    {
                        // Both decks encode 24 keys followed by two wheel directions.
                        lane = lane switch { 25 or 26 => lane + 24, >= 27 and <= 50 => lane - 2, _ => lane };
                    }
                    long end = checked(group.Key + (note.TryGetProperty("l", out _) ? pulse(note, "l") : 0));
                    if (notes.TryGetValue((group.Key, lane), out long previous) && previous != end)
                        throw new InvalidDataException($"Conflicting hold lengths on lane {lane} at pulse {group.Key}.");
                    notes[(group.Key, lane)] = end;
                }
            }

            if (restarts.Count > 0)
                mix.Add(asset(folder, channel.GetProperty("name").GetString()!), restarts);
        }
        if (notes.Count == 0)
            return;

        int columns = notes.Keys.Any(n => n.Lane > keys) ? keys + keys / 12 : keys;
        string audio = $"audio-{song.Count}.wav";
        mix.Write(Path.Combine(song.Directory, audio), clock.Time(notes.Values.Max()));
        song.WriteChart(audio, field(info, "title", basename), field(info, "artist", "Unknown"),
            field(info, "chart_author", field(info, "artist", "Unknown")), field(info, "chart_name", basename),
            "bmson", $"bmson {mode}", columns, clock.Points.Select(p => (p.Time, p.BeatLength)),
            notes.Select(n => (n.Key.Lane, clock.Time(n.Key.Pulse), clock.Time(n.Value))));
    }

    private static string field(JsonElement element, string key, string fallback = "")
    {
        string? value = element.TryGetProperty(key, out var prop) ? prop.GetString() : null;
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    private static long pulse(JsonElement entry, string key) => entry.GetProperty(key).GetUInt32();

    private static string asset(string folder, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) || name.Contains(':'))
            throw new InvalidDataException("Invalid bmson audio filename.");
        string path = folder;
        foreach (string part in name.Replace('\\', '/').Split('/'))
        {
            if (part == "..") throw new InvalidDataException("Audio must be inside the song folder.");
            if (part is "." or "") continue;
            path = Path.Combine(path, part);
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException($"Linked audio paths are unsupported: {name}");
        }
        return path;
    }

    private sealed class PulseClock
    {
        internal readonly record struct Point(long Pulse, double Time, double BeatLength, double Stop);
        public List<Point> Points { get; } = [];
        private readonly long resolution;
        private static readonly Comparer<Point> byPulse = Comparer<Point>.Create((a, b) => a.Pulse.CompareTo(b.Pulse));

        public PulseClock(JsonElement chart, JsonElement info)
        {
            resolution = info.TryGetProperty("resolution", out var r) ? r.GetUInt32() : 240;
            if (resolution == 0) throw new InvalidDataException("Invalid bmson resolution.");
            var changes = new SortedDictionary<long, double> { [0] = info.GetProperty("init_bpm").GetDouble() };
            var stops = new Dictionary<long, long>();
            if (chart.TryGetProperty("bpm_events", out var bpms))
                foreach (var ev in bpms.EnumerateArray()) changes[pulse(ev, "y")] = ev.GetProperty("bpm").GetDouble();
            if (chart.TryGetProperty("stop_events", out var pauses))
                foreach (var ev in pauses.EnumerateArray())
                {
                    long y = pulse(ev, "y");
                    stops[y] = checked(stops.GetValueOrDefault(y) + pulse(ev, "duration"));
                }

            double beat = 0;
            foreach (long y in changes.Keys.Union(stops.Keys).Order())
            {
                double time = Points.Count == 0 ? 0 : from(Points[^1], y);
                if (changes.TryGetValue(y, out double bpm))
                {
                    if (!double.IsFinite(bpm) || bpm <= 0) throw new InvalidDataException("Invalid bmson BPM.");
                    beat = 60000 / bpm;
                }
                Points.Add(new Point(y, time, beat, stops.GetValueOrDefault(y) * beat / resolution));
            }
        }

        private double from(Point point, long y) =>
            point.Time + (y == point.Pulse ? 0 : point.Stop + (y - point.Pulse) * point.BeatLength / resolution);

        public double Time(long y)
        {
            int index = Points.BinarySearch(new Point(y, 0, 0, 0), byPulse);
            return from(Points[index >= 0 ? index : ~index - 1], y);
        }
    }

}
