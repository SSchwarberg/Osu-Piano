using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Platform;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Graphics.UserInterfaceV2;
using Realms;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoSongBrowser : FillFlowContainer
{
    private sealed record Pack(string Title, int[] Keys, string[] Songs, long Size, string Download, Chart[]? Charts, string? Sha256);
    private sealed record Chart(string Revision, string Title, string Artist, string Source, string Difficulty, int Keys);
    private readonly record struct ChartName(string Title, string Artist, string Source, string Difficulty, int Keys);

    private readonly HashSet<string> installed = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<ChartName> names = new();
    private const string allKeys = "All key counts";
    private const string allStates = "All songs";
    private readonly OsuDropdown<string> keysFilter = new() { RelativeSizeAxes = Axes.X };
    private readonly OsuDropdown<string> libraryFilter = new() { RelativeSizeAxes = Axes.X };

    [Resolved] private OsuGame game { get; set; } = null!;

    [Resolved] private BeatmapManager beatmaps { get; set; } = null!;
    [Resolved] private RealmAccess realm { get; set; } = null!;
    [Resolved] private Storage storage { get; set; } = null!;

    private readonly IconButton refresh = new() { Icon = FontAwesome.Solid.SyncAlt, TooltipText = "Refresh song list", Size = new Vector2(36) };
    private readonly OsuTextBox search = new() { RelativeSizeAxes = Axes.Both, Size = Vector2.One, PlaceholderText = "Search packs or songs" };
    private readonly OsuSpriteText status = label();
    private readonly FillFlowContainer results = flow();
    private readonly CancellationTokenSource lifetime = new();
    private Pack[] packs = [];
    private bool busy;

    public PianoSongBrowser()
    {
        RelativeSizeAxes = Axes.X;
        AutoSizeAxes = Axes.Y;
        Direction = FillDirection.Vertical;
        Spacing = new Vector2(0, 8);
        refresh.Anchor = refresh.Origin = Anchor.CentreRight;
        Children = [
            new Container
            {
                RelativeSizeAxes = Axes.X, Height = 36,
                Children = [
                    new Container { RelativeSizeAxes = Axes.Both, Padding = new MarginPadding { Right = 42 }, Child = search },
                    refresh
                ]
            },
            new GridContainer
            {
                RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y,
                RowDimensions = [new Dimension(GridSizeMode.AutoSize)],
                Content = new Drawable[][] { new Drawable[] { keysFilter, libraryFilter } }
            },
            status, results
        ];
        keysFilter.Items = [allKeys];
        keysFilter.Current.Value = allKeys;
        libraryFilter.Items = [allStates, "Not owned", "Outdated", "Owned"];
        libraryFilter.Current.Value = allStates;
        keysFilter.Current.BindValueChanged(_ => render());
        libraryFilter.Current.BindValueChanged(_ => render());
        refresh.Action = Open;
        search.Current.BindValueChanged(_ => render());
    }

    public void Open() => _ = loadCatalog();

    private static FillFlowContainer flow() => new()
    {
        RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Direction = FillDirection.Vertical, Spacing = new Vector2(0, 5)
    };

    private static OsuSpriteText label() => new() { RelativeSizeAxes = Axes.X, AllowMultiline = true, Font = OsuFont.GetFont(size: 14) };

    private void readLibrary()
    {
        installed.Clear();
        names.Clear();
        realm.Run(r =>
        {
            r.Refresh();
            foreach (var b in r.All<BeatmapInfo>().Filter("Ruleset.ShortName == 'piano' AND BeatmapSet.DeletePending == false"))
            {
                installed.Add(b.Hash);
                names.Add(new(b.Metadata.Title, b.Metadata.Artist, b.Metadata.Source, b.DifficultyName, (int)b.Difficulty.CircleSize));
            }
        });
    }

    private string ownership(Pack pack)
    {
        if (pack.Charts is not { Length: > 0 } charts) return "Status unknown";
        if (charts.All(c => installed.Contains(c.Revision))) return "Owned";
        foreach (var c in charts)
        {
            var name = new ChartName(c.Title, c.Artist, c.Source, c.Difficulty, c.Keys);
            if (installed.Contains(c.Revision) || names.Contains(name)) return "Outdated";
            if (c.Source == "MusicXML" && c.Artist == "Various Artists" && MusicXmlEdition.PreviousPackTitle(c.Title) is { } previous &&
                names.Contains(name with { Title = previous })) return "Outdated";
        }
        return "Not owned";
    }

    private void render()
    {
        results.Clear();
        refresh.Enabled.Value = !busy;
        string query = search.Text.Trim();
        foreach (var pack in packs)
        {
            if (!pack.Title.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !pack.Songs.Any(song => song.Contains(query, StringComparison.OrdinalIgnoreCase))) continue;

            string state = ownership(pack);
            if (libraryFilter.Current.Value != allStates && libraryFilter.Current.Value != state) continue;
            if (keysFilter.Current.Value != allKeys && !pack.Keys.Any(k => $"{k} keys" == keysFilter.Current.Value)) continue;

            var info = flow();
            info.Padding = new MarginPadding { Left = 12, Right = 52, Vertical = 9 };
            var title = label();
            title.Font = OsuFont.GetFont(size: 18, weight: FontWeight.SemiBold);
            title.Text = pack.Title;
            var metadata = label();
            string keys = pack.Keys.Length == 0 ? "" : $" · {string.Join("/", pack.Keys)} keys";
            metadata.Text = $"{state} · {pack.Songs.Length} {(pack.Songs.Length == 1 ? "difficulty" : "difficulties")}{keys} · {pack.Size / 1048576d:0.#} MiB";
            metadata.Colour = new Color4(199, 193, 211, 255);
            info.Children = [title, metadata];
            var download = new IconButton
            {
                Anchor = Anchor.CentreRight, Origin = Anchor.CentreRight, X = -6, Size = new Vector2(38),
                Icon = state == "Owned" ? FontAwesome.Solid.Check : state == "Outdated" ? FontAwesome.Solid.SyncAlt : FontAwesome.Solid.Download,
                TooltipText = state == "Owned" ? $"{pack.Title} is installed" : state == "Outdated" ? $"Update {pack.Title}" : $"Download and import {pack.Title}",
                Action = () => _ = downloadPack(pack)
            };
            download.Enabled.Value = !busy && state != "Owned";
            results.Add(new Container
            {
                RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Masking = true, CornerRadius = 6,
                Children = [new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(57, 52, 67, 255) }, info, download]
            });
        }
        if (packs.Length > 0 && results.Count == 0)
        {
            var empty = label();
            empty.Text = "No matching packs or songs.";
            results.Add(empty);
        }
    }

    private async Task loadCatalog()
    {
        if (busy) return;
        busy = true;
        status.Text = "Loading song packs…";
        render();
        Pack[]? updated = null;
        string message;
        try
        {
            updated = await PianoOnline.Client.GetFromJsonAsync<Pack[]>("song-packs?library=1", lifetime.Token).ConfigureAwait(false)
                      ?? throw new InvalidDataException("Missing song list.");
            if (updated.Any(p => p == null || string.IsNullOrWhiteSpace(p.Title) || p.Keys == null || p.Songs == null ||
                                 p.Songs.Length == 0 || p.Songs.Any(string.IsNullOrWhiteSpace) || p.Size <= 0 ||
                                 !Regex.IsMatch(p.Download ?? "", @"\A(?:song-packs|ranked-maps)/[0-9a-f]{64}\.osz\z")))
                throw new InvalidDataException("Invalid song list.");
            message = updated.Length == 0 ? "No song packs are published yet." : $"{updated.Length} song {(updated.Length == 1 ? "pack" : "packs")}";
        }
        catch (Exception ex)
        {
            updated = null;
            message = $"Could not load song packs. {ex.Message}";
        }
        Schedule(() =>
        {
            if (updated != null)
            {
                packs = updated;
                readLibrary();
                string selected = keysFilter.Current.Value;
                var choices = packs.SelectMany(p => p.Keys).Distinct().Order().Select(k => $"{k} keys").Prepend(allKeys).ToArray();
                keysFilter.Items = choices;
                keysFilter.Current.Value = choices.Contains(selected) ? selected : allKeys;
            }
            finish(message);
        });
    }

    private async Task downloadPack(Pack pack)
    {
        if (busy) return;
        busy = true;
        status.Text = $"Downloading {pack.Title}…";
        render();
        string message;
        try
        {
            if (pack.Sha256 == null || !Regex.IsMatch(pack.Sha256, @"\A[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("Missing pack checksum. Refresh the song list or update the server.");
            if (pack.Size > PianoDownload.MaxBytes)
                throw new InvalidDataException("This song pack exceeds the 1 GiB download limit.");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(20));
            using var request = new HttpRequestMessage(HttpMethod.Get, pack.Download);
            if (!PianoProfiles.Current.OfflineMode && pack.Charts is { Length: > 0 })
                request.Headers.Add("X-Piano-Can-Report-Stars", "1");
            using var response = await PianoOnline.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long length && length != pack.Size)
                throw new InvalidDataException("Pack changed. Refresh the song list.");

            var temp = Directory.CreateTempSubdirectory("piano-download-");
            try
            {
                // PianoImport recognises ZIP by extension. OSZ packs use the same container.
                string file = Path.Combine(temp.FullName, "pack.zip");
                using (var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
                using (var output = File.Create(file))
                {
                    byte[] buffer = new byte[81920];
                    long received = 0;
                    int count;
                    while ((count = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
                    {
                        received += count;
                        if (received > pack.Size) throw new InvalidDataException("Pack exceeded its advertised size.");
                        await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
                    }
                    if (received != pack.Size) throw new EndOfStreamException("Download was incomplete.");
                }
                Schedule(() => status.Text = $"Importing {pack.Title}…");
                string? flags = response.Headers.TryGetValues("X-Piano-Report-Stars", out var values) ? values.FirstOrDefault() : null;
                var imported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                message = $"{pack.Title} · {await PianoImport.Run(file, beatmaps, realm, storage, set =>
                {
                    if (flags != null)
                        imported.UnionWith(set.PerformRead(s => s.Beatmaps.Select(b => b.Hash).ToArray()));
                    PianoImport.NotifyImported(beatmaps, game, set);
                }, downloadHash: pack.Sha256).ConfigureAwait(false)}";
                if (flags != null && imported.Count > 0)
                    _ = Task.Run(() => reportDownloadedStars(pack, flags, imported));
            }
            finally { temp.Delete(true); }
        }
        catch (Exception ex) { message = $"Could not install {pack.Title}. {ex.Message}"; }
        Schedule(() =>
        {
            readLibrary();
            finish(message);
        });
    }

    private void finish(string message)
    {
        status.Text = message;
        busy = false;
        render();
    }

    protected override void Dispose(bool isDisposing)
    {
        if (isDisposing)
        {
            lifetime.Cancel();
            lifetime.Dispose();
        }
        base.Dispose(isDisposing);
    }
}
