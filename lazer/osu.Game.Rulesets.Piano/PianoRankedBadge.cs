using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Testing;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Drawables;
using osu.Game.Screens.Select;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoNativeOnline
{
    [Resolved] private Storage storage { get; set; } = null!;
    private HashSet<string> rankedRevisions = new(StringComparer.OrdinalIgnoreCase);
    private SongSelect? badgeScreen;
    private BeatmapSetOnlineStatusPill? badge;
    private bool badgeOverridden;

    private void startRankedRevisionRefresh()
    {
        string server = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PianoOnline.Client.BaseAddress!.AbsoluteUri)));
        string path = storage.GetFullPath(Path.Combine("cache", $"piano-ranked-{server}.json"));
        bool refreshing = false;

        void refresh(bool loadCache)
        {
            if (refreshing) return;
            refreshing = true;
            _ = Task.Run(async () =>
            {
                try
                {
                    if (loadCache && File.Exists(path))
                    {
                        try { publishRankedRevisions(JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(path).ConfigureAwait(false))); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
                        {
                            Logger.Log($"Could not read the Piano ranked badge cache: {e.Message}");
                        }
                    }

                    if (PianoPrivacy.Current == null) return;
                    var revisions = await PianoOnline.Client.GetFromJsonAsync<string[]>("ranked-maps/revisions").ConfigureAwait(false);
                    publishRankedRevisions(revisions);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(revisions)).ConfigureAwait(false);
                        File.Move(temporary, path, true);
                    }
                    finally { File.Delete(temporary); }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or HttpRequestException or OperationCanceledException)
                {
                    Logger.Log($"Could not refresh the Piano ranked badge cache: {e.Message}");
                }
                finally { Schedule(() => refreshing = false); }
            });
        }

        refresh(true);
        Scheduler.AddDelayed(() => refresh(false), TimeSpan.FromMinutes(15).TotalMilliseconds, true);
    }

    private void publishRankedRevisions(string[]? revisions)
    {
        if (revisions == null || revisions.Any(hash => hash is not { Length: 64 } || !hash.All(Uri.IsHexDigit)))
            throw new JsonException("Invalid Piano ranked revision list.");

        var snapshot = revisions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Volatile.Write(ref rankedRevisions, snapshot);
    }

    protected override void Update()
    {
        base.Update();
        var screen = game.ScreenStack?.CurrentScreen as SongSelect;
        if (screen != badgeScreen)
        {
            if (badgeOverridden && badge is { IsAlive: true, Status: BeatmapOnlineStatus.Ranked })
                badge.Status = badgeScreen!.Beatmap.Value.BeatmapInfo.Status;
            badge = null;
            badgeScreen = screen;
            badgeOverridden = false;
        }
        if (screen == null) return;
        badge ??= screen.ChildrenOfType<BeatmapTitleWedge>().FirstOrDefault()?.ChildrenOfType<BeatmapSetOnlineStatusPill>().FirstOrDefault();
        if (badge == null) return;

        var info = screen.Beatmap.Value.BeatmapInfo;
        bool ranked = info.Ruleset.ShortName == "piano" && screen.Ruleset.Value.ShortName == "piano"
                      && Volatile.Read(ref rankedRevisions).Contains(info.Hash);
        if (ranked)
            badge.Status = BeatmapOnlineStatus.Ranked;
        else if (badgeOverridden && badge.Status == BeatmapOnlineStatus.Ranked)
            badge.Status = info.Status;
        badgeOverridden = ranked;
    }
}
