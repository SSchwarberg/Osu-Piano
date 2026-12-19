using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Game.Audio;
using osu.Game.Rulesets.Mania;
using osu.Game.Screens.Play;

namespace osu.Game.Rulesets.Piano;

internal partial class MusicXmlKeyboard : Drawable, IKeyBindingHandler<ManiaAction>
{
    internal const double BackingGain = 0.65;
    private readonly PianoBackingNote[] backing;
    private int nextBacking;
    private double lastTime = double.NegativeInfinity;
    internal const int ReferenceVelocity = 90;
    private readonly string tone;
    private readonly Func<byte?> readMidiVelocity;
    private readonly int[] pitches;
    private readonly (Sample Soft, Sample Normal, Sample Bright)[] keys;

    private readonly bool muteBackingTrack;
    internal PianoPedalInput? Pedal { get; set; }
    internal bool[]? AutomaticLanes { get; set; }
    internal bool PedalOnly { get; init; }
    private readonly HashSet<int> sustained = new();
    internal bool Sustaining(int lane) => sustained.Contains(lane);
    internal int SustainedCount => sustained.Count;

    public MusicXmlKeyboard(int[] pitches, Func<byte?> readMidiVelocity, string tone = "", bool muteBackingTrack = true, PianoBackingNote[]? backing = null)
    {
        this.backing = backing ?? [];
        this.tone = tone;
        this.muteBackingTrack = muteBackingTrack;
        this.pitches = pitches;
        keys = new (Sample, Sample, Sample)[pitches.Length];
        this.readMidiVelocity = readMidiVelocity;
        Depth = float.MinValue;
        RelativeSizeAxes = Axes.Both;
    }

    private readonly Dictionary<(int Lane, bool Automatic), (SampleChannel Channel, double Gain, double End)> held = new();
    private readonly List<(SampleChannel Channel, double Volume, double Time)> releasing = new();
    private readonly IBindable<bool> playbackDisabled = new BindableBool();
    private readonly BindableDouble silent = new(0);

    [Resolved(canBeNull: true)]
    private IGameplayClock? gameplayClock { get; set; }

    [Resolved(canBeNull: true)]
    private osu.Game.Screens.Edit.EditorClock? editorClock { get; set; }

    private IAdjustableAudioComponent? trackAdjustments => gameplayClock?.AdjustmentsFromMods ?? editorClock?.AudioAdjustments;

    [BackgroundDependencyLoader(true)]
    private void load(ISampleStore samples, ISamplePlaybackDisabler? disabler)
    {
        if (disabler != null)
            playbackDisabled.BindTo(disabler.SamplePlaybackDisabled);

        for (int lane = 0; lane < keys.Length; lane++)
        {
            string file = $"key{pitches[lane]}.ogg";
            if (tone.Length > 0)
            {
                var sample = samples.Get($"Piano/{tone}/{file}");
                keys[lane] = (sample, sample, sample);
                continue;
            }
            keys[lane] = (samples.Get($"Piano/soft/{file}"), samples.Get($"Piano/{file}"), samples.Get($"Piano/bright/{file}"));
        }
    }

    protected override void LoadComplete()
    {
        base.LoadComplete();
        playbackDisabled.BindValueChanged(change =>
        {
            if (change.NewValue) stopVoices();
        });
        if (muteBackingTrack) trackAdjustments?.AddAdjustment(AdjustableProperty.Volume, silent);
    }

    public bool OnPressed(KeyBindingPressEvent<ManiaAction> e)
    {
        int lane = (int)e.Action;
        if ((uint)lane >= keys.Length) return false;
        if (PedalOnly && (Pedal?.Enabled != true || AutomaticLanes?[lane] == true)) return false;
        if (!playbackDisabled.Value && (!held.ContainsKey((lane, false)) || Sustaining(lane)))
        {
            int velocity = readMidiVelocity() ?? ReferenceVelocity;
            if (velocity == 0) return false;

            // Re-striking a ringing note starts a fresh attack on that key.
            if (Sustaining(lane)) release((lane, false));
            var key = keys[lane];
            var sample = velocity switch
            {
                <= 60 => key.Soft,
                <= ReferenceVelocity => key.Normal,
                _ => key.Bright
            };
            var channel = sample.GetChannel();
            // All three timbres are matched at the attack. Span 12 dB across audible MIDI velocities.
            held.Add((lane, false), (channel, velocityGain(velocity), sample.Length > 0 ? Time.Current + sample.Length : double.PositiveInfinity));
            updateMix();
            channel.Play();
        }
        return false; // The same press still has to reach the mania judgement handler.
    }

