using System;
using System.Linq;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Logging;
using osu.Framework.Localisation;
using osu.Framework.Testing;
using osu.Game.Graphics;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Users.Drawables;
using osu.Game.Online.Chat;
using osu.Game.Graphics.UserInterface;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays;
using osu.Game.Overlays.Rankings;
using osu.Game.Overlays.Rankings.Tables;
using osu.Game.Users;
using osu.Game.Resources.Localisation.Web;
using osuTK;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoNativeOnline
{
    [Resolved] private RankingsOverlay rankings { get; set; } = null!;
    private PianoRankingsSelector? rankingsSelector;

    private void attachRankings()
    {
        if (rankingsSelector != null || rankings.State.Value != Visibility.Visible || !rankings.Header.IsLoaded) return;
        var header = rankings.Header;
        var original = header.ChildrenOfType<OverlayRulesetSelector>().FirstOrDefault();
        if (original?.Parent is not Container controls || header.Parent is not FillFlowContainer flow ||
            flow.Children.OfType<Container>().FirstOrDefault(c => c != header) is not { } stockContent ||
            rankings.ChildrenOfType<LoadingLayer>().FirstOrDefault()?.Parent is not Container loading ||
            rulesets.GetRuleset("piano") is not { } piano) return;

        var view = new PianoRankingsView(user =>
        {
            profiles.ShowUser(user);
            Schedule(() =>
            {
                showPianoProfile = true;
                updateProfileView(force: true);
            });
        });
        flow.Add(view);
        bool selected = mode.Value?.ShortName == "piano";
        var selector = new PianoRankingsSelector(piano, value =>
        {
            selected = value.Equals(piano);
            if (!selected) original.Current.Value = value;
            sync();
        }, sync);
        rankingsSelector = selector;
        selector.Anchor = selector.Origin = Anchor.CentreRight;
        controls.Add(selector);

        void sync()
        {
            bool supported = header.Current.Value is RankingsScope.Performance or RankingsScope.Score or RankingsScope.Country;
            bool active = supported && selected && api.IsLoggedIn && rankings.State.Value == Visibility.Visible;
            // The host animates the original selector's alpha when changing scope.
            original.Scale = supported ? Vector2.Zero : Vector2.One;
            rankingsSelector!.Alpha = supported ? 1 : 0;
            if (original.Current.Value?.ShortName == "piano")
                original.Current.Value = rulesets.GetRuleset(0);
            rankingsSelector.Current.Value = selected ? piano : original.Current.Value;
            stockContent.Alpha = loading.Alpha = active ? 0 : 1;
            view.Display(active, header.Current.Value, header.Country.Value);
        }

        rankings.State.BindValueChanged(change =>
        {
            if (change.NewValue == Visibility.Visible && change.OldValue != Visibility.Visible)
                selected = mode.Value?.ShortName == "piano";
            Schedule(sync);
        });
        header.Current.BindValueChanged(_ => sync());
        api.State.BindValueChanged(_ => Schedule(sync));
        header.Country.BindValueChanged(_ => sync());
        original.Current.BindValueChanged(_ => Schedule(sync));
        sync();
    }
}

internal partial class PianoRankingsSelector(RulesetInfo piano, Action<RulesetInfo> select, Action ready) : OverlayRulesetSelector
{
    protected override void LoadComplete()
    {
        base.LoadComplete();
        AddItem(piano);
        ready();
    }

    protected override TabItem<RulesetInfo> CreateTabItem(RulesetInfo value) => new ModeTab(value, select);

    private partial class ModeTab(RulesetInfo value, Action<RulesetInfo> select) : OverlayRulesetTabItem(value)
    {
        protected override void OnActivatedByUser()
        {
            base.OnActivatedByUser();
            select(Value);
        }
    }
}

