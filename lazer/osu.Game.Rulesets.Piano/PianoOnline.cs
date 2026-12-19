using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Logging;
using osu.Game.Beatmaps;
using osu.Game.Extensions;
using osu.Game.Online.API;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Mania.Replays;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;

namespace osu.Game.Rulesets.Piano;

internal sealed record PianoFrame(double Time, int[] Lanes);
internal sealed record PianoRanking(Guid Id, string Player, long Total, double Accuracy, double Pp, int Combo, DateTimeOffset Date,
                                    int[] Hits, string ModsJson, string? Country, int? UserId, bool? HasReplay, string? NameColor = null);
internal sealed record PianoPerformance(double Pp, bool NeedsReplay = false);
internal sealed record PianoReplay(int[] Pitches, PianoFrame[] Frames, bool MiddleKeyOnRight, bool SpaceRepeats, bool PreferWhiteKeys);
internal sealed record PianoSummary(Guid Id, string Map, string Player, long Total, double Accuracy, int Combo, DateTimeOffset Date,
                                    string ModsJson, int KeyCount, int[] Hits, double ElapsedMs, double Stars, bool Native,
                                    bool SourceLoved, int? SourceOnlineId, bool? SourceRanked, string? ReplayKey)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? UnmodifiedTotal { get; init; }
    public byte[]? Chart { get; init; }
    public PianoReplay? Replay { get; init; }
}

internal sealed record PianoPending(PianoSummary Summary, Guid ReplaySession, PianoReplay? Recording)
{
    public static PianoPending Create(PianoSubmission play, PianoSharing grant)
    {
        double elapsed = Math.Max(0, play.Frames[^1].Time - Math.Max(0, play.Frames[0].Time));
        var summary = new PianoSummary(play.Id, play.Map, play.Player, play.Total, play.Accuracy, play.Combo, play.Date,
            play.ModsJson, play.Pitches.Length, play.Hits, elapsed, play.Stars, play.Native == true,
            play.SourceLoved, play.SourceOnlineId, play.SourceRanked, grant.Replays ? Guid.NewGuid().ToString("N") : null)
        {
            UnmodifiedTotal = play.UnmodifiedTotal
        };
        return new PianoPending(summary, grant.ReplaySession, grant.Replays
            ? new PianoReplay(play.Pitches, play.Frames, play.MiddleKeyOnRight, play.SpaceRepeats, play.PreferWhiteKeys) : null);
    }

    public PianoReplay? RequestedReplay(PianoPerformance result, PianoSharing? grant) =>
        result.NeedsReplay && grant is { Replays: true } && grant.ReplaySession == ReplaySession ? Recording : null;
}

internal sealed record PianoSubmission(Guid Id, string Map, string Player, long Total, double Accuracy, int Combo,
                                       DateTimeOffset Date, string ModsJson, int[] Pitches, int[] Hits, PianoFrame[] Frames, double Stars)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? UnmodifiedTotal { get; init; }
    public bool MiddleKeyOnRight { get; init; }
    public bool SpaceRepeats { get; init; }
    public bool PreferWhiteKeys { get; init; }
    public bool? Native { get; init; }
    public bool SourceLoved { get; init; }
    public int? SourceOnlineId { get; init; }
    public bool? SourceRanked { get; init; }
    internal static readonly HitResult[] Judgements = [HitResult.Perfect, HitResult.Great, HitResult.Good, HitResult.Ok, HitResult.Meh, HitResult.Miss];

    public static PianoSubmission Capture(Score score, int[] pitches)
    {
        var info = score.ScoreInfo;
        var frames = new List<PianoFrame>();
        foreach (var frame in score.Replay.Frames.Cast<ManiaReplayFrame>())
        {
            if (frames.Count == 0 || !frame.Actions.Select(a => (int)a).SequenceEqual(frames[^1].Lanes))
                frames.Add(new PianoFrame(frame.Time, frame.Actions.Select(a => (int)a).ToArray()));
        }

        if (frames.Count > 0 && frames[^1].Time < score.Replay.Frames[^1].Time)
            frames.Add(frames[^1] with { Time = score.Replay.Frames[^1].Time });

        return new PianoSubmission(info.ID, info.BeatmapHash, string.IsNullOrWhiteSpace(info.User.Username) ? "Guest" : info.User.Username,
            info.TotalScore, info.Accuracy, info.MaxCombo, DateTimeOffset.UtcNow, info.ModsJson, pitches,
            Judgements.Select(j => info.Statistics.GetValueOrDefault(j)).ToArray(), frames.ToArray(), 0)
        {
            PreferWhiteKeys = true, MiddleKeyOnRight = true, SpaceRepeats = true,
            // Total already includes every mod. Let the server check the training ceiling once.
            UnmodifiedTotal = info.Mods.Any(m => m is PianoModTraining { Ranked: false } or PianoModPedalChallenge) ? info.TotalScoreWithoutMods : null
        };
    }

    public PianoReplayLayout LayoutMod() => new() { SpaceRepeats = { Value = SpaceRepeats }, Pitches = { Value = string.Join(',', Pitches) }, PreferWhiteKeys = { Value = PreferWhiteKeys }, MiddleKeyOnRight = { Value = MiddleKeyOnRight } };

    public Score CreateScore(BeatmapInfo map, RulesetInfo ruleset, double pp)
    {
        var info = new ScoreInfo(map, ruleset)
        {
            ID = Id, User = new APIUser { Username = Player }, TotalScore = Total, TotalScoreWithoutMods = UnmodifiedTotal ?? 0, Accuracy = Accuracy,
            MaxCombo = Combo, Date = Date, PP = pp, ModsJson = ModsJson,
            Statistics = Judgements.Zip(Hits).ToDictionary(pair => pair.First, pair => pair.Second)
        };
        info.Mods = [.. info.Mods, LayoutMod()];
        return new Score
        {
            ScoreInfo = info,
            Replay = { Frames = [.. Frames.Select(f => new ManiaReplayFrame(f.Time, f.Lanes.Select(l => (ManiaAction)l).ToArray()))] }
        };
    }
}

