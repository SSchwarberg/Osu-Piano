using System;
using System.Text.Json;
using NUnit.Framework;
using osu.Game.Rulesets.Piano;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class PianoPrivacyTest
{
    private static readonly PianoSharing grant = new(101, "https://example.org/v1/", Guid.NewGuid());
    private static readonly PianoSubmission play = new(Guid.NewGuid(), new string('a', 64), "Player", 100, 1, 2,
        DateTimeOffset.UtcNow, "[]", [60, 65], [2, 0, 0, 0, 0, 0], [new PianoFrame(-100, [0]), new PianoFrame(200, [])], 2);

    [Test]
    public void GrantIsBoundToOneAccountAndServer()
    {
        Assert.That(grant.AppliesTo(101, grant.Server), Is.True);
        Assert.That(grant.AppliesTo(1, grant.Server), Is.False);
        Assert.That(grant.AppliesTo(102, grant.Server), Is.False);
        Assert.That(grant.AppliesTo(101, "https://other.example.org/v1/"), Is.False);
        Assert.That((grant with { Session = Guid.Empty }).AppliesTo(101, grant.Server), Is.False);
        Assert.That(grant.Live || grant.Replays, Is.False);
    }

    [Test]
    public void LegacyProfileCannotGrantPermission()
    {
        var old = JsonSerializer.Deserialize<PianoSharing>("""{"OfflineMode":false}""")!;
        Assert.That(old.AppliesTo(101, grant.Server), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SummaryOmitsReplayData(bool share)
    {
        var item = PianoPending.Create(play, grant with { ReplaySession = share ? Guid.NewGuid() : Guid.Empty });
        var wire = JsonSerializer.SerializeToElement(item.Summary, PianoOnline.Wire);
        Assert.That(wire.GetProperty("elapsedMs").GetDouble(), Is.EqualTo(200));
        Assert.That(wire.GetProperty("keyCount").GetInt32(), Is.EqualTo(2));
        foreach (var key in new[] { "replay", "chart", "frames", "pitches", "replaySession", "middleKeyOnRight" })
            Assert.That(wire.TryGetProperty(key, out _), Is.False, key);
        Assert.That(item.Recording != null, Is.EqualTo(share));
        Assert.That(wire.TryGetProperty("replayKey", out _), Is.EqualTo(share));
    }

    [Test]
    public void ReplayRequiresServerRequestAndUninterruptedPermission()
    {
        var enabled = grant with { ReplaySession = Guid.NewGuid() };
        var requested = new PianoPerformance(1, true);
        var item = PianoPending.Create(play, enabled);
        Assert.That(item.RequestedReplay(requested, enabled), Is.Not.Null);
        Assert.That(item.RequestedReplay(new PianoPerformance(1), enabled), Is.Null);
        Assert.That(item.RequestedReplay(requested, null), Is.Null);
        Assert.That(item.RequestedReplay(requested, grant), Is.Null);
        Assert.That(item.RequestedReplay(requested, enabled with { ReplaySession = Guid.NewGuid() }), Is.Null);
        Assert.That(PianoPending.Create(play, grant).RequestedReplay(requested, enabled), Is.Null);
    }
}
