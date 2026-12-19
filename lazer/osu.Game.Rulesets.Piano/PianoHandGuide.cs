using System;
using System.Collections.Generic;
using System.Linq;
using osu.Game.Rulesets.Mania.Objects;

namespace osu.Game.Rulesets.Piano;

// Positions refer to physical inputs after conversion, never the transposed sample pitches.
internal sealed class PianoHandGuide
{
    private sealed record Step(double Time, int[] Lanes, int[] Inner, int[] Attacks, double LeftUntil, double RightUntil);
    private sealed record Position(double Time, double Last, int[] Lanes, int Shift, int Target);
    private readonly record struct Cue(double Time, double EndTime, int Lane, int Slot);
    internal readonly record struct Mark(int Slot, float Light, double Arrival);
    internal readonly record struct Movement(int Lane, int Shift, double Start, double Arrival)
    {
        internal int Direction => Math.Sign(Shift);
    }
    internal readonly Movement?[] Movements = new Movement?[2];
    private readonly Cue[]?[] cues;
    private readonly Dictionary<(int Lane, double Time), int> slots = new();
    private readonly Dictionary<(int Lane, double Time), int> tails = new();
    private readonly double[][] attacks;
    private readonly bool[] black;
    private readonly Position[][] hands;
    internal readonly bool[] Left;
    internal readonly Mark[] Marks;
    private readonly double lookAhead;
    internal bool ShowNumbers { get; }
    internal bool Enabled { get; set; }

    internal PianoHandGuide(PianoBeatmap map, IEnumerable<PianoModHandGuide> mods)
    {
        var preview = mods.OfType<PianoModHandPositionPreview>().FirstOrDefault();
        ShowNumbers = preview?.ShowFingers.Value != false;
        lookAhead = (preview?.LookAhead.Value ?? 0) * 1000;
        var (lanes, split) = PianoModSideAutoplay.HandSplit(map);
        Left = new bool[lanes.Length];
        foreach (int lane in lanes.Take(split)) Left[lane] = true;
        Marks = new Mark[lanes.Length];
        black = map.Profile.Keys.Select(k => map.Profile.Layout == PianoLayout.Midi && MidiKeyboardLayout.IsSharp(k.Pitch)).ToArray();

        var manual = map.HitObjects.Where(n => map.AutoplayLanes?[n.Column] != true).OrderBy(n => n.StartTime).ToArray();
        var anchors = fingerAnchors(map.Profile, manual);
        int anchor(ManiaHitObject note) => anchors.GetValueOrDefault(note, note.Column);
        double leftUntil = double.NegativeInfinity, rightUntil = double.NegativeInfinity;
        var steps = manual.GroupBy(n => n.StartTime).Select(g =>
        {
            foreach (var note in g)
            {
                double endTime = note is HoldNote h ? h.EndTime : note.StartTime;
                if (Left[note.Column]) leftUntil = Math.Max(leftUntil, endTime);
                else rightUntil = Math.Max(rightUntil, endTime);
            }
            return new Step(g.Key, g.Select(anchor).Distinct().ToArray(), g.Where(n => black[n.Column]).Select(anchor).ToArray(),
                g.Select(n => n.Column).ToArray(), leftUntil, rightUntil);
        }).ToArray();
        var leftSteps = steps.Where(s => s.Attacks.Any(l => Left[l])).ToArray();
        var rightSteps = steps.Where(s => s.Attacks.Any(l => !Left[l])).ToArray();
        attacks = [leftSteps.Select(s => s.Time).ToArray(), rightSteps.Select(s => s.Time).ToArray()];
        hands = [positions(map.Profile, lanes[..split], true, leftSteps), positions(map.Profile, lanes[split..], false, rightSteps)];
        // A short custom keyboard or an overlapping chord can already have
        // a dedicated slot for this black key. Never point two badges at it.
        int cueLane(ManiaHitObject note)
        {
            if (!anchors.TryGetValue(note, out int white)) return note.Column;
            var hand = hands[Left[white] ? 0 : 1];
            return hand[positionAt(hand, note.StartTime)].Lanes.Contains(note.Column) ? note.Column : white;
        }

        // Each attack has its own fingering. A future note may already be visible
        // while the same key is still occupied by another finger.
        cues = new Cue[lanes.Length][];
        foreach (var group in manual.GroupBy(cueLane))
        {
            int lane = group.Key;
            var hand = hands[Left[lane] ? 0 : 1];
            cues[lane] = group.Select(n =>
            {
                var row = hand[positionAt(hand, n.StartTime)].Lanes;
                int slot = slotFor(row, Array.IndexOf(row, lane));
                if (black[n.Column] && slot is 1 or 5) slot = 0;
                slots[(n.Column, n.StartTime)] = slot;
                if (n is HoldNote hold) tails[(n.Column, hold.EndTime)] = slot;
                return new Cue(n.StartTime, n is HoldNote h ? h.EndTime : n.StartTime, n.Column, slot);
            }).ToArray();
        }
    }

