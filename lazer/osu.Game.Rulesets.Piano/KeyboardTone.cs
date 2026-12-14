using System;

namespace osu.Game.Rulesets.Piano;

internal static class KeyboardTone
{
    internal static string FromScore(string? name) => name is "marimba" or "celesta" or "tines" or "pluck" ? name : string.Empty;

    // The content-addressed audio filename travels with the chart through import and replay.
    internal static string FromAudio(string? filename) =>
        filename?.Split('-', 3) is ["audio", var tone, _] ? FromScore(tone) : string.Empty;
}
