using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using osu.Game.Beatmaps;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Rulesets.Mania.Beatmaps;
using osu.Game.Rulesets.Mania.Mods;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mania.Replays;
using osu.Game.Rulesets.Piano;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class PianoOnlineReplayTest
{
    [Test]
    public void TrainingUploadPreservesScoreSettingsAndBaseForServerValidation()
    {
        var piano = new PianoRuleset();
        var map = new PianoBeatmap(PianoProfile.Default);
        map.BeatmapInfo.Ruleset = piano.RulesetInfo;
        var score = new Score { ScoreInfo = new ScoreInfo(map.BeatmapInfo, piano.RulesetInfo)
        {
            User = new APIUser { Username = "Piano" },
            Mods = [new PianoModHandPositionPreview { ShowFingers = { Value = false }, LookAhead = { Value = 4 } }, new PianoModRewind(), new PianoModStopMotion()],
            TotalScore = 50000, TotalScoreWithoutMods = 800000
        }};
        score.ScoreInfo.Statistics[HitResult.Perfect] = 1;
        score.Replay.Frames = [new ManiaReplayFrame(100, ManiaAction.Key1), new ManiaReplayFrame(200)];
        var payload = PianoSubmission.Capture(score, map.Profile.Notes);
        var item = PianoPending.Create(payload, new PianoSharing(101, "https://example.org/v1/", System.Guid.NewGuid()));
        var wire = JsonSerializer.SerializeToElement(item.Summary, PianoOnline.Wire);
        Assert.That(wire.GetProperty("total").GetInt64(), Is.EqualTo(50000));
        Assert.That(wire.GetProperty("unmodifiedTotal").GetInt64(), Is.EqualTo(800000));
        var replay = payload.CreateScore(map.BeatmapInfo, piano.RulesetInfo, 0);
        Assert.That(replay.ScoreInfo.Mods.OfType<PianoModHandPositionPreview>().Single().ShowFingers.Value, Is.False);
        Assert.That(replay.ScoreInfo.Mods.OfType<PianoModHandPositionPreview>().Single().LookAhead.Value, Is.EqualTo(4));
        Assert.That(replay.ScoreInfo.Mods.OfType<PianoModRewind>().Single().Acronym, Is.EqualTo("RW"));
        Assert.That(replay.ScoreInfo.PP, Is.Zero);
        score.ScoreInfo.Mods = [new PianoModHandPositionPreview()];
        Assert.That(PianoSubmission.Capture(score, map.Profile.Notes).UnmodifiedTotal, Is.Null);
    }

    [Test]
    public void ReplayRestoresUpperLanesAndConversionProfile()
    {
        var piano = new PianoRuleset();
        var map = new ManiaBeatmap(new StageDefinition(4));
        map.BeatmapInfo.Ruleset = new ManiaRuleset().RulesetInfo;
        map.HitObjects.Add(new Note { Column = 0, StartTime = 100 });
        map.HitObjects.Add(new Note { Column = 3, StartTime = 200 });
        var score = new Score { ScoreInfo = new ScoreInfo(map.BeatmapInfo, piano.RulesetInfo) };
        score.ScoreInfo.User = new APIUser { Username = "Piano" };
        score.ScoreInfo.Mods = [new ManiaModDoubleTime()];
        score.ScoreInfo.Statistics[HitResult.Perfect] = 2;
        score.Replay.Frames = [new ManiaReplayFrame(100, (ManiaAction)0, (ManiaAction)87), new ManiaReplayFrame(200)];

        var notes = Enumerable.Range(21, 88).ToArray();
        var payload = PianoSubmission.Capture(score, notes);
        var json = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web);
        var decoded = JsonSerializer.Deserialize<PianoSubmission>(json, JsonSerializerOptions.Web)!;
        var replay = decoded.CreateScore(map.BeatmapInfo, piano.RulesetInfo, 10);

        Assert.That(((ManiaReplayFrame)replay.Replay.Frames[0]).Actions, Is.EqualTo(new ManiaAction[] { 0, (ManiaAction)87 }));
        Assert.That(((ManiaReplayFrame)replay.Replay.Frames[1]).Actions, Is.Empty);
        Assert.That(replay.ScoreInfo.Mods.OfType<ManiaModDoubleTime>().Count(), Is.EqualTo(1));
        var working = new FlatWorkingBeatmap(map);
        var converted = (PianoBeatmap)working.GetPlayableBeatmap(piano.RulesetInfo, replay.ScoreInfo.Mods);
        Assert.That(converted.Profile.Notes, Is.EqualTo(notes));
        Assert.That(piano.CreateDifficultyCalculator(working).Calculate(replay.ScoreInfo.Mods).StarRating, Is.GreaterThan(0));
    }
}
