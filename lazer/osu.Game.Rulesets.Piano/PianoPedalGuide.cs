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

    internal PianoPedalGuide(PianoBeatmap map)
    {
        var pitches = map.SamplePitches;
        var notes = map.HitObjects.Where(n => map.AutoplayLanes?[n.Column] != true).OrderBy(n => n.StartTime).ToArray();
        var result = new List<Span>();
        double start = 0, end = 0, last = 0;
        int harmony = 0;
        for (int i = 0; i < notes.Length;)
        {
            double time = notes[i].StartTime;
            double tail = time;
            int chord = 0, count = 0;
            do
            {
                var note = notes[i++];
                chord |= 1 << (pitches[note.Column] % 12);
                count++;
                if (note is HoldNote hold) tail = Math.Max(tail, hold.EndTime);
            } while (i < notes.Length && notes[i].StartTime - time <= 40);

            // Keep broken chords together. Clear the dampers at rests, a new
            // chord or semitone clashes, with room for a deliberate foot change.
            int adjacent = (chord << 1) | (chord >> 1) | (chord << 11) | (chord >> 11);
            bool changed = (chord & ~harmony) != 0 && (count >= 2 || (adjacent & harmony) != 0);
            if (harmony != 0 && (time - end > 950 || time - start >= 2800 || (changed && time - start >= 650)))
            {
                finish(time);
                harmony = 0;
            }
            if (harmony == 0)
            {
                start = time;
                end = time;
            }
            harmony |= chord;
            last = time;
            end = Math.Max(end, tail);
        }
        if (harmony != 0) finish(double.PositiveInfinity);
        Spans = result.ToArray();

        void finish(double next)
        {
            // Avoid asking for a pedal tap on an isolated short note.
            if (last == start && end == start && (harmony & (harmony - 1)) == 0) return;
            double release = Math.Min(next - 180, Math.Max(end + 180, last + 500));
            if (release - start >= 460) result.Add(new Span(start + 70, release));
        }
    }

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
