using System;
using System.Linq;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Mania.Beatmaps;
using osu.Game.Rulesets.Mania.Objects;

namespace osu.Game.Rulesets.Piano;

public sealed class PianoBeatmap(PianoProfile profile) : ManiaBeatmap(
    profile.Layout == PianoLayout.Midi ? new MidiKeyboardLayout(profile.Notes) : new StageDefinition(profile.Keys.Length)), IBeatmap
{
    internal PianoBackingNote[] Backing { get; set; } = [];
    internal string? KeyboardSound { get; set; }
#if !PIANO_STANDALONE
    string? IBeatmap.PianoSound => KeyboardSound;
#endif
    internal string? LiveTone => KeyboardSound switch
    {
        "regular" => null,
        "piano" => string.Empty,
        "marimba" or "celesta" or "tines" or "pluck" => KeyboardSound,
        _ => IsMusicXml(this) ? KeyboardTone.FromAudio(Metadata.AudioFile) : null
    };

    internal MusicXmlKeyboard? CreateKeyboard(Func<byte?> velocity) =>
        LiveTone is string tone ? new MusicXmlKeyboard(SamplePitches, velocity, tone, IsMusicXml(this), Backing) : null;

    internal int DisplayColumnOffset { get; set; }
    internal int SamplePitchOffset { get; set; }
    internal int[] SamplePitches => Profile.Keys.Select(k => Math.Clamp(k.Pitch + SamplePitchOffset, 21, 108)).ToArray();
    internal bool MiddleKeyOnRight { get; init; } = true;
    internal bool[]? AutoplayLanes { get; set; }
    internal int? AutoplaySplit { get; set; }
    internal int FirstRightLane => AutoplaySplit ?? PianoProfile.FirstRightLane(Profile.Keys.Length, MiddleKeyOnRight);

    internal static bool IsMusicXml(IBeatmap map) =>
        map.BeatmapInfo.Ruleset?.ShortName == "piano" && map.Metadata.Source == "MusicXML";

    public PianoProfile Profile { get; } = profile;

    internal static int[]? FitLanes(PianoBeatmap chart, int keys)
    {
        var columns = chart.HitObjects.Select(n => n.Column).ToArray();
        if (columns.All(c => c < keys)) return columns;

        var releases = Enumerable.Repeat(double.NegativeInfinity, keys).ToArray();
        var attacks = Enumerable.Repeat(double.NegativeInfinity, keys).ToArray();
        for (int i = 0; i < columns.Length; i++)
        {
            var note = chart.HitObjects[i];
            int target = (int)((note.Column + 0.5) * keys / chart.TotalColumns);
            int lane = Enumerable.Range(0, keys)
                                 .Where(c => releases[c] <= note.StartTime && attacks[c] < note.StartTime)
                                 .OrderBy(c => Math.Abs(c - target)).FirstOrDefault(-1);
            if (lane < 0) return null;
            columns[i] = lane;
            attacks[lane] = note.StartTime;
            releases[lane] = note is HoldNote hold ? hold.EndTime : note.StartTime;
        }
        return columns;
    }
}
