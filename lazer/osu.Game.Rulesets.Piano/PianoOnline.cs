using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using osu.Game.Online.API;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Logging;
using osu.Game.Beatmaps;
using osu.Game.Extensions;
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
internal sealed record PianoPerformance(double Pp);
internal sealed record PianoSubmission(Guid Id, string Map, string Player, long Total, double Accuracy, int Combo,
                                       DateTimeOffset Date, string ModsJson, int[] Pitches, int[] Hits, PianoFrame[] Frames, double Stars)
{
    public bool MiddleKeyOnRight { get; init; }
    public bool SpaceRepeats { get; init; }
    public bool PreferWhiteKeys { get; init; }
    public bool? Native { get; init; }
    public bool SourceLoved { get; init; }
    public int? SourceOnlineId { get; init; }
    public bool? SourceRanked { get; init; }
    public byte[]? Chart { get; init; }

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
            Judgements.Select(j => info.Statistics.GetValueOrDefault(j)).ToArray(), frames.ToArray(), 0) { PreferWhiteKeys = true, MiddleKeyOnRight = true, SpaceRepeats = true };
    }

    public PianoReplayLayout LayoutMod() => new() { SpaceRepeats = { Value = SpaceRepeats }, Pitches = { Value = string.Join(',', Pitches) }, PreferWhiteKeys = { Value = PreferWhiteKeys }, MiddleKeyOnRight = { Value = MiddleKeyOnRight } };

    public Score CreateScore(BeatmapInfo map, RulesetInfo ruleset, double pp)
    {
        var info = new ScoreInfo(map, ruleset)
        {
            ID = Id, User = new APIUser { Username = Player }, TotalScore = Total, Accuracy = Accuracy,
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
    public static readonly HttpClient Client = new() { BaseAddress = serverAddress(), Timeout = TimeSpan.FromSeconds(20) };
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

    private static readonly string pending = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Osu-Piano", "pending-scores");
    private static readonly SemaphoreSlim sending = new(1);

    private static string accountDirectory(int userId)
    {
        // Keep using the original public-server queue across the domain change.
        var server = Client.BaseAddress == publicServer
            ? "5899C00EAD769B835EE6100C956E1958C0235A3CA787B29A6074F9BF1F9B35B2"
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Client.BaseAddress!.AbsoluteUri)));
        return Path.Combine(pending, server, userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    internal static HttpRequestMessage? AccountRequest(IAPIProvider api, int userId, string route)
    {
        var user = api.LocalUser.Value;
        if (!api.IsLoggedIn || userId <= 1 || user.Id != userId) return null;
        var request = new HttpRequestMessage(HttpMethod.Post, route);
        request.Headers.Add("X-Piano-User-Id", userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (user.CountryCode.ToString() is { Length: 2 } country)
            request.Headers.Add("X-Piano-Country", country);
        return request;
    }

    public static async Task Upload(PianoSubmission submission, WorkingBeatmap map, PianoRuleset ruleset, Mod[] mods, IAPIProvider api, int userId, BeatmapManager? beatmaps)
    {
        try
        {
            if (PianoProfiles.Current.OfflineMode) return;
            var stars = ruleset.CreateDifficultyCalculator(map).Calculate([.. mods, submission.LayoutMod()]).StarRating;
            byte[]? chart = null;
            if (map.BeatmapInfo.File is { } file)
            {
                try
                {
                    using var source = map.GetStream(file.File.GetStoragePath());
                    if (source != null && source.Length is > 0 and <= 16 * 1024 * 1024)
                    {
                        var bytes = new byte[(int)source.Length];
                        await source.ReadExactlyAsync(bytes).ConfigureAwait(false);
                        chart = bytes;
                    }
                }
                catch (IOException e)
                {
                    Logger.Log($"Could not attach the Piano chart: {e.Message}");
                }
            }
            var dir = accountDirectory(userId);
            Directory.CreateDirectory(dir);
            string target = Path.Combine(dir, submission.Id + ".json");
            string temporary = target + ".tmp";
            try
            {
                using (var stream = File.Create(temporary))
                    await JsonSerializer.SerializeAsync(stream, submission with { Stars = stars, Chart = chart }, JsonSerializerOptions.Web).ConfigureAwait(false);
                File.Move(temporary, target, true);
            }
            finally
            {
                File.Delete(temporary);
            }
            await RetryPending(api, beatmaps).ConfigureAwait(false);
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
        if ((!native && !eligibleConversion) || revision == null || revision.Length != 64 || !revision.All(Uri.IsHexDigit))
            return false;

        string route = $"maps/{revision.ToLowerInvariant()}/submission-policy";
        var policy = await Client.GetFromJsonAsync<string>(loved ? route + "?source=loved" : route).ConfigureAwait(false);
        return policy switch
        {
            "native" => native,
            "ranked" => !native && eligibleConversion,
            "loved" => !native && eligibleConversion && loved,
            "unseen" => !native && eligibleConversion && hasChart,
            "unranked" or "blocked" => false,
            _ => throw new InvalidDataException("Unknown score submission policy.")
        };
    }

    private static async Task<bool> maySubmit(FileStream file, BeatmapManager? beatmaps)
    {
        using var document = await JsonDocument.ParseAsync(file).ConfigureAwait(false);
        var score = document.RootElement;
        string? revision = score.GetProperty("map").GetString();
        bool? native = score.TryGetProperty("native", out var kind) && kind.ValueKind != JsonValueKind.Null ? kind.GetBoolean() : null;
        bool? ranked = score.TryGetProperty("sourceRanked", out var status) && status.ValueKind != JsonValueKind.Null ? status.GetBoolean() : null;
        bool loved = score.TryGetProperty("sourceLoved", out var love) && love.ValueKind == JsonValueKind.True;
        bool hasSourceId = score.TryGetProperty("sourceOnlineId", out var id);
        bool submitted = hasSourceId && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out int onlineId) && onlineId > 0;
        bool eligibleConversion = submitted && (ranked == true || loved);
        if (native == null || (native == false && ranked != false && !hasSourceId))
        {
            // Older queue entries lack source metadata. Resolve the exact revision from lazer's library.
            var source = beatmaps?.QueryBeatmap(b => b.Hash == revision);
            if (source == null)
                return native == null && await AllowsScores(revision, true, false, false).ConfigureAwait(false);
            native ??= source.Ruleset.ShortName == "piano";
            loved = source.Status == BeatmapOnlineStatus.Loved;
            eligibleConversion = (ranked != false || loved) && IsEligibleConversion(source);
        }
        bool hasChart = score.TryGetProperty("chart", out var chart) && chart.ValueKind == JsonValueKind.String;
        return await AllowsScores(revision, native == true, eligibleConversion, loved, hasChart).ConfigureAwait(false);
    }

    public static async Task RetryPending(IAPIProvider api, BeatmapManager? beatmaps)
    {
        await sending.WaitAsync().ConfigureAwait(false);
        try
        {
            int userId = api.LocalUser.Value.Id;
            string dir = accountDirectory(userId);
            if (PianoProfiles.Current.OfflineMode || !api.IsLoggedIn || userId <= 1 || !Directory.Exists(dir)) return;
            foreach (string path in Directory.EnumerateFiles(dir, "*.json"))
            {
                if (PianoProfiles.Current.OfflineMode) return;
                using var request = AccountRequest(api, userId, "scores");
                if (request == null) return;
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (!await maySubmit(file, beatmaps).ConfigureAwait(false))
                {
                    File.Delete(path); // Only the upload queue copy. The score remains in lazer.
                    continue;
                }
                if (PianoProfiles.Current.OfflineMode || !api.IsLoggedIn || userId != api.LocalUser.Value.Id) return;
                file.Position = 0;
                using (var content = new StreamContent(file))
                {
                    content.Headers.ContentType = new("application/json");
                    request.Content = content;
                    using var response = await Client.SendAsync(request).ConfigureAwait(false);
                    if ((int)response.StatusCode is 400 or 403 or 409 or 413)
                    {
                        // Keep rejected data for inspection and allow later valid scores through.
                        File.Move(path, path + ".rejected", true);
                        Logger.Log($"Piano server rejected {Path.GetFileName(path)}: {response.StatusCode}");
                        continue;
                    }
                    response.EnsureSuccessStatusCode();
                    var result = await response.Content.ReadFromJsonAsync<PianoPerformance>().ConfigureAwait(false);
                    if (result == null) throw new InvalidDataException("Missing Piano performance result.");
                    ScoreAccepted?.Invoke(Guid.Parse(Path.GetFileNameWithoutExtension(path)), result.Pp);
                    Logger.Log($"Uploaded Piano score: {result.Pp:F2} pp.");
                }
                File.Delete(path);
                Interlocked.Increment(ref UploadRevision);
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