internal static class PianoOnline
{
    private static readonly Uri publicServer = new("https://osu-piano.org/v1/");
    // Do not forward account headers or score bodies to a redirect target.
    public static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        BaseAddress = serverAddress(), Timeout = TimeSpan.FromSeconds(20)
    };
    static PianoOnline()
    {
        string build = PianoUpdater.Running.ManifestModule.ModuleVersionId.ToString("N")[..12];
        Client.DefaultRequestHeaders.Add("X-Piano-Client-Version", $"{PianoUpdater.Installed}+{build}");
    }

    private static Uri serverAddress()
    {
        var configured = Environment.GetEnvironmentVariable("OSU_PIANO_SERVER_URL");
        if (Uri.TryCreate(configured, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
            return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
        return publicServer;
    }

    public static int UploadRevision;
    internal static event Action<Guid, double>? ScoreAccepted;

    private static readonly string pending = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Osu-Piano", "pending-summaries");
    private static readonly SemaphoreSlim sending = new(1);
    internal static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private static string queue(PianoSharing grant) => Path.Combine(pending, grant.Session.ToString("N"));

    internal static void DiscardPending(PianoSharing grant)
    {
        try
        {
            string dir = queue(grant);
            if (!Directory.Exists(dir)) return;
            foreach (string file in Directory.EnumerateFiles(dir, "*.json")) File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Log("Could not clear the retired Piano upload queue.");
        }
    }

    internal static HttpRequestMessage? AccountRequest(IAPIProvider api, int userId, string route)
    {
        var user = api.LocalUser.Value;
        if (PianoPrivacy.Current?.UserId != userId || !api.IsLoggedIn || userId <= 1 || user.Id != userId) return null;
        var request = new HttpRequestMessage(HttpMethod.Post, route);
        request.Headers.Add("X-Piano-User-Id", userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (route == "scores" && user.CountryCode.ToString() is { Length: 2 } country)
            request.Headers.Add("X-Piano-Country", country);
        return request;
    }

    public static async Task Upload(PianoSubmission submission, WorkingBeatmap map, PianoRuleset ruleset, Mod[] mods, IAPIProvider api, int userId, BeatmapManager? beatmaps, PianoSharing grant)
    {
        try
        {
            if (grant.UserId != userId || PianoPrivacy.Current?.Session != grant.Session) return;
            var stars = ruleset.CreateDifficultyCalculator(map).Calculate([.. mods, submission.LayoutMod()]).StarRating;
            var item = PianoPending.Create(submission with { Stars = stars }, grant);
            var dir = queue(grant);
            Directory.CreateDirectory(dir);
            string target = Path.Combine(dir, submission.Id + ".json");
            string temporary = target + ".tmp";
            try
            {
                using (var stream = File.Create(temporary))
                    await JsonSerializer.SerializeAsync(stream, item, JsonSerializerOptions.Web).ConfigureAwait(false);
                File.Move(temporary, target, true);
            }
            finally
            {
                File.Delete(temporary);
            }
            if (PianoPrivacy.Current?.Session != grant.Session)
            {
                File.Delete(target);
                return;
            }
            await RetryPending(api, beatmaps, map).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Logger.Error(e, "Piano score preparation failed.");
        }
    }

    internal static bool IsEligibleConversion(BeatmapInfo source) =>
        source.OnlineID > 0 && source.Status is BeatmapOnlineStatus.Ranked or BeatmapOnlineStatus.Loved;

    internal static async Task<bool> AllowsScores(string? revision, bool native, bool eligibleConversion, bool loved, bool hasChart = true)
    {
        if (PianoPrivacy.Current == null || (!native && !eligibleConversion) || revision == null || revision.Length != 64 || !revision.All(Uri.IsHexDigit))
            return false;

        string route = $"maps/{revision.ToLowerInvariant()}/submission-policy";
        var policy = await Client.GetFromJsonAsync<string>(loved ? route + "?source=loved" : route).ConfigureAwait(false);
        return allowed(policy, native, eligibleConversion, loved, hasChart);
    }

    private static bool allowed(string? policy, bool native, bool eligibleConversion, bool loved, bool hasChart) =>
        policy switch
        {
            "native" => native,
            "ranked" => !native && eligibleConversion,
            "loved" => !native && eligibleConversion && loved,
            "unseen" => !native && eligibleConversion && hasChart,
            "unranked" or "blocked" => false,
            _ => throw new InvalidDataException("Unknown score submission policy.")
        };

    private sealed record Policy([property: JsonPropertyName("policy")] string PolicyName, bool NeedsChart, bool TrainingScores = false,
                                 bool RankedGuides = false, bool PedalChallenge = false);

    private static async Task<byte[]?> readChart(string revision, BeatmapManager? beatmaps, WorkingBeatmap? map)
    {
        if (map?.BeatmapInfo.Hash != revision && beatmaps?.QueryBeatmap(b => b.Hash == revision) is { } source)
            map = beatmaps.GetWorkingBeatmap(source);
        if (map?.BeatmapInfo.Hash != revision || map.BeatmapInfo.File is not { } file) return null;
        using var stream = map.GetStream(file.File.GetStoragePath());
        if (stream == null || stream.Length is <= 0 or > 16 * 1024 * 1024) return null;
        var bytes = new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(bytes).ConfigureAwait(false);
        return bytes;
    }

    private static async Task<PianoPerformance?> send(IAPIProvider api, PianoSharing grant, PianoSummary summary)
    {
        using var request = AccountRequest(api, grant.UserId, "scores");
        if (request == null) return null;
        request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(summary, Wire));
        request.Content.Headers.ContentType = new("application/json");
        if (PianoPrivacy.Current != grant) return null;
        using var response = await Client.SendAsync(request).ConfigureAwait(false);
        if ((int)response.StatusCode is 400 or 403 or 409 or 413) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PianoPerformance>().ConfigureAwait(false)
               ?? throw new InvalidDataException("Missing Piano performance result.");
    }

    public static async Task RetryPending(IAPIProvider api, BeatmapManager? beatmaps, WorkingBeatmap? map = null)
    {
        await sending.WaitAsync().ConfigureAwait(false);
        try
        {
            if (PianoPrivacy.Current is not { } grant || !Directory.Exists(queue(grant))) return;
            foreach (string path in Directory.EnumerateFiles(queue(grant), "*.json"))
            {
                if (PianoPrivacy.Current != grant) return;
                if (File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-7))
                {
                    File.Delete(path);
                    continue;
                }
                var item = JsonSerializer.Deserialize<PianoPending>(await File.ReadAllBytesAsync(path).ConfigureAwait(false), JsonSerializerOptions.Web);
                if (item == null) continue;
                var score = item.Summary;
                if (score.Map.Length != 64 || !score.Map.All(Uri.IsHexDigit)) continue;
                string route = $"maps/{score.Map.ToLowerInvariant()}/submission-policy?details=1";
                bool guides = score.ModsJson.Contains("\"HPP\"") || score.ModsJson.Contains("\"HMG\"");
                bool pedalChallenge = score.ModsJson.Contains("\"PC\"");
                if (score.UnmodifiedTotal.HasValue || guides || pedalChallenge) route += "&training=1";
                if (PianoPrivacy.Current != grant) return;
                var policy = await Client.GetFromJsonAsync<Policy>(score.SourceLoved ? route + "&source=loved" : route).ConfigureAwait(false)
                             ?? throw new InvalidDataException("Missing submission policy.");
                bool eligible = score.SourceOnlineId > 0 && (score.SourceRanked == true || score.SourceLoved);
                if (allowed(policy.PolicyName, score.Native, eligible, score.SourceLoved, true))
                {
                    // An older server rejects training mods with a permanent HTTP 400.
                    // Keep the summary in the existing retry queue until support is advertised.
                    if (score.UnmodifiedTotal.HasValue && !policy.TrainingScores) continue;
                    // Older servers apply an irreversible quarter-score penalty to visual guides.
                    if (guides && !policy.RankedGuides) continue;
                    if (pedalChallenge && !policy.PedalChallenge) continue;
                    byte[]? chart = policy.NeedsChart ? await readChart(score.Map, beatmaps, map).ConfigureAwait(false) : null;
                    if (policy.NeedsChart && chart == null) continue;
                    var result = await send(api, grant, score with { Chart = chart }).ConfigureAwait(false);
                    if (PianoPrivacy.Current != grant) return;
                    if (result != null)
                    {
                        ScoreAccepted?.Invoke(score.Id, result.Pp);
                        Interlocked.Increment(ref UploadRevision);
                        if (item.RequestedReplay(result, grant) is { } replay)
                            await send(api, grant, score with { Replay = replay }).ConfigureAwait(false);
                    }
                }
                File.Delete(path); // Only the queue copy. Local scores remain in lazer.
            }
        }
        catch (Exception e)
        {
            Logger.Log($"Piano score upload pending: {e.Message}");
        }
        finally
        {
            sending.Release();
        }
    }
}
