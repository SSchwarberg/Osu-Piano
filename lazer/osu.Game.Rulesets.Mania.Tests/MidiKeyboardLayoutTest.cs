using System;
using System.Linq;
using NUnit.Framework;
using osu.Game.Rulesets.Piano;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class MidiKeyboardLayoutTest
{
    [Test]
    public void EachPresetFitsIncludingTransposedSharpEndpoints()
    {
        foreach (int size in PianoProfile.PresetSizes)
        {
            for (int first = 21; first + size - 1 <= 108; first++)
            {
                int[] pitches = new PianoProfile(Guid.NewGuid(), "MIDI", PianoProfile.MidiRange(first, first + size - 1), true).Notes;
                var stage = new MidiKeyboardLayout(pitches);
                var firstKey = stage.GetColumn(0);
                var lastKey = stage.GetColumn(size - 1);
                Assert.That(firstKey.X, Is.EqualTo(0).Within(0.001));
                Assert.That(lastKey.X + lastKey.Width, Is.EqualTo(stage.Width).Within(0.001));
                float? previousWhiteEnd = null;
                float? whiteWidth = null;

                for (int i = 0; i < size; i++)
                {
                    var key = stage.GetColumn(i);
                    bool sharp = pitches[i] % 12 is 1 or 3 or 6 or 8 or 10;
                    if (sharp)
                    {
                        var neighbour = stage.GetColumn(i == 0 ? 1 : i - 1);
                        Assert.That(key.Width, Is.LessThan(neighbour.Width));
                        Assert.That(key.Depth, Is.LessThan(neighbour.Depth));
                        float boundary = i == 0 ? neighbour.X : neighbour.X + neighbour.Width;
                        Assert.That(key.X + key.Width / 2, Is.EqualTo(boundary).Within(0.001));
                    }
                    else
                    {
                        whiteWidth ??= key.Width;
                        Assert.That(key.Width, Is.EqualTo(whiteWidth.Value));
                        if (previousWhiteEnd.HasValue)
                            Assert.That(key.X, Is.EqualTo(previousWhiteEnd.Value).Within(0.001));
                        previousWhiteEnd = key.X + key.Width;
                    }
                }

                Assert.That(stage.KeyHeight, Is.EqualTo(Math.Min(164, 5 * whiteWidth!.Value)).Within(0.001));
                Assert.That(stage.SharpHeight, Is.EqualTo(0.65f * stage.KeyHeight).Within(0.001));
            }
        }
    }

    [TestCase(new[] { 36, 86, 87 }, 0.5f)]
    [TestCase(new[] { 60, 61 }, 0.5f)]
    [TestCase(new[] { 61 }, 1f)]
    [TestCase(new[] { 61, 62 }, 0f)]
    public void DecorativeIvoryFillsOnlyTheUncoveredRightEdge(int[] pitches, float fraction)
    {
        var layout = new MidiKeyboardLayout(pitches);
        Assert.That(layout.RightEdgeFillFraction, Is.EqualTo(fraction));
        Assert.That(layout.Columns, Is.EqualTo(pitches.Length));
        if (fraction == 0) return;

        float start = layout.Width - layout.ForPitch(pitches[^1]).Width * fraction;
        float naturalEnd = 0;
        if (pitches.Length > 1)
        {
            var natural = layout.ForPitch(pitches[^1] - 1);
            naturalEnd = natural.X + natural.Width;
        }
        Assert.That(start, Is.EqualTo(naturalEnd).Within(0.001));
    }

    [Test]
    public void OnlyMidiLayoutsUseTheOverlappingStage()
    {
        var profile = new PianoProfile(Guid.NewGuid(), "25 keys", PianoProfile.MidiPreset(25), true);
        Assert.That(new PianoBeatmap(profile).Stages[0], Is.TypeOf<MidiKeyboardLayout>());
        var custom = profile with { MidiPresetLayout = false, Keys = [new(61, "D", "A"), new(63, "F"), new(72, "J")] };
        foreach (var shape in new[] { PianoLayout.Circles, PianoLayout.Rectangles })
            Assert.That(new PianoBeatmap(custom with { CustomLayout = shape }).Stages[0], Is.Not.InstanceOf<MidiKeyboardLayout>());
        var midi = custom with { CustomLayout = PianoLayout.Midi };
        var restored = System.Text.Json.JsonSerializer.Deserialize<PianoProfile>(System.Text.Json.JsonSerializer.Serialize(midi))!;
        restored.Validate();
        Assert.That(restored.Keys, Is.EqualTo(midi.Keys));
        Assert.That(restored.Layout, Is.EqualTo(PianoLayout.Midi));
        var sparse = (MidiKeyboardLayout)new PianoBeatmap(restored).Stages[0];
        var full = new MidiKeyboardLayout(Enumerable.Range(61, 12).ToArray());
        Assert.That(sparse.Columns, Is.EqualTo(3));
        Assert.That(sparse.Width, Is.EqualTo(full.Width));
        Assert.That(sparse.GetColumn(1), Is.EqualTo(full.GetColumn(2)));
        Assert.That(sparse.GetColumn(2), Is.EqualTo(full.GetColumn(11)));
        Assert.Throws<ArgumentException>(() => (midi with { Keys = [new(61, "D", "F"), new(63, "F")] }).Validate());
    }
}
