using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Timing;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Scoring;

namespace osu.Game.Rulesets.Piano;

// A backwards seek reverts the playfield's judgements in reverse order,
// including the score, health, combo and accuracy changes.
internal sealed class PianoAdaptivePlayback
{
    private const double lead = 1000;
    private const double rewind_duration = 420;
    private const double pause_duration = 2000;
    private readonly PianoModAdaptiveLearning mod;
    private readonly bool[]? automatic;
    private readonly ManiaHitObject[] notes;
    private readonly List<(double PreviousEnd, double Next)> gaps = new();
    private readonly List<(double Note, double Played)> judgements = new();
    private readonly Dictionary<(int Lane, double End), double> holds = new();
    private double retryThrough = double.NegativeInfinity;
    private int attempts;
    private double checkpoint;
    private double rewindFrom;
    private double elapsed;
    internal double? ReferenceTime { get; private set; }
    internal bool Pending => mod.Retrying;
    internal int Countdown { get; private set; }
    internal PianoModStopMotion.Playback? Entry { get; private set; }

    internal PianoAdaptivePlayback(PianoBeatmap map, PianoModAdaptiveLearning mod)
    {
        this.mod = mod;
        mod.Retrying = false;
        automatic = map.AutoplayLanes;
        notes = map.HitObjects.OrderBy(n => n.StartTime).ToArray();
        double busyUntil = double.NegativeInfinity;
        foreach (var n in notes)
        {
            // Include the automatic hand so a restart never cuts a hold in half.
            if (n.StartTime > busyUntil) gaps.Add((busyUntil, n.StartTime));
            double end = n.StartTime;
            if (n is HoldNote hold)
            {
                end = hold.EndTime;
                holds[(n.Column, end)] = n.StartTime;
            }
            busyUntil = Math.Max(busyUntil, end);
        }
    }

    internal void Judge(Note note, HitResult result, double? playedAt = null)
    {
        if (Pending) return;
        if (playedAt.HasValue) judgements.Add((note.StartTime, playedAt.Value));
        if (Entry is { Finished: false } && note is not TailNote && automatic?[note.Column] != true) Entry.Judge(note);
        if (result != HitResult.Miss || automatic?[note.Column] == true || gaps.Count == 0) return;
        double start = note is TailNote ? holds.GetValueOrDefault((note.Column, note.StartTime), note.StartTime) : note.StartTime;
        // An earlier miss during the retry belongs to the same passage. Never
        // subtract the rewind length a second time from that earlier note.
        if (start > retryThrough)
        {
            retryThrough = note.StartTime + 1000;
            attempts = 0;
            checkpoint = findCheckpoint(start);
        }
        if (attempts >= mod.Retries.Value) return;
        attempts++;
        mod.Retrying = true;
        Entry = null;
    }

    private double findCheckpoint(double start)
    {
        double desired = Math.Max(gaps[0].Next - lead, start - 1000 * mod.RewindSeconds.Value);
        double target = gaps[0].Next - lead;
        double best = double.PositiveInfinity;
        for (int i = gaps.Count - 1; i >= 0; i--)
        {
            var (previous, next) = gaps[i];
            if (previous >= start - lead) continue;
            if (next < desired - best) break;
            // Leave room for a late release and a full second to read the next note.
            // If there is no nearby rest, prefer the widest local gap and wait
            // for the first manual chord there instead of restarting the whole song.
            double width = next - previous;
            bool fullLead = width >= lead + 220;
            double candidate = fullLead ? Math.Clamp(desired, previous + 220, next - lead) : previous + Math.Min(220, width / 2);
            if (candidate > start - lead) continue;
            double cost = Math.Abs(candidate - desired);
            if (!fullLead) cost += 2000 + lead - (next - candidate);
            if (cost >= best) continue;
            // Keep each note and its actual input on the same side of the seek.
            // Otherwise a late press can be undone behind us, or an early hit
            // can survive and leave the entry chord waiting forever.
            if (judgements.Any(j => j.Played == candidate || (j.Note < candidate) != (j.Played < candidate))) continue;
            best = cost;
            target = candidate;
        }
        return target;
    }

    // Elapsed time comes from the outer game clock. The song is stopped for
    // both the rewind and the countdown, including on maps with rate mods.
    internal bool Update(double gameplayTime, double elapsedMs, IAdjustableClock song, Action<double> seek, Action<double> reset)
    {
        if (!Pending) return false;
        if (ReferenceTime == null)
        {
            song.Stop();
            seek(checkpoint);
            rewindFrom = gameplayTime;
            elapsed = 0;
        }
        else
        {
            if (song.IsRunning)
            {
                // A manual pause and resume can restart the source during a retry.
                song.Stop();
                seek(checkpoint);
            }
            elapsed += Math.Max(0, elapsedMs);
        }

        if (Countdown == 0)
        {
            // Lazer rejects large steps as audio glitches. Keep the backwards
            // reference within its limit, even if a frame was dropped.
            double progress = Math.Min(1, elapsed / rewind_duration);
            ReferenceTime = Math.Max(gameplayTime - 350, checkpoint + (rewindFrom - checkpoint) * (1 - progress));
            if (progress < 1 || gameplayTime > checkpoint + 0.01) return true;
            judgements.RemoveAll(j => j.Played >= checkpoint);
            reset(checkpoint);
            elapsed = 0;
        }

        Countdown = (int)Math.Ceiling(Math.Max(0, pause_duration - elapsed) / 1000);
        if (Countdown > 0) return true;

        var entry = notes.SkipWhile(n => n.StartTime < checkpoint).TakeWhile(n => n.StartTime < checkpoint + lead)
                         .Where(n => automatic?[n.Column] != true).GroupBy(n => n.StartTime).FirstOrDefault();
        if (entry != null) Entry = new PianoModStopMotion.Playback(entry);
        ReferenceTime = null;
        mod.Retrying = false;
        song.Start();
        return false;
    }
}