    // Build the hand position on white keys. The cue still points to the
    // physical black key for the attack, even if its white neighbour is silent.
    private Dictionary<ManiaHitObject, int> fingerAnchors(PianoProfile profile, ManiaHitObject[] notes)
    {
        var result = new Dictionary<ManiaHitObject, int>();
        if (profile.Layout != PianoLayout.Midi) return result;
        var byLane = notes.GroupBy(n => n.Column).ToDictionary(g => g.Key, g => g.ToArray());
        var reserved = new HashSet<int>();
        // At the high end of a hand (e.g. B3 at the 25-key split) there
        // is no room beyond the right neighbour for finger 5. Work down
        // the group so adjacent accidentals still have distinct fingers.
        foreach (var (column, sharps) in byLane.Where(p => black[p.Key]).OrderByDescending(p => profile.Keys[p.Key].Pitch))
        {
            int pitch = profile.Keys[column].Pitch;
            int lane = Array.FindIndex(profile.Keys, key => key.Pitch == pitch + 1);
            if (lane < 0 || Left[lane] != Left[column] || reserved.Contains(lane) ||
                !Enumerable.Range(0, Left.Length).Any(i => Left[i] == Left[column] && !black[i] && profile.Keys[i].Pitch > pitch + 1))
                lane = Array.FindIndex(profile.Keys, key => key.Pitch == pitch - 1);
            if (lane < 0 || Left[lane] != Left[column]) continue;

            // Both keys need their own finger when pressed together, including
            // when either key is still held at the other one's attack.
            var naturals = byLane.GetValueOrDefault(lane) ?? [];
            int next = 0;
            double heldUntil = double.NegativeInfinity;
            foreach (var sharp in sharps)
            {
                while (next < naturals.Length && naturals[next].StartTime < sharp.StartTime)
                {
                    var previous = naturals[next++];
                    heldUntil = Math.Max(heldUntil, previous is HoldNote h ? h.EndTime : previous.StartTime);
                }
                double end = sharp is HoldNote hold ? hold.EndTime : sharp.StartTime;
                double following = next < naturals.Length ? naturals[next].StartTime : double.PositiveInfinity;
                if (heldUntil > sharp.StartTime || following == sharp.StartTime || following < end) continue;
                result[sharp] = lane;
                reserved.Add(lane);
            }
        }
        return result;
    }

