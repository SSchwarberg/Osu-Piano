using System;
using System.Linq;
using osu.Game.Rulesets.Mania.Beatmaps;

namespace osu.Game.Rulesets.Piano;

internal sealed class MidiKeyboardLayout : StageDefinition
#if !PIANO_STANDALONE
    , IStageColumnLayout
#endif
{
    internal const float FullWidth = 900;
    internal const float SharpWidthRatio = 0.62f;
    internal float KeyHeight { get; }
    internal float SharpHeight => KeyHeight * 0.65f;

    private readonly (float X, float Width, float Depth)[] columns;
    private readonly int[] pitches;
    internal int FirstPitch { get; }
    internal int LastPitch => FirstPitch + columns.Length - 1;
    public float Width { get; }

    public MidiKeyboardLayout(int[] pitches)
        : base(pitches.Length)
    {
        // At a transposed endpoint a sharp needs half its width outside the
        // adjacent white key. Interior sharps consume no keyboard width.
        this.pitches = pitches;
        FirstPitch = pitches.Min();
        var span = Enumerable.Range(FirstPitch, pitches.Max() - FirstPitch + 1).ToArray();
        float leftEdge = IsSharp(span[0]) ? SharpWidthRatio / 2 : 0;
        float whiteUnits = leftEdge + span.Count(p => !IsSharp(p)) + (IsSharp(span[^1]) ? SharpWidthRatio / 2 : 0);
        float whiteWidth = Math.Min(72, FullWidth / whiteUnits);
        // Keep the original Prisma height on wider keys. On narrow keys the whole
        // keyboard, including the judgement line, is at most five white-key widths deep.
        KeyHeight = Math.Min(164, 5 * whiteWidth);
        Width = whiteUnits * whiteWidth;
        columns = new (float, float, float)[span.Length];

        for (int i = 0; i < span.Length; i++)
        {
            if (IsSharp(span[i]))
                columns[i] = ((leftEdge - SharpWidthRatio / 2) * whiteWidth, SharpWidthRatio * whiteWidth, -1);
            else
            {
                columns[i] = (leftEdge * whiteWidth, whiteWidth, 0);
                leftEdge++;
            }
        }
    }

    public (float X, float Width, float Depth) GetColumn(int index) => ForPitch(pitches[index]);

    internal (float X, float Width, float Depth) ForPitch(int pitch) => columns[pitch - FirstPitch];

    // Fraction of the last sharp with no natural underneath. A lone sharp has no neighbour at all.
    internal float RightEdgeFillFraction => !IsSharp(LastPitch) ? 0 : FirstPitch == LastPitch ? 1 : 0.5f;

    internal static bool IsSharp(int pitch) => pitch % 12 is 1 or 3 or 6 or 8 or 10;
}
