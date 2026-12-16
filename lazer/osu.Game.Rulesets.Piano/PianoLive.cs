using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using osu.Framework.Screens;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Mania.Replays;
using osu.Game.Scoring;
using osu.Game.Online.Spectator;
using osu.Game.Rulesets.Scoring;
using System.Collections.Generic;
using osu.Game.Screens.Play;
using osu.Game.Users;

namespace osu.Game.Rulesets.Piano;

internal sealed record PianoLiveSession(string Id, int UserId, string Map, int[] Pitches, bool MiddleKeyOnRight, string ModsJson, bool SpaceRepeats = false);
internal sealed record PianoLiveState(long Total, int Combo, int MaxCombo, Dictionary<HitResult, int> Hits, ScoreProcessorStatistics Stats);
internal sealed record PianoLiveFrame(double Time, int[] Lanes, PianoLiveState? State = null);
internal sealed record PianoLiveFrames(int Sequence, bool Ended, PianoLiveFrame[] Frames, double AgeMs = 0);

internal static class PianoLiveTiming
{
    public const int BatchMilliseconds = 1500;
    public const int PlaybackDelayMilliseconds = 5000;
}

internal sealed class PianoLivePublisher(PianoLiveSession initialSession, HttpClient? transport = null)
{
    private readonly PianoSharing? permission = PianoPrivacy.Current;
    private PianoLiveSession metadata = initialSession;
    private readonly HttpClient client = transport ?? PianoOnline.Client;
    private readonly string token = Guid.NewGuid().ToString("N");
    private readonly Stopwatch interval = Stopwatch.StartNew();
    private Task<bool> sending = Task.FromResult(true);
    private int cursor;
    private int sequence;
    private bool closed;

    public void Update(GameplayState gameplay, bool ended)
    {
        if (closed || (!ended && !sending.IsCompleted)) return;
        if (sending.IsCompletedSuccessfully && !sending.Result)
        {
            if (ended) { closed = true; return; }
            if (interval.ElapsedMilliseconds < 5000) return;
            metadata = metadata with { Id = Guid.NewGuid().ToString("N") };
            sequence = 0;
            sending = Task.FromResult(true);
        }
        if (!ended && sequence > 0 && interval.ElapsedMilliseconds < PianoLiveTiming.BatchMilliseconds) return;
        var score = gameplay.Score;
        var frames = score.Replay.Frames;
        if (sequence == 0) cursor = Math.Max(0, frames.Count - 1);
        // Copy on the update thread and split large batches at the relay's per-request limit.
        do
        {
            int count = Math.Min(256, frames.Count - cursor);
            var batch = new PianoLiveFrame[count];
            for (int i = 0; i < count; i++)
            {
                var frame = (ManiaReplayFrame)frames[cursor++];
                batch[i] = new PianoLiveFrame(frame.Time, frame.Actions.Select(a => (int)a).ToArray());
            }
            if (count > 0 && cursor == frames.Count)
            {
                var info = score.ScoreInfo;
                batch[^1] = batch[^1] with { State = new PianoLiveState(info.TotalScore, info.Combo, info.MaxCombo,
                    new Dictionary<HitResult, int>(info.Statistics), gameplay.ScoreProcessor.GetScoreProcessorStatistics()) };
            }
            closed = ended && cursor == frames.Count;
            sending = publish(sending, sequence++, batch, closed);
        } while (cursor < frames.Count);
        interval.Restart();
    }

    public void Close()
    {
        if (closed) return;
        closed = true;
        sending = publish(sending, sequence++, [], true);
    }

    private async Task<bool> publish(Task<bool> previous, int index, PianoLiveFrame[] frames, bool ended)
    {
        if (!await previous.ConfigureAwait(false)) return false;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                if (permission is not { Live: true } || permission.UserId != metadata.UserId ||
                    PianoPrivacy.Current != permission) return false;
                using var request = new HttpRequestMessage(HttpMethod.Post, $"live/{metadata.Id}")
                {
                    Content = JsonContent.Create(new { sequence = index, frames, ended, metadata = index == 0 ? metadata : null })
                };
                request.Headers.Authorization = new("Bearer", token);
                using var response = await client.SendAsync(request).ConfigureAwait(false);
                if (response.IsSuccessStatusCode) return true;
                if ((int)response.StatusCode < 500) return false;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
            if (attempt == 0) await Task.Delay(500).ConfigureAwait(false);
        }
        return false;
    }
}

