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
    internal const int ReferenceVelocity = 90;
    private readonly string tone;
    private readonly Func<byte?> readMidiVelocity;
    private readonly int[] pitches;
    private readonly (Sample Soft, Sample Normal, Sample Bright)[] keys;

    private readonly bool muteBackingTrack;

    public MusicXmlKeyboard(int[] pitches, Func<byte?> readMidiVelocity, string tone = "", bool muteBackingTrack = true)
    {
        this.tone = tone;
        this.muteBackingTrack = muteBackingTrack;
        this.pitches = pitches;
        keys = new (Sample, Sample, Sample)[pitches.Length];
        this.readMidiVelocity = readMidiVelocity;
        Depth = float.MinValue;
        RelativeSizeAxes = Axes.Both;
    }

    private readonly Dictionary<ManiaAction, (SampleChannel Channel, double Gain)> held = new();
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
        if ((uint)lane < keys.Length && !playbackDisabled.Value && !held.ContainsKey(e.Action))
        {
            int velocity = readMidiVelocity() ?? ReferenceVelocity;
            if (velocity == 0) return false;

            var key = keys[lane];
            var sample = velocity switch
            {
                <= 60 => key.Soft,
                <= ReferenceVelocity => key.Normal,
                _ => key.Bright
            };
            var channel = sample.GetChannel();
            // All three timbres are matched at the attack. Span 12 dB across audible MIDI velocities.
            double decibels = -12 * (127 - velocity) / 126d;
            held.Add(e.Action, (channel, Math.Pow(10, decibels / 20)));
            updateMix();
            channel.Play();
        }
        return false; // The same press still has to reach the mania judgement handler.
    }

    public void OnReleased(KeyBindingReleaseEvent<ManiaAction> e)
    {
        if (!held.Remove(e.Action, out var voice)) return;

        releasing.Add((voice.Channel, voice.Gain, Time.Current));
    }

    protected override void Update()
    {
        base.Update();
        if (held.Count > 0 || releasing.Count > 0) updateMix();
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

    private void stopVoices()
    {
        foreach (var voice in held.Values) voice.Channel.Stop();
        foreach (var voice in releasing) voice.Channel.Stop();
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