    private Position[] positions(PianoProfile profile, int[] available, bool left, Step[] steps)
    {
        bool piano = profile.Layout == PianoLayout.Midi;
        int pitch(int lane) => piano ? profile.Keys[lane].Pitch : lane;
        bool sharp(int lane) => piano && MidiKeyboardLayout.IsSharp(pitch(lane));
        int span = piano ? 7 : 4;
        var result = new List<Position>();
        var keys = new HashSet<int>();
        var inner = new HashSet<int>();
        int[]? shape = null;
        int low = int.MaxValue, high = int.MinValue;
        double last = 0;
        Step first = null!;
        foreach (var step in steps)
        {
            int min = int.MaxValue, max = int.MinValue, count = keys.Count;
            bool needsSeparateKey = false;
            foreach (int lane in step.Lanes)
            {
                if (Left[lane] != left) continue;
                needsSeparateKey |= sharp(lane);
                min = Math.Min(min, pitch(lane));
                max = Math.Max(max, pitch(lane));
                if (!keys.Contains(lane)) count++;
            }
            if (min == int.MaxValue) continue;
            // Keep each chord intact, even when it exceeds a beginner's five-key reach.
            // Confine a chord's extra black key to the passage that needs it.
            bool chordChange = piano && step.Time >= last && needsSeparateKey != keys.Any(sharp);
            if (keys.Count > 0 && (chordChange || step.Time - last > 2500 || count > 5 || Math.Max(high, max) - Math.Min(low, min) > span))
                flush();
            // A new accidental can require a shift even when its white
            // neighbour was already covered by an outer finger.
            if (include(step, min, max))
            {
                int[]? candidate = fit();
                if (candidate == null && shape != null && step.Time >= last)
                {
                    flush();
                    include(step, min, max);
                    candidate = fit();
                }
                if (shape == null) first = step;
                shape = candidate ?? fallback();
            }
            last = left ? step.LeftUntil : step.RightUntil;
        }
        if (keys.Count > 0) flush();
        return result.ToArray();

        bool include(Step step, int min, int max)
        {
            bool changed = false;
            foreach (int lane in step.Lanes)
                if (Left[lane] == left) changed |= keys.Add(lane);
            foreach (int lane in step.Inner)
                if (Left[lane] == left) changed |= inner.Add(lane);
            low = Math.Min(low, min);
            high = Math.Max(high, max);
            return changed;
        }

        void flush()
        {
            int[] previous = result.Count == 0 ? [] : result[^1].Lanes;
            int[] row = shape!;
            // Measure the hand's resting position, not the distance between
            // attacks. Reaching for an accidental alone never moves the hand.
            int shift = 0;
            if (previous.Length > 0)
            {
                int from = pitch(previous[0]), to = pitch(row[0]);
                shift = piano
                    ? Math.Sign(to - from) * Enumerable.Range(Math.Min(from, to), Math.Abs(to - from)).Count(p => !MidiKeyboardLayout.IsSharp(p))
                    : to - from;
            }
            // Aim at the first note of the new shape, even if its outer finger is resting.
            int target = first.Attacks.Where(l => Left[l] == left).MaxBy(l => Math.Sign(shift) * pitch(l));
            result.Add(new Position(first.Time, last, row, shift, target));
            keys.Clear();
            inner.Clear();
            shape = null;
            low = int.MaxValue;
            high = int.MinValue;
        }

        int[]? fit()
        {
            if (result.Count > 0)
            {
                var previous = result[^1].Lanes;
                if (keys.IsSubsetOf(previous) && previous.All(l => !sharp(l) || keys.Contains(l)) &&
                    !inner.Contains(previous[0]) && !inner.Contains(previous[^1]))
                    return previous;
            }
            // Complete the played notes with nearby white keys. Search only within
            // one hand span and never borrow a key from the other hand.
            int[] candidates = available.Where(l => pitch(l) >= high - span && pitch(l) <= low + span
                                                   && (!sharp(l) || keys.Contains(l))).ToArray();
            int[] row = new int[5];
            int[]? best = null;
            int bestCost = int.MaxValue;
            if (keys.Count <= 5) choose(0, 0);
            return best;

            void choose(int from, int slot)
            {
                if (slot < row.Length)
                {
                    for (int i = from; i <= candidates.Length - (row.Length - slot); i++)
                    {
                        row[slot] = candidates[i];
                        if (slot > 0 && pitch(row[slot]) - pitch(row[0]) > span) break;
                        choose(i + 1, slot + 1);
                        if (keys.Contains(candidates[i])) break; // Required keys cannot be skipped.
                    }
                    return;
                }
                if (pitch(row[^1]) < high || inner.Contains(row[0]) || inner.Contains(row[^1])) return;

                // Prefer even spacing and familiar C/F starts.
                int cost = low - pitch(row[0]);
                for (int i = 1; i < row.Length; i++)
                    cost += 20 * Math.Max(0, pitch(row[i]) - pitch(row[i - 1]) - 2);
                if (piano && pitch(row[0]) % 12 is not (0 or 5)) cost += 10;
                if (cost >= bestCost) return;
                bestCost = cost;
                best = (int[])row.Clone();
            }
        }

        // Wide chords can need a larger span. Include a resting key on
        // either side of any accidental used by an inner finger.
        int[] fallback()
        {
            var required = new HashSet<int>(keys);
            if (inner.Count > 0)
            {
                int firstPitch = inner.Min(pitch), lastPitch = inner.Max(pitch);
                int before = available.LastOrDefault(l => !sharp(l) && pitch(l) < firstPitch, -1);
                int after = available.FirstOrDefault(l => !sharp(l) && pitch(l) > lastPitch, -1);
                if (low >= firstPitch && before >= 0) required.Add(before);
                if (high <= lastPitch && after >= 0) required.Add(after);
            }
            return available.OrderBy(l => keys.Contains(l) ? 0 : required.Contains(l) ? 1 : 2)
                            .ThenBy(sharp).ThenBy(l => Math.Abs(2 * pitch(l) - low - high)).Take(5).OrderBy(pitch).ToArray();
        }
    }