internal partial class PianoLivePlayer : SpectatorPlayer
{
    private readonly Score score;
    private readonly string session;

    public PianoLivePlayer(Score score, string session)
        : base(score, new PlayerConfiguration { AllowRestart = false, AllowUserInteraction = false })
    {
        this.score = score;
        this.session = session;
    }

    protected override UserActivity InitialActivity => new UserActivity.SpectatingUser(score.ScoreInfo);
    protected override bool CheckModsAllowFailure() => false;

    private int? cursor;
    private bool fetching;
    private readonly List<ManiaReplayFrame> buffered = new();
    private readonly Stopwatch bufferTime = new();
    private double initialDelay;
    private bool playbackStarted;
    private bool exiting;
    private bool ended;
    private int failures;
    private readonly Stopwatch sinceFetch = new();

    protected override void StartGameplay()
    {
        sinceFetch.Start();
        poll();
    }

    protected override void Update()
    {
        base.Update();
        if (!this.IsCurrentScreen()) return;
        if (!playbackStarted && bufferTime.IsRunning && bufferTime.Elapsed.TotalMilliseconds >= initialDelay)
        {
            base.StartGameplay();
            score.Replay.Frames.AddRange(buffered);
            buffered.Clear();
            playbackStarted = true;
            SetGameplayStartTime(score.Replay.Frames[0].Time);
            score.Replay.HasReceivedAllFrames = ended;
        }
        if (ended && !exiting && (playbackStarted
                ? DrawableRuleset.FrameStableClock.CurrentTime >= score.Replay.Frames[^1].Time
                : buffered.Count == 0))
        {
            exiting = true;
            Scheduler.AddDelayed(() => { if (this.IsCurrentScreen()) this.Exit(); }, 1200);
        }
        if (sinceFetch.IsRunning && !fetching && !ended && sinceFetch.ElapsedMilliseconds >= PianoLiveTiming.BatchMilliseconds)
            poll();
    }

    private async void poll()
    {
        fetching = true;
        sinceFetch.Restart();
        try
        {
            var suffix = cursor.HasValue ? $"?after={cursor}" : string.Empty;
            if (PianoPrivacy.Current == null) { finish(); return; }
            var batch = await PianoOnline.Client.GetFromJsonAsync<PianoLiveFrames>($"live/{session}{suffix}").ConfigureAwait(false);
            Schedule(() =>
            {
                fetching = false;
                if (!this.IsCurrentScreen()) return;
                if (batch == null) { finish(); return; }
                failures = 0;
                cursor = batch.Sequence;
                // Join at the newest complete piano state. AgeMs is the time that batch
                // already spent on the relay, so it counts toward the playback delay.
                bool joining = !bufferTime.IsRunning && batch.Frames.Length > 0;
                if (joining)
                {
                    initialDelay = Math.Clamp(PianoLiveTiming.PlaybackDelayMilliseconds - batch.AgeMs, 0, PianoLiveTiming.PlaybackDelayMilliseconds);
                    bufferTime.Start();
                }
                foreach (var frame in joining ? batch.Frames[^1..] : batch.Frames)
                {
                    var input = new ManiaReplayFrame(frame.Time, frame.Lanes.Select(lane => (ManiaAction)lane).ToArray());
                    if (frame.State is { } state)
                        input.Header = new FrameHeader(score.ScoreInfo, state.Stats)
                        {
                            TotalScore = state.Total, Combo = state.Combo, MaxCombo = state.MaxCombo, Statistics = state.Hits
                        };
                    if (playbackStarted) score.Replay.Frames.Add(input);
                    else buffered.Add(input);
                }
                if (batch.Ended) finish();
            });
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            Schedule(() =>
            {
                fetching = false;
                if (++failures >= 3 || e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Gone }) finish();
            });
        }
    }

    private void finish()
    {
        ended = true;
        if (playbackStarted) score.Replay.HasReceivedAllFrames = true;
    }
}
