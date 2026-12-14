using NUnit.Framework;
using osu.Framework.Audio;
using osu.Framework.Bindables;
using osu.Framework.Input.Events;
using osu.Framework.Input.States;
using osu.Framework.Timing;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.ControlPoints;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mania.Objects.Drawables;
using osu.Game.Rulesets.Piano;
using osu.Game.Rulesets.Scoring;
using osu.Game.Screens.Play;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class PianoStopMotionTest
{
    [Test]
    public void DelayedChordPressesUseFrozenJudgementTime()
    {
        var first = new Note { StartTime = 100, Column = 0 };
        var second = new Note { StartTime = 100, Column = 1 };
        var playback = new PianoModStopMotion.Playback([first, second]);
        var raw = new ManualClock { CurrentTime = 103 };
        var reference = new GameplayReference(raw);
        var clock = new PianoModStopMotion.JudgementClock(reference, playback.LimitTime);
        var audio = new StopwatchClock();
        audio.Seek(103);
        audio.Start();
        int seeks = 0;
        void seek(double time)
        {
            seeks++;
            audio.Seek(time);
        }
        playback.Update(audio, seek, false);

        foreach (var note in new[] { first, second })
        {
            // A seek can report a position just before the target. Time may also
            // advance on a separate input clock while the player is deciding.
            foreach (double inputTime in new[] { 98d, 3100d })
            {
                raw.CurrentTime = inputTime;
                reference.ProcessFrame();
                Assert.That(clock.CurrentTime, Is.EqualTo(100));
                Assert.That(clock.IsRewinding, Is.False);
            }

            note.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty());
            using var drawable = new SilentNote(note) { Clock = clock };
            drawable.SetLane(note.Column);
            Assert.That(drawable.OnPressed(press(note.Column + 1)), Is.False);
            Assert.That(drawable.OnPressed(press(note.Column)), Is.True);
            Assert.That(drawable.Result.Type, Is.EqualTo(HitResult.Perfect));
            playback.Judge(note);
            playback.Update(audio, seek, false);
            Assert.That(audio.IsRunning, Is.EqualTo(note == second));
        }
        Assert.That(seeks, Is.EqualTo(1));
    }

    [Test]
    public void CompletingWhileWaitingReleasesAudioAndJudgementTime()
    {
        var playback = new PianoModStopMotion.Playback([new Note { StartTime = 100 }]);
        var audio = new StopwatchClock();
        void seek(double time) => audio.Seek(time);
        audio.Seek(110);
        audio.Start();
        playback.Update(audio, seek, false);
        Assert.That(audio.IsRunning, Is.False);
        playback.Update(audio, seek, true);
        Assert.That(audio.IsRunning, Is.True);
        Assert.That(playback.LimitTime(200), Is.EqualTo(200));
    }

    private static KeyBindingPressEvent<ManiaAction> press(int lane) => new(new InputState(), (ManiaAction)lane);

    private partial class SilentNote(Note note) : DrawableNote(note)
    {
        public void SetLane(int lane) => ((Bindable<ManiaAction>)Action).Value = (ManiaAction)lane;
        public override void PlaySamples() { }
    }

    private class GameplayReference(ManualClock source) : FramedClock(source), IGameplayClock
    {
        public double StartTime => 0;
        public double GameplayStartTime => 0;
        public IAdjustableAudioComponent AdjustmentsFromMods { get; } = new AudioAdjustments();
        public IBindable<bool> IsPaused { get; } = new BindableBool();
        public bool IsRewinding => ElapsedFrameTime < 0;
    }
}