    private static double velocityGain(int velocity) => Math.Pow(10, -12 * (127 - velocity) / 126d / 20);

    public void OnReleased(KeyBindingReleaseEvent<ManiaAction> e)
    {
        int lane = (int)e.Action;
        // Only defer the audio damper. Mania receives the original release,
        // including the end of a hold, at its actual input time.
        if (Pedal?.Down == true && held.ContainsKey((lane, false)) && AutomaticLanes?[lane] != true)
            sustained.Add(lane);
        else
            release((lane, false));
    }

    private void updateSustain()
    {
        if (sustained.Count == 0) return;
        bool down = Pedal?.Down == true;
        foreach (int lane in sustained)
        {
            var voice = held[(lane, false)];
            if (down && Time.Current < voice.End && !(voice.Channel.Played && !voice.Channel.Playing)) continue;
            release((lane, false));
        }
    }

    private void release((int Lane, bool Automatic) key)
    {
        if (!held.Remove(key, out var voice)) return;

        if (!key.Automatic) sustained.Remove(key.Lane);
        releasing.Add((voice.Channel, voice.Gain, Time.Current));
    }

    protected override void Update()
    {
        base.Update();
        if (Retrying)
        {
            stopVoices();
            nextBacking = 0;
            return;
        }
        if (Pedal != null)
        {
            if (gameplayClock?.IsPaused.Value == true || gameplayClock?.IsRewinding == true)
            {
                stopVoices();
                nextBacking = 0;
                return;
            }
            updateSustain();
        }
        if (backing.Length > 0) updateBacking();
        if (held.Count > 0 || releasing.Count > 0) updateMix();
    }

    private void updateBacking()
    {
        double now = Time.Current;
        if (playbackDisabled.Value || gameplayClock?.IsPaused.Value == true || gameplayClock?.IsRewinding == true ||
            editorClock?.IsRunning == false || now < lastTime)
        {
            if (nextBacking > 0)
            {
                for (int lane = 0; lane < keys.Length; lane++)
                    if (held.Remove((lane, true), out var voice)) voice.Channel.Stop();
                nextBacking = 0;
            }
            lastTime = now;
            return;
        }

        lastTime = now;
        foreach (var (key, voice) in held)
            if (key.Automatic && voice.End <= now) release(key);

        // Skip elapsed notes on seek. A backing voice never sends an input event,
        // even if the player is pressing the very same key.
        while (nextBacking < backing.Length && backing[nextBacking].Start <= now)
        {
            var note = backing[nextBacking++];
            if (note.End <= now) continue;
            int lane = Array.IndexOf(pitches, note.Pitch);
            if (lane < 0) continue;
            release((lane, true));
            var channel = keys[lane].Normal.GetChannel();
            double gain = BackingGain * velocityGain(ReferenceVelocity);
            held.Add((lane, true), (channel, gain, note.End));
            updateMix();
            channel.Play();
        }
    }

    private void updateMix()
    {
        // Reserve headroom in proportion to the strength of the sounding voices.
        // Quiet notes and fading dampers contribute less than a fresh forte attack.
        double power = 0;
        foreach (var voice in held.Values) power += voice.Gain * voice.Gain;
        for (int i = releasing.Count - 1; i >= 0; i--)
        {
            var (channel, volume, start) = releasing[i];
            double remaining = 1 - (Time.Current - start) / 130;
            if (remaining is > 0 and <= 1)
            {
                double gain = volume * remaining * remaining;
                power += gain * gain;
            }
            else
            {
                channel.Stop();
                releasing.RemoveAt(i);
            }
        }

        double level = PianoProfiles.Current.StrikeVolumePercent / 100d;
        double mixGain = level / Math.Sqrt(Math.Max(1, power * level * level));
        foreach (var voice in held.Values) voice.Channel.Volume.Value = voice.Gain * mixGain;
        foreach (var (channel, volume, start) in releasing)
        {
            double remaining = 1 - (Time.Current - start) / 130;
            channel.Volume.Value = volume * remaining * remaining * mixGain;
        }
    }

    internal bool Retrying { get; set; }

    private void stopVoices()
    {
        foreach (var voice in held.Values) voice.Channel.Stop();
        foreach (var voice in releasing) voice.Channel.Stop();
        sustained.Clear();
        held.Clear();
        releasing.Clear();
    }

    protected override void Dispose(bool isDisposing)
    {
        if (isDisposing)
        {
            stopVoices();
            if (muteBackingTrack) trackAdjustments?.RemoveAdjustment(AdjustableProperty.Volume, silent);
        }
        base.Dispose(isDisposing);
    }
}