    private int slotFor(int[] row, int index)
    {
        if (index < 0) return 0;
        // A sparse keyboard can start on a sharp. Leave the outside
        // position unused instead of colouring it as a thumb or little finger.
        int slot = index + (row.Length < 5 && black[row[0]] ? 2 : 1);
        return black[row[index]] && slot is 1 or 5 ? 0 : slot;
    }

    private static int positionAt(Position[] hand, double time)
    {
        int at = 0, upper = hand.Length;
        while (at + 1 < upper)
        {
            int middle = (at + upper) / 2;
            if (hand[middle].Time <= time) at = middle;
            else upper = middle;
        }
        return at;
    }

    private static int nextCue(Cue[] lane, double time)
    {
        int first = 0, end = lane.Length;
        while (first < end)
        {
            int mid = (first + end) / 2;
            if (lane[mid].Time < time) first = mid + 1;
            else end = mid;
        }
        return first;
    }

    internal int NoteSlot(int lane, double startTime, bool tail = false) =>
        Enabled ? (tail ? tails : slots).GetValueOrDefault((lane, startTime)) : 0;

    private const double approach_time = 1200;
    internal const double SlideDuration = 130;

    private void mark(int[] row, int index, double time, double arrival)
    {
        int slot = slotFor(row, index);
        if (slot == 0) return;
        int anchor = row[index];
        int lane = anchor;
        double amount = 0;
        if (cues[anchor] is { } notes)
        {
            int next = nextCue(notes, time);
            bool approaching = next < notes.Length && notes[next].Slot == slot && notes[next].Time - time <= approach_time;
            if (approaching)
            {
                lane = notes[next].Lane;
                amount = 1 - (notes[next].Time - time) / approach_time;
            }
            if (next > 0 && notes[next - 1].Slot == slot)
            {
                var previous = notes[next - 1];
                double sinceRelease = time - previous.EndTime;
                // Keep the glow on a tapped black key briefly, unless the same
                // finger already needs to move to its next note.
                // A legato change between a natural and its sharp needs the same
                // lead as a hand shift. Only anticipate this hand's next attack.
                bool moving = approaching && notes[next].Time == arrival && arrival - time <= SlideDuration;
                if ((sinceRelease < 0 && !moving) || (sinceRelease < 100 && lane == anchor && amount == 0))
                    lane = previous.Lane;
                if (lane == previous.Lane)
                    amount = Math.Max(amount, 1 - sinceRelease / 160);
            }
        }
        // A cue from the next shape can arrive while a chord is still held.
        if (lane != anchor && row.Contains(lane))
        {
            lane = anchor;
            amount = 0;
        }
        float t = (float)Math.Clamp(amount, 0, 1);
        Marks[lane] = new Mark(slot, t * t * (3 - 2 * t), arrival);
    }

    internal void UpdateMarks(double time)
    {
        Array.Clear(Marks);
        Array.Clear(Movements);
        if (!Enabled) return;
        for (int side = 0; side < hands.Length; side++)
        {
            var hand = hands[side];
            if (hand.Length == 0) continue;
            // Include the current attack. Stop Motion can stay on that exact
            // timestamp until the player presses the key.
            int next = Array.BinarySearch(attacks[side], time);
            if (next < 0) next = ~next;
            double arrival = next < attacks[side].Length ? attacks[side][next] : double.PositiveInfinity;
            int at = positionAt(hand, time);
            var current = hand[at];
            var upcoming = at + 1 < hand.Length ? hand[at + 1] : null;
            // Keep the cue visible through the slide, up to the actual attack.
            if (upcoming != null && upcoming.Shift != 0 && time >= current.Time && upcoming.Time - time <= lookAhead)
                Movements[side] = new Movement(upcoming.Target, upcoming.Shift,
                    Math.Max(current.Time, upcoming.Time - lookAhead), upcoming.Time);

            if (upcoming != null)
            {
                double remaining = upcoming.Time - time;
                bool legato = upcoming.Time == arrival && remaining <= SlideDuration;
                bool ready = time > current.Last && (remaining <= (lookAhead > 0 ? Math.Min(approach_time, lookAhead) : approach_time)
                                                     || (time > current.Last + 750 && remaining <= lookAhead));
                if (legato || ready) current = upcoming;
            }

            for (int i = 0; i < current.Lanes.Length; i++)
                mark(current.Lanes, i, time, arrival);
        }
    }
}
