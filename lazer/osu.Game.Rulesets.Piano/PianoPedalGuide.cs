using System;
using System.Collections.Generic;
using System.Linq;
using osu.Game.Rulesets.Mania.Objects;

namespace osu.Game.Rulesets.Piano;

// Suggested pedal changes only. No hit objects, key events or judgements.
internal sealed class PianoPedalGuide
{
    internal readonly record struct Span(double Press, double Release);
    internal readonly Span[] Spans;
    private const double press_delay = 70;
    private const double reset_time = 650;
    private readonly record struct Attack(double Time, int Tones, double FirstRelease, int Sounding);

    internal PianoPedalGuide(PianoBeatmap map, bool challenge = false)
    {
        var attacks = groupAttacks(map);
        // The last note can finish the play early. Never ask for a scored lift
        // whose timing window would still be open when the results are saved.
        double deadline = challenge && map.HitObjects.Count > 0
            ? map.HitObjects.Max(n => n is HoldNote h ? h.EndTime : n.StartTime) - 250 - PianoPedalChallenge.Window
            : double.PositiveInfinity;
        var result = new List<Span>();
        for (int i = 0; i < attacks.Count; i++)
        {
            var first = attacks[i];
            double press = first.Time + press_delay;
            if (result.Count > 0 && press - result[^1].Release < reset_time) continue;

            // Require a complete broken major or minor chord. Mere proximity,
            // repeated notes and a single block chord are not reasons to pedal.
            int tones = first.Tones;
            double firstRelease = first.FirstRelease;
            int last = i;
            for (int j = i + 1; j < attacks.Count; j++)
            {
                var current = attacks[j];
                var previous = attacks[j - 1];
                if (current.Time - previous.Time > 850 || current.Time - first.Time > 2300 ||
                    current.Tones == previous.Tones) break;

                // An oscillation between two pitches is weak evidence, even
                // if a third pitch later completes a triad by coincidence.
                if (last == i && (tones & current.Tones) == current.Tones) break;
                int combined = tones | current.Tones;
                if (!fitsTriad(combined | first.Sounding)) break;
                tones = combined;

                // There must be a real opportunity to connect a released
                // note to a later attack. Fully overlapping holds need no help.
                if (isTriad(tones) && firstRelease <= current.Time && current.Time - first.Time >= 180)
                    last = j;
                firstRelease = Math.Min(firstRelease, current.FirstRelease);
            }
            if (last == i) continue;

            double release = attacks[last].Time + 360;
            if (last + 1 < attacks.Count) release = Math.Min(release, attacks[last + 1].Time - 150);
            if (release - press < 500 || release < attacks[last].Time + 80) continue;
            if (release > deadline) break;
            result.Add(new Span(press, release));
            i = last;
        }
        Spans = result.ToArray();
    }

    private static List<Attack> groupAttacks(PianoBeatmap map)
    {
        var pitches = map.SamplePitches;
        var notes = map.HitObjects.Where(n => map.AutoplayLanes?[n.Column] != true).OrderBy(n => n.StartTime).ToArray();
        var attacks = new List<Attack>();
        var heldUntil = new double[12];
        Array.Fill(heldUntil, double.NegativeInfinity);
        for (int i = 0; i < notes.Length;)
        {
            double time = notes[i].StartTime;
            double release = double.PositiveInfinity;
            int tones = 0, sounding = 0;
            for (int pitch = 0; pitch < heldUntil.Length; pitch++)
                if (heldUntil[pitch] > time + press_delay) sounding |= 1 << pitch;

            do
            {
                var note = notes[i++];
                int pitch = pitches[note.Column] % 12;
                tones |= 1 << pitch;
                double end = note is HoldNote hold ? hold.EndTime : note.StartTime + 100;
                heldUntil[pitch] = Math.Max(heldUntil[pitch], end);
                release = Math.Min(release, end);
            } while (i < notes.Length && notes[i].StartTime - time <= 40);
            attacks.Add(new Attack(time, tones, release, sounding));
        }
        return attacks;
    }

    // Pitch-class masks recognise inversions and octave doublings equally.
    private static readonly int[] triads = Enumerable.Range(0, 12).SelectMany(root =>
        new[] { 3, 4 }.Select(third => (1 << root) | (1 << ((root + third) % 12)) | (1 << ((root + 7) % 12)))).ToArray();

    private static bool fitsTriad(int tones)
    {
        foreach (int triad in triads)
            if ((triad & tones) == tones) return true;
        return false;
    }

    private static bool isTriad(int tones) => Array.IndexOf(triads, tones) >= 0;

    internal int FirstVisible(double time)
    {
        int lo = 0, hi = Spans.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (Spans[mid].Release <= time) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
}
