using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Json;
using System.Threading.Tasks;
using osu.Framework.Logging;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoSongBrowser
{
    private async Task reportDownloadedStars(Pack pack, string encodedFlags, HashSet<string> imported)
    {
        try
        {
            var revisions = pack.Charts!.Select(c => c.Revision).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            var flags = Convert.FromBase64String(encodedFlags);
            if (flags.Length != (revisions.Length + 7) / 8) return;
            var ratings = new Dictionary<string, double>();
            foreach (var revision in revisions.Where((_, i) => (flags[i / 8] & (1 << (i % 8))) != 0))
            {
                if (PianoProfiles.Current.OfflineMode) return;
                if (!imported.Contains(revision)) continue;
                var chart = beatmaps.QueryBeatmap(b => b.Hash == revision);
                if (chart?.Ruleset.ShortName != "piano") continue;
                ratings[revision] = chart.StarRating >= 0 ? chart.StarRating
                    : new PianoRuleset().CreateDifficultyCalculator(beatmaps.GetWorkingBeatmap(chart)).Calculate().StarRating;
            }
            foreach (var batch in ratings.Chunk(128))
            {
                if (PianoProfiles.Current.OfflineMode) return;
                using var response = await PianoOnline.Client.PostAsJsonAsync("native-maps/missing-stars", batch.ToDictionary()).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
            }
        }
        catch (Exception e)
        {
            Logger.Log($"Could not report star ratings for {pack.Title}: {e.Message}");
        }
    }
}