internal partial class PianoRankingsView : FillFlowContainer
{
    private sealed record Response(JsonElement[][] Rows, bool More, string? Scope, Dictionary<string, string>? NameColors);
    private sealed record Entry(int Rank, string Name, CountryCode Country, double PP, double? Accuracy,
                                int? Plays, int? SS, int? S, int? A, long Total, long RankedScore, int? UserId, string? NameColor)
    {
        public static Entry Read(JsonElement[] row, Dictionary<string, string>? colors)
        {
            if (row.Length is not (4 or 9 or 12)) throw new JsonException("Unexpected Piano rankings row.");
            bool details = row.Length >= 9;
            Enum.TryParse<CountryCode>(row[2].GetString(), out var country);
            string name = row[1].GetString() ?? "";
            return new Entry(row[0].GetInt32(), name, country, row[3].GetDouble(),
                details ? row[4].GetDouble() : null, details ? row[5].GetInt32() : null,
                details ? row[6].GetInt32() : null, details ? row[7].GetInt32() : null, details ? row[8].GetInt32() : null,
                row.Length == 12 ? row[9].GetInt64() : 0, row.Length == 12 ? row[10].GetInt64() : 0,
                row.Length == 12 && row[11].ValueKind == JsonValueKind.Number ? row[11].GetInt32() : null, colors?.GetValueOrDefault(name));
        }
    }

    private CancellationTokenSource? request;
    private CountryCode country;
    private bool active;

    private RankingsScope scope;
    private readonly Action<APIUser> openProfile;

    public PianoRankingsView(Action<APIUser> openProfile)
    {
        this.openProfile = openProfile;
        RelativeSizeAxes = Axes.X;
        AutoSizeAxes = Axes.Y;
        Direction = FillDirection.Vertical;
        Spacing = new Vector2(0, 6);
        Alpha = 0;
    }

    public void Display(bool visible, RankingsScope selectedScope, CountryCode filter)
    {
        if (active == visible && scope == selectedScope && country == filter) return;
        scope = selectedScope;
        active = visible;
        country = filter;
        Alpha = visible ? 1 : 0;
        if (visible) loadPage(1);
        else cancel();
    }

    private void cancel()
    {
        request?.Cancel();
        request?.Dispose();
        request = null;
    }

    private void loadPage(int page)
    {
        cancel();
        Clear();
        if (PianoPrivacy.Current == null)
        {
            notice("Enable online features in Piano settings to see rankings.");
            return;
        }
        notice("Loading Piano rankings…");
        request = new CancellationTokenSource();
        _ = fetch(page, scope, country, request.Token);
    }

