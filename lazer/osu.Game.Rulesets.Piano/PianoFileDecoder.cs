using System;
using System.IO;
using System.Collections.Generic;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Formats;
using osu.Game.Beatmaps.Legacy;
using osu.Game.IO;

namespace osu.Game.Rulesets.Piano;

internal readonly record struct PianoBackingNote(int Pitch, int Start, int End)
{
    internal const string Prefix = "PianoBacking:";
    public override string ToString() => FormattableString.Invariant($"{Prefix}{Pitch},{Start},{End}");

    internal static PianoBackingNote Parse(string line)
    {
        string[] fields = line[Prefix.Length..].Split(',');
        if (fields.Length != 3 || !int.TryParse(fields[0], out int pitch) || pitch is < 21 or > 108 ||
            !int.TryParse(fields[1], out int start) || start < 0 ||
            !int.TryParse(fields[2], out int end) || end <= start || end > 1800000)
            throw new InvalidDataException("Invalid piano accompaniment note.");

        return new PianoBackingNote(pitch, start, end);
    }
}

// The stock legacy decoder accepts numeric modes and clamps circle size. Give native piano files
// their own magic and reuse the legacy timing, sample and hit-object parser.
internal sealed class PianoFileDecoder(int columns) : LegacyBeatmapDecoder(14)
{
    internal const string Header = "osu!piano v1 columns=";

    internal static void RegisterPiano() => AddDecoder<Beatmap>(Header, magic =>
        int.TryParse(magic.AsSpan(Header.Length), out int count) && count is >= 1 and <= 88
            ? new PianoFileDecoder(count)
            : throw new InvalidDataException("Invalid osu!piano lane count."));

    internal sealed class Chart : Beatmap
    {
        internal List<PianoBackingNote> Backing { get; } = new();
        internal string? KeyboardSound { get; set; }
    }

    public override Beatmap CreateTemplateObject() => new Chart { ControlPointInfo = new LegacyControlPointInfo() };

    protected override void ParseLine(Beatmap beatmap, Section section, string line, bool isPrimaryStream)
    {
        if (isPrimaryStream && section == Section.General && beatmap is Chart chart && line.StartsWith("PianoSound:", StringComparison.Ordinal))
            chart.KeyboardSound = line["PianoSound:".Length..].Trim();
        else if (isPrimaryStream && section == Section.General && beatmap is Chart music && line.StartsWith(PianoBackingNote.Prefix, StringComparison.Ordinal))
            music.Backing.Add(PianoBackingNote.Parse(line));
        else
            base.ParseLine(beatmap, section, line, isPrimaryStream);
    }

    protected override void ParseStreamInto(LineBufferedReader stream, bool isPrimaryStream, Beatmap output)
    {
        if (isPrimaryStream) stream.ReadLine();
        base.ParseStreamInto(stream, isPrimaryStream, output);
        output.BeatmapInfo.Ruleset = new PianoRuleset().RulesetInfo;
        output.Difficulty.CircleSize = columns;
    }
}
