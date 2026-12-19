using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Framework.Timing;
using osu.Framework.Audio;
using osu.Framework.Bindables;
using osu.Game.Screens.Play;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.UI;

namespace osu.Game.Rulesets.Piano;

public sealed class PianoModStopMotion : PianoModTraining, IApplicableToDrawableRuleset<ManiaHitObject>
{
    public override string Name => "Stop Motion";
    public override string Acronym => "SM";
    public override LocalisableString Description => "The song waits at each note or chord until you play it.";
    public override IconUsage? Icon => FontAwesome.Solid.StepForward;

    public void ApplyToDrawableRuleset(DrawableRuleset<ManiaHitObject> drawableRuleset)
    {
        var piano = (DrawablePianoRuleset)drawableRuleset;
        var map = (PianoBeatmap)piano.Beatmap;
        var playback = new Playback(map.HitObjects, map.AutoplayLanes);
        piano.StopMotion = playback;
        piano.NewResult += result =>
        {
            if (result.HitObject is Note note) playback.Judge(note);
        };
    }

    // Mania judges and records inputs on its frame-stable clock. Pin its reference time
    // as well as the audio, so device latency or a correcting seek cannot rewind a waiting note.
    internal sealed class JudgementClock(IGameplayClock source, Func<double, double> limit) : IGameplayClock
    {
        public double CurrentTime => limit(source.CurrentTime);
        public double ElapsedFrameTime => CurrentTime - limit(source.CurrentTime - source.ElapsedFrameTime);
        public FrameTimeInfo TimeInfo => new() { Current = CurrentTime, Elapsed = ElapsedFrameTime };
        public double FramesPerSecond => source.FramesPerSecond;
        public bool IsRunning => source.IsRunning;
        public double Rate => source.Rate;
        public double StartTime => source.StartTime;
        public double GameplayStartTime => source.GameplayStartTime;
        public bool IsRewinding => ElapsedFrameTime < 0;
        public IBindable<bool> IsPaused => source.IsPaused;
        public IAdjustableAudioComponent AdjustmentsFromMods => source.AdjustmentsFromMods;
        public void ProcessFrame() { }
    }

    internal sealed class Playback(IEnumerable<ManiaHitObject> objects, bool[]? autoplay = null)
    {
        // The hold head receives the press judgement. The body and tail don't require a new press.
        private readonly Note[] attacks = objects.Where(obj => autoplay?[obj.Column] != true)
                                                .Select(obj => obj is HoldNote hold ? hold.Head : obj as Note)
                                                .OfType<Note>().OrderBy(note => note.StartTime).ToArray();
        private readonly HashSet<Note> judged = new();
        private int next;
        private double? waitingAt;

        internal bool Finished => next == attacks.Length;

        private double resumeTime = double.NegativeInfinity;

        public double LimitTime(double sourceTime)
        {
            double time = Math.Max(sourceTime, resumeTime);
            return waitingAt ?? (next < attacks.Length ? Math.Min(time, attacks[next].StartTime) : time);
        }

        public void Rewind(double time)
        {
            judged.Clear();
            waitingAt = null;
            resumeTime = double.NegativeInfinity;
            while (next > 0 && attacks[next - 1].StartTime >= time) next--;
        }

        public void Judge(Note note)
        {
            if (note is not TailNote && autoplay?[note.Column] != true) judged.Add(note);
        }

        public void Update(IAdjustableClock clock, Action<double> seekGameplayClock, bool completed)
        {
            if (completed) next = attacks.Length;
            while (next < attacks.Length && judged.Remove(attacks[next])) next++;
            double? target = next < attacks.Length ? attacks[next].StartTime : null;

            if (target.HasValue && (waitingAt == target || clock.CurrentTime >= target.Value))
            {
                // Freeze the song clock while leaving the player's normal input processing active.
                if (clock.IsRunning)
                {
                    clock.Stop();
                    // The master clock resets its playback-rate measurement on an intentional seek.
                    seekGameplayClock(target.Value);
                    waitingAt = target;
                }
            }
            else if (waitingAt.HasValue)
            {
                resumeTime = waitingAt.Value;
                clock.Start();
                waitingAt = null;
            }
        }
    }
}
