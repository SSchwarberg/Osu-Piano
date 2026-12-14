using System;
using System.Linq;

namespace osu.Game.Rulesets.Piano;

internal sealed class PianoLaneAllocator(int[] pitches, bool favourWhiteKeys = true, bool middleKeyOnRight = true, bool spaceRepeats = true)
{
    // Measured from the most recent release on each hand, including held notes.
    internal const int OctaveRestMilliseconds = 350;
    internal const int LaneRestMilliseconds = 120;
    private readonly double[] busyThrough = Enumerable.Repeat(double.NegativeInfinity, pitches.Length).ToArray();
    private readonly double[] lastRelease = [double.NegativeInfinity, double.NegativeInfinity];
    private readonly int[] octave = [-1, -1];

    // Each placed note earns one quarter of a black-key attack. Limit carry-over
    // so a long white-key passage cannot fund a long run of black keys.
    private int blackKeyCredit = 2;

    public int Allocate(double position, double start, double end)
    {
        int target = Math.Clamp((int)(position * pitches.Length), 0, pitches.Length - 1);
        int preferredHand = handFor(target);
        int lane = findLane(preferredHand, target, start);
        if (lane < 0)
            lane = findLane(1 - preferredHand, target, start);
        if (lane < 0) return -1;

        int hand = handFor(lane);
        octave[hand] = pitches[lane] / 12;
        busyThrough[lane] = Math.Max(start, end);
        lastRelease[hand] = Math.Max(lastRelease[hand], busyThrough[lane]);
        if (favourWhiteKeys)
            blackKeyCredit = Math.Clamp(blackKeyCredit + 1 - (MidiKeyboardLayout.IsSharp(pitches[lane]) ? 4 : 0), 0, 8);
        return lane;
    }

    private readonly int split = PianoProfile.FirstRightLane(pitches.Length, middleKeyOnRight);

    private int handFor(int lane) => lane >= split ? 1 : 0;

    private int findLane(int hand, int target, double start)
    {
        int first = hand == 0 ? 0 : split;
        int limit = hand == 0 ? split : pitches.Length;
        int active = 0;
        for (int lane = first; lane < limit; lane++)
            if (busyThrough[lane] >= start) active++;
        if (active >= 5) return -1;

        bool resting = start - lastRelease[hand] >= OctaveRestMilliseconds;
        int desired = pitches[target];
        int best = -1;
        int bestCost = int.MaxValue;
        for (int lane = first; lane < limit; lane++)
        {
            int pitch = pitches[lane];
            if (busyThrough[lane] >= start || (spaceRepeats && start - busyThrough[lane] < LaneRestMilliseconds) || (!resting && pitch / 12 != octave[hand]))
                continue;

            // Fold the target into the active register during a phrase. After a
            // rest the source position can choose a new register for this hand.
            int preferredPitch = resting ? desired : octave[hand] * 12 + desired % 12;
            int cost = 2 * Math.Abs(pitch - preferredPitch);
            // When above budget, a neighbouring white key wins over an exact
            // black target. Never travel two semitones just to change colour.
            if (favourWhiteKeys && blackKeyCredit + 1 < 4 && MidiKeyboardLayout.IsSharp(pitch))
                cost += 3;
            if (cost < bestCost)
            {
                best = lane;
                bestCost = cost;
            }
        }
        return best;
    }
}
