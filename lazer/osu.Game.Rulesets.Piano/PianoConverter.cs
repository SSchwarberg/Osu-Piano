using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using osu.Game.Audio;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Mania.Beatmaps;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Objects.Types;

namespace osu.Game.Rulesets.Piano;

internal sealed class PianoConverter(IBeatmap source, PianoRuleset ruleset, PianoProfile profile)
    : BeatmapConverter<ManiaHitObject>(source, ruleset), IBeatmapConverter
{
    public PianoConverter(IBeatmap source, PianoRuleset ruleset, PianoLibrary library)
        : this(source, ruleset, source.BeatmapInfo.Ruleset.ShortName == ruleset.ShortName
            ? library.ForKeyCount(nativeColumns(source))
            : library.Selected)
    {
    }

    private bool usingRecordedKeys;
    internal bool ForEditor { get; set; }

    // Above 85 keys the full A0–C8 range cannot accommodate a C-start keyboard.
    internal static int FallbackFirst(int columns) => columns switch
    {
        <= 37 => 48,
        <= 61 => 36,
        <= 85 => 24,
        _ => 21
    };

    private PianoProfile fallbackProfile(int columns)
    {
        int first = FallbackFirst(columns);
        var keys = PianoProfile.MidiRange(first, first + columns - 1);
        var byPitch = profile.Keys.ToDictionary(k => k.Pitch);
        var mapped = keys.Select(k => byPitch.GetValueOrDefault(k.Pitch, k)).ToArray();
        var inputs = mapped.SelectMany(k => k.Inputs()).ToArray();
        if (inputs.Distinct().Count() == inputs.Length) keys = mapped;
        if (columns == 26 && profile.Keys.Length < columns)
        {
            if (!inputs.Contains("Up")) keys[24] = keys[24] with { Alternate = "Up" };
            if (!inputs.Contains("Down")) keys[25] = keys[25] with { Alternate = "Down" };
        }
        return profile with { Keys = keys, MidiPresetLayout = true };
    }

    private bool spaceRepeats = true;
    private bool favourWhiteKeys = true;

    private bool middleKeyOnRight = true;

    public void UseRecordedKeys(int[] pitches, bool whiteKeyPreference, bool recordedMiddleKeyOnRight, bool recordedSpacing)
    {
        usingRecordedKeys = true;
        spaceRepeats = recordedSpacing;
        favourWhiteKeys = whiteKeyPreference;
        middleKeyOnRight = recordedMiddleKeyOnRight;
        profile = profile with { Keys = pitches.Select(p => PianoProfile.MidiRange(p, p)[0]).ToArray(), MidiPresetLayout = true };
    }

    private static int nativeColumns(IBeatmap map) => map is ManiaBeatmap native ? native.TotalColumns : (int)map.Difficulty.CircleSize;

    public override bool CanConvert() => Beatmap.HitObjects.All(h => h is IHasXPosition);
    protected override Beatmap<ManiaHitObject> CreateBeatmap()
    {
        if (usingRecordedKeys || Beatmap.BeatmapInfo.Ruleset.ShortName != "piano")
            return new PianoBeatmap(profile) { MiddleKeyOnRight = middleKeyOnRight };

        int columns = nativeColumns(Beatmap);
        var chart = createNativeBeatmap(columns);
        if (getKeyboardSound(Beatmap) is "piano" or "marimba" or "celesta" or "tines" or "pluck" && !PianoBeatmap.IsMusicXml(Beatmap))
        {
            // Store pitch by chart lane. A player's bindings can change without transposing the song.
            int first = PianoProfile.FirstMidiPitch(columns);
            var keys = chart.Profile.Keys.Select((key, lane) => key with { Pitch = first + lane }).ToArray();
            return new PianoBeatmap(chart.Profile with { Keys = keys, MidiPresetLayout = chart.Profile.IsMidiPreset });
        }
        return chart;
    }

    private PianoBeatmap createNativeBeatmap(int columns)
    {
        if (profile.Keys.Length != columns && !(ForEditor && PianoBeatmap.IsMusicXml(Beatmap)))
        {
            if (columns == 52 && profile.Keys.Length < columns)
                return new PianoBeatmap(doubleKeyboardLayout());
            return new PianoBeatmap(fallbackProfile(columns));
        }

        if (PianoBeatmap.IsMusicXml(Beatmap))
        {
            var keysByPitch = profile.Keys.ToDictionary(k => k.Pitch);
            var scoreKeys = PianoProfile.MidiPreset(columns).Select(k => keysByPitch.GetValueOrDefault(k.Pitch, k)).ToArray();
            return new PianoBeatmap(profile with { Keys = scoreKeys, MidiPresetLayout = profile.IsMidiPreset });
        }

        if (columns == 25 && Beatmap.Metadata.Source == "Rock Band 3" && profile.IsMidiPreset)
        {
            var pitchKeys = PianoProfile.MidiRange(48, 72).Select(key => profile.Keys.FirstOrDefault(k => k.Pitch == key.Pitch) ?? key).ToArray();
            return new PianoBeatmap(profile with { Keys = pitchKeys, MidiPresetLayout = true });
        }

        return new PianoBeatmap(profile);
    }

    private static string? getKeyboardSound(IBeatmap source) => source switch
    {
        PianoFileDecoder.Chart chart => chart.KeyboardSound,
        PianoBeatmap chart => chart.KeyboardSound,
        _ => null
    };

    private PianoProfile doubleKeyboardLayout()
    {
        var keys = fallbackProfile(48).Keys;
        var bindings = keys.SelectMany(k => k.Inputs()).ToHashSet();
        string[] candidates = ["Up", "Down", "Left", "Right", .. Enumerable.Range(1, 24).Select(n => $"F{n}")];
        // A custom profile can already use arrows and function keys.
        var available = candidates.Concat(Enum.GetNames<osu.Framework.Input.Bindings.InputKey>().Where(name => name.StartsWith("Midi", StringComparison.Ordinal)))
                                  .Where(name => !bindings.Contains(name)).Take(4).ToArray();
        var sparePitches = Enumerable.Range(21, 88).Except(keys.Select(k => k.Pitch))
                                     .OrderBy(p => p <= keys.Max(k => k.Pitch)).Take(4);
        var wheels = sparePitches.Select((pitch, i) => new PianoKey(pitch, available[i]));
        return profile with { Keys = [.. keys, .. wheels], MidiPresetLayout = true };
    }

#if PIANO_STANDALONE
    // Stock lazer's per-object hook bypasses objects already typed as ManiaHitObject.
    // Let lazer copy the beatmap metadata, then remap the entire chart in time order.
    public event Action<HitObject, IEnumerable<HitObject>>? ObjectConverted;

#endif

    protected override Beatmap<ManiaHitObject> ConvertBeatmap(IBeatmap original, CancellationToken token)
    {
        var result = (PianoBeatmap)base.ConvertBeatmap(original, token);
        result.KeyboardSound = getKeyboardSound(original);
        result.Backing = original switch
        {
            PianoFileDecoder.Chart native => native.Backing.OrderBy(n => n.Start).ToArray(),
            PianoBeatmap piano => piano.Backing,
            _ => []
        };
#if PIANO_STANDALONE
        result.HitObjects = convertNotes(original.HitObjects, original, token);
#endif
        if (PianoBeatmap.IsMusicXml(original) && result.HitObjects.Count > 0)
        {
            // MusicXML stores lanes relative to its published pitch range. Slide the phrase
            // into the displayed range as far as it fits, keeping chords and holds intact.
            int difference = PianoProfile.FirstMidiPitch(nativeColumns(original)) - result.Profile.Keys[0].Pitch;
            int offset = Math.Clamp(difference, -result.HitObjects.Min(h => h.Column),
                                    result.TotalColumns - 1 - result.HitObjects.Max(h => h.Column));
            foreach (var note in result.HitObjects) note.Column += offset;
            result.DisplayColumnOffset = offset;
            result.SamplePitchOffset = difference - offset;
        }
        // Our importers render the song separately and write silent hit banks.
        // Give Own Skin a normal hit at the attack, including the head of a hold.
        if ((result.KeyboardSound == "regular" || (!ForEditor && result.KeyboardSound == null && result.Profile.Layout == PianoLayout.OwnSkin))
            && original.BeatmapInfo.Ruleset.ShortName == "piano"
            && original.Metadata.Source is "MusicXML" or "bmson" or "Rock Band 3")
        {
            foreach (var note in result.HitObjects)
            {
                var attack = note is HoldNote hold ? hold.GetNodeSamples(0) : note.Samples;
                if (attack.All(sample => sample.Volume == 0))
                {
                    var normal = new HitSampleInfo(HitSampleInfo.HIT_NORMAL);
                    if (note is HoldNote { NodeSamples.Count: > 0 } sustained)
                    {
                        var nodes = sustained.NodeSamples.ToList();
                        nodes[0] = [normal];
                        sustained.NodeSamples = nodes;
                    }
                    else
                        note.Samples = [normal];
                }
            }
        }
        return result;
    }

#if PIANO_STANDALONE
    private void reportConversion(HitObject sourceObject, IEnumerable<ManiaHitObject> notes) => ObjectConverted?.Invoke(sourceObject, notes);
#else
    private void reportConversion(HitObject sourceObject, IEnumerable<ManiaHitObject> notes) => NotifyObjectConverted(sourceObject, notes);

    protected override List<ManiaHitObject> ConvertHitObjects(IReadOnlyList<HitObject> objects, IBeatmap original, CancellationToken token)
        => convertNotes(objects, original, token);
#endif

    private List<ManiaHitObject> convertNotes(IReadOnlyList<HitObject> objects, IBeatmap original, CancellationToken token)
    {
        bool nativePiano = original.BeatmapInfo.Ruleset?.ShortName == "piano";
        bool keepSamples = ForEditor || !PianoBeatmap.IsMusicXml(original) || getKeyboardSound(original) != null;
        var allocator = new PianoLaneAllocator(profile.Notes, favourWhiteKeys, middleKeyOnRight, spaceRepeats);
        int originalColumns = original is ManiaBeatmap mania ? mania.TotalColumns : Math.Max(1, (int)Math.Round(original.Difficulty.CircleSize));
        var converted = new List<ManiaHitObject>(objects.Count);
        foreach (var hit in objects.OrderBy(h => h.StartTime))
        {
            token.ThrowIfCancellationRequested();
            bool sourceHasLanes = hit is ManiaHitObject || original.BeatmapInfo.Ruleset?.ShortName == "mania";
            double position = ((IHasXPosition)hit).X / 512.0;
            if (sourceHasLanes)
            {
                int laneIndex = hit is ManiaHitObject native ? native.Column : (int)(position * originalColumns);
                position = (Math.Clamp(laneIndex, 0, originalColumns - 1) + 0.5) / originalColumns;
            }
            double end = hit is IHasDuration duration ? duration.EndTime : hit.StartTime;
            int lane = nativePiano
                ? Math.Clamp((int)(position * originalColumns), 0, originalColumns - 1)
                : allocator.Allocate(position, hit.StartTime, end);
            if (lane < 0)
            {
                reportConversion(hit, []);
                continue;
            }
            ManiaHitObject note = end > hit.StartTime
                ? new HoldNote { Duration = end - hit.StartTime, NodeSamples = keepSamples ? (hit as HoldNote)?.NodeSamples ?? (hit as IHasRepeats)?.NodeSamples : null }
                : new Note();
            note.StartTime = hit.StartTime;
            note.Column = lane;
            note.Samples = keepSamples ? hit.Samples : [];
            converted.Add(note);
            reportConversion(hit, [note]);
        }
        return converted;
    }
}
