using System;
using System.Linq;
using System.Text.Json;
using Commons.Music.Midi;
using NUnit.Framework;
using osu.Framework.Input.Events;
using osu.Framework.Input.States;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Piano;
using osuTK.Input;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class PianoPedalTest
{
    [Test]
    public void ProfilePreservesPedalSettingsAndRejectsSharedBindings()
    {
        var profile = PianoProfile.Default with { Pedal = PianoPedalMode.Guide, PedalKey = "F" };
        var saved = JsonSerializer.Deserialize<PianoProfile>(JsonSerializer.Serialize(profile))!;
        saved.Validate();
        Assert.That(saved.Pedal, Is.EqualTo(PianoPedalMode.Guide));
        Assert.That(saved.PedalKey, Is.EqualTo("F"));
        Assert.That(PianoProfile.Default.Pedal, Is.EqualTo(PianoPedalMode.Off));
        var conflict = profile with { Keys = [new PianoKey(60, "D", "F")] };
        Assert.Throws<ArgumentException>(() => conflict.Validate());
        (conflict with { PedalKey = null }).Validate();
    }

    [Test]
    public void ControllerTracksSustainPerChannelAcrossPackets()
    {
        var source = new PianoPedalInput.Controller();
        void send(params byte[] bytes) => source.Receive(null, new MidiReceivedEventArgs
        {
            Data = [0xff, .. bytes, 0x7f], Start = 1, Length = bytes.Length
        });
        send(0x90, 64, 127, 0xb0, 67, 127, 64, 63);
        Assert.That(source.Down, Is.False);
        send(64, 0xf8);
        send(64);
        Assert.That(source.Down, Is.True);
        send(0xb5, 64, 127, 0xb0, 64, 0);
        Assert.That(source.Down, Is.True);
        send(0xb5, 121, 0);
        Assert.That(source.Down, Is.False);
        send(0xb2, 64, 127, 64, 0);
        Assert.That(source.Down, Is.False);
    }

    [Test]
    public void KeyboardFallbackTracksOnlyTheConfiguredKeyAndResetsOnPause()
    {
        using var input = new PianoPedalInput(PianoProfile.Default with { Pedal = PianoPedalMode.Free });
        var state = new InputState();
        input.Update(null, true);
        Assert.That(input.Handle(new KeyDownEvent(state, Key.A, false)), Is.False);
        Assert.That(input.Down, Is.False);
        Assert.That(input.Handle(new KeyDownEvent(state, Key.Space, false)), Is.True);
        Assert.That(input.Down, Is.True);
        input.Handle(new KeyUpEvent(state, Key.Space));
        Assert.That(input.Down, Is.False);
        input.Handle(new KeyDownEvent(state, Key.Space, false));
        input.Update(null, false);
        input.Update(null, true);
        Assert.That(input.Down, Is.False);
        using var midi = new PianoPedalInput(PianoProfile.Default with { Pedal = PianoPedalMode.Guide, PedalKey = null });
        midi.Update(null, true);
        Assert.That(midi.Handle(new KeyDownEvent(state, Key.Space, false)), Is.False);
    }

    [Test]
    public void GuideGroupsArpeggiosAndReleasesBeforeNewChordsAndRests()
    {
        var map = new PianoBeatmap(PianoProfile.Default);
        foreach (var (time, lane) in new[] { (0, 0), (300, 4), (600, 7), (1200, 5), (1210, 9), (1220, 12), (4000, 4) })
            map.HitObjects.Add(new Note { StartTime = time, Column = lane });
        var original = map.HitObjects.ToArray();
        var guide = new PianoPedalGuide(map);
        Assert.That(guide.Spans.Length, Is.EqualTo(2));
        Assert.That(guide.Spans[0], Is.EqualTo(new PianoPedalGuide.Span(70, 1020)));
        Assert.That(guide.Spans[1].Release, Is.LessThan(2000));
        Assert.That(guide.FirstVisible(1300), Is.EqualTo(1));
        Assert.That(guide.FirstVisible(0), Is.Zero);
        Assert.That(map.HitObjects, Is.EqualTo(original));
        new PianoModAutoplayLeft().ApplyToBeatmap(map);
        Assert.That(new PianoPedalGuide(map).Spans, Is.Empty);
    }
}
