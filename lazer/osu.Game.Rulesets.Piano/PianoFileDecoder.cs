using System;
using System.IO;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Formats;
using osu.Game.Beatmaps.Legacy;
using osu.Game.IO;

namespace osu.Game.Rulesets.Piano;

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
        internal string? KeyboardSound { get; set; }
    }

    public override Beatmap CreateTemplateObject() => new Chart { ControlPointInfo = new LegacyControlPointInfo() };

    protected override void ParseLine(Beatmap beatmap, Section section, string line, bool isPrimaryStream)
    {
        if (isPrimaryStream && section == Section.General && beatmap is Chart chart && line.StartsWith("PianoSound:", StringComparison.Ordinal))
            chart.KeyboardSound = line["PianoSound:".Length..].Trim();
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