    private async Task fetch(int page, RankingsScope selectedScope, CountryCode filter, CancellationToken token)
    {
        try
        {
            string scopeName = selectedScope.ToString().ToLowerInvariant();
            string query = $"rankings?scope={scopeName}&details=1&page={page}" + (filter == CountryCode.Unknown ? "" : $"&country={filter}");
            var response = await PianoOnline.Client.GetFromJsonAsync<Response>(query, token).ConfigureAwait(false);
            if (response?.Rows == null) throw new JsonException("Missing Piano rankings.");
            if (response.Scope != scopeName && selectedScope != RankingsScope.Performance)
            {
                Schedule(() =>
                {
                    if (token.IsCancellationRequested) return;
                    Clear();
                    notice("This ranking requires an updated Piano server.");
                });
                return;
            }
            Drawable table;
            if (selectedScope == RankingsScope.Country)
            {
                var countries = response.Rows.Select(row => new CountryStatistics
                {
                    Code = Enum.TryParse<CountryCode>(row[0].GetString(), out var code) ? code : CountryCode.Unknown,
                    ActiveUsers = row[1].GetInt64(), PlayCount = row[2].GetInt64(),
                    RankedScore = row[3].GetInt64(), Performance = (long)Math.Round(row[4].GetDouble())
                }).ToArray();
                table = new CountriesTable(page, countries);
            }
            else
                table = new StandingsTable(page, response.Rows.Select(row => Entry.Read(row, response.NameColors)).ToArray(), selectedScope, openProfile);

            Schedule(() =>
            {
                if (token.IsCancellationRequested) return;
                Clear();
                if (response.Rows.Length == 0) notice("No Piano scores in this ranking yet.");
                else Add(table);
                var buttons = new FillFlowContainer { AutoSizeAxes = Axes.Both, Direction = FillDirection.Horizontal,
                    Margin = new MarginPadding { Left = WaveOverlayContainer.HORIZONTAL_PADDING }, Spacing = new Vector2(8, 0) };
                if (page > 1) buttons.Add(button("Previous", () => loadPage(page - 1)));
                if (response!.More) buttons.Add(button("Next", () => loadPage(page + 1)));
                if (buttons.Count > 0) Add(buttons);
                this.FindClosestParent<OverlayScrollContainer>()?.ScrollToStart();
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or FormatException)
        {
            Logger.Log($"Piano rankings request failed: {ex.Message}");
            Schedule(() =>
            {
                if (token.IsCancellationRequested) return;
                Clear();
                notice("Couldn’t load Piano rankings.");
                var retry = button("Retry", () => loadPage(page));
                retry.Margin = new MarginPadding { Left = WaveOverlayContainer.HORIZONTAL_PADDING };
                Add(retry);
            });
        }
    }

    private static RoundedButton button(string text, Action action) => new() { Text = text, Action = action, Width = 92, Height = 30 };
    private void notice(string text) => Add(new OsuSpriteText { Text = text, Margin = new MarginPadding { Left = WaveOverlayContainer.HORIZONTAL_PADDING, Top = 12 } });

    protected override void Dispose(bool isDisposing)
    {
        cancel();
        base.Dispose(isDisposing);
    }

    private partial class StandingsTable(int page, Entry[] entries, RankingsScope scope, Action<APIUser> openProfile) : RankingsTable<Entry>(page, entries)
    {
        private partial class PlayerNameLink(string? color) : LinkFlowContainer(t => t.Font = OsuFont.GetFont(size: TEXT_SIZE))
        {
            protected override DrawableLinkCompiler CreateLinkCompiler(ITextPart textPart)
            {
                var link = base.CreateLinkCompiler(textPart);
                if (color != null) link.IdleColour = Colour4.FromHex(color);
                return link;
            }
        }

        protected override CountryCode GetCountryCode(Entry item) => item.Country;
        protected override Drawable[] CreateFlagContent(Entry item)
        {
            if (item.UserId is not > 1)
            {
                RowText text = item.NameColor is string color ? new RowText { Colour = Colour4.FromHex(color) } : new ColouredRowText();
                text.Text = item.Name;
                text.Anchor = text.Origin = Anchor.CentreLeft;
                return [text];
            }

            var user = new APIUser { Id = item.UserId.Value, Username = item.Name, CountryCode = item.Country };
            var name = new PlayerNameLink(item.NameColor)
            {
                AutoSizeAxes = Axes.X, RelativeSizeAxes = Axes.Y, TextAnchor = Anchor.CentreLeft
            };
            name.AddLink(item.Name, () => openProfile(user));
            return [new ClickableAvatar(user) { Size = new Vector2(20), Action = () => openProfile(user) }, name];
        }

        protected override Drawable[] CreateRowContent(int index, Entry item) => base.CreateRowContent(item.Rank - 1, item);

        protected override RankingsTableColumn[] CreateAdditionalHeaders()
        {
            RankingsTableColumn column(LocalisableString label, bool highlighted = false) =>
                new(label, Anchor.Centre, new Dimension(GridSizeMode.AutoSize), highlighted);

            RankingsTableColumn[] scores = scope == RankingsScope.Score
                ? [column(RankingsStrings.StatTotalScore), column(RankingsStrings.StatRankedScore, true)]
                : [column(RankingsStrings.StatPerformance, true)];
            return [column(RankingsStrings.StatAccuracy), column(RankingsStrings.StatPlayCount), ..scores,
                    column(RankingsStrings.Statss), column(RankingsStrings.Stats), column(RankingsStrings.Stata)];
        }

        protected override Drawable[] CreateAdditionalContent(Entry item) =>
        [
            new ColouredRowText { Text = item.Accuracy?.ToString("P2") ?? "—" },
            new ColouredRowText { Text = item.Plays?.ToString("N0") ?? "—" },
            ..(scope == RankingsScope.Score
                ? new Drawable[] { new ColouredRowText { Text = item.Total.ToString("N0") }, new RowText { Text = item.RankedScore.ToString("N0") } }
                : new Drawable[] { new RowText { Text = item.PP.ToString("N0") } }),
            new ColouredRowText { Text = item.SS?.ToString("N0") ?? "—" },
            new ColouredRowText { Text = item.S?.ToString("N0") ?? "—" },
            new ColouredRowText { Text = item.A?.ToString("N0") ?? "—" }
        ];
    }
}
