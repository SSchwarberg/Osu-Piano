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
