using System;
using System.Linq;
using System.Collections.Generic;
using System.Net.Http.Json;
using System.Threading.Tasks;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Allocation;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Overlays;
using osu.Game.Overlays.Profile;
using osu.Game.Overlays.Profile.Header.Components;
using osu.Framework.Localisation;
using osu.Framework.Graphics.Textures;
using osu.Framework.Graphics.Sprites;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Online.Leaderboards;
using osu.Game.Overlays.Profile.Sections;
using osu.Game.Overlays.Profile.Sections.Historical;
using osu.Game.Scoring;
using osu.Game.Users;
using osu.Game.Rulesets.UI;
using osuTK;

namespace osu.Game.Rulesets.Piano;

// Use a profile-local selector. The stock selector sends every selected mode to the osu! web API.
internal partial class PianoProfileSelector(ProfileRulesetSelector original, RulesetInfo piano, Action<bool> select)
    : OverlayRulesetSelector
{
    protected override void LoadComplete()
    {
        base.LoadComplete();
        AddItem(piano);
    }

    public void Display(UserProfileData profile, bool showPiano)
    {
        Current.Value = showPiano ? piano : original.Current.Value ?? profile.Ruleset;
        foreach (var tab in TabContainer.OfType<ProfileRulesetTabItem>())
            tab.IsDefault = tab.Value.ShortName == profile.User.PlayMode;
    }

    protected override TabItem<RulesetInfo> CreateTabItem(RulesetInfo value) => new ModeTab(value, () =>
    {
        bool selected = value.Equals(piano);
        if (!selected) original.Current.Value = value;
        select(selected);
    });

    private partial class ModeTab(RulesetInfo value, Action activate) : ProfileRulesetTabItem(value)
    {
        protected override void OnActivatedByUser()
        {
            base.OnActivatedByUser();
            activate();
        }
    }
}

internal partial class PianoProfileView(LargeTextureStore medalTextures) : FillFlowContainer
{
    private sealed record Play(string Title, string Difficulty, long Total, double Accuracy, decimal Pp, string Grade, DateTimeOffset Date, string? Artist, string[]? Mods);

    private sealed record Stats(int? GlobalRank, int? CountryRank, decimal Pp, long RankedScore, long TotalScore,
                                int PlayCount, double? Accuracy, long TotalHits, int MaxCombo, Dictionary<string, int>? GradeCounts,
                                Play[]? BestPerformances, Play[]? RecentScores, int[]? RankHistory, Dictionary<string, int>? MonthlyPlays, Dictionary<string, DateTimeOffset>? Medals, long? TotalPlaySeconds);

    private readonly ProfileValueDisplay global = new(true) { Title = "Global Ranking" };
    private readonly ProfileValueDisplay country = new(true) { Title = "Country Ranking" };
    private readonly ProfileValueDisplay medalCount = new() { Title = "Medals" };
    private readonly ProfileValueDisplay playTime = new() { Title = "Total Play Time" };
    private readonly ProfileValueDisplay pp = new() { Title = "pp" };
    private readonly OsuSpriteText rankedScore = new();
    private readonly OsuSpriteText accuracy = new();
    private readonly OsuSpriteText plays = new();
    private readonly OsuSpriteText total = new();
    private readonly OsuSpriteText hits = new();
    private readonly OsuSpriteText hitsPerPlay = new();
    private readonly OsuSpriteText combo = new();
    private readonly OsuSpriteText status = new();
    private readonly GridContainer values = new();
    public readonly FillFlowContainer Panels = new()
    {
        RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Direction = FillDirection.Vertical,
        Padding = new MarginPadding { Horizontal = 10, Vertical = 10 }, Spacing = new Vector2(0, 10)
    };
    private readonly FillFlowContainer grades = new()
    {
        AutoSizeAxes = Axes.Both, Direction = FillDirection.Horizontal, Spacing = new Vector2(5, 0),
        Anchor = Anchor.BottomRight, Origin = Anchor.BottomRight
    };
    private readonly RankGraph graph = new() { RelativeSizeAxes = Axes.Both };
    private partial class AccuracyGraph : UserGraph<DateTimeOffset, double>
    {
        public void SetPlays(Play[] plays) => Data = plays.Reverse()
            .Select(play => KeyValuePair.Create(play.Date, play.Accuracy)).ToArray();
        protected override float GetDataPointHeight(double accuracy) => (float)accuracy;
        protected override UserGraphTooltipContent GetTooltipContent(DateTimeOffset date, double accuracy) => new()
        {
            Name = "Hit accuracy", Count = accuracy.ToString("P2"), Time = date.LocalDateTime.ToString("g")
        };
    }

    private readonly AccuracyGraph accuracyGraph = new() { RelativeSizeAxes = Axes.Both, Padding = new MarginPadding { Top = 16 } };
    private readonly OsuSpriteText historyHint = new() { Anchor = Anchor.Centre, Origin = Anchor.Centre, Font = OsuFont.GetFont(size: 12) };
    [Resolved] private OverlayColourProvider palette { get; set; } = null!;
    [Resolved] private OsuColour colours { get; set; } = null!;

    private partial class MedalsPanel : ProfileSection
    {
        public override LocalisableString Title => "Medals";
        public override string Identifier => "piano-medals";
    }

    private partial class ScoresPanel : ProfileSection
    {
        public override LocalisableString Title => "Scores";
        public override string Identifier => "piano-scores";
    }

    private partial class HistoryPanel : ProfileSection
    {
        public override LocalisableString Title => "Historical";
        public override string Identifier => "piano-history";
    }

    private readonly PianoRuleset piano = new();
    private int request;

    [BackgroundDependencyLoader]
    private void load(OverlayColourProvider colours)
    {
        RelativeSizeAxes = Axes.X;
        AutoSizeAxes = Axes.Y;
        Direction = FillDirection.Vertical;
        Padding = new MarginPadding { Horizontal = WaveOverlayContainer.HORIZONTAL_PADDING, Vertical = 12 };
        Add(status);
        var labels = column();
        var numbers = column();
        foreach (var (label, number) in new[] { ("Ranked Score", rankedScore), ("Hit Accuracy", accuracy),
                     ("Play Count", plays), ("Total Score", total), ("Total Hits", hits),
                     ("Hits Per Play", hitsPerPlay), ("Maximum Combo", combo) })
        {
            labels.Add(new ExtendedDetails.ExtendedDetailsEntryLabel(colours) { Text = label });
            number.Font = OsuFont.Default.With(size: 12, weight: FontWeight.Bold);
            number.Colour = colours.Content2;
            numbers.Add(number);
        }

        var ranks = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Direction = FillDirection.Full,
            Spacing = new Vector2(20, 4), Children = new Drawable[] { global, country }
        };
        values.RelativeSizeAxes = Axes.X;
        values.AutoSizeAxes = Axes.Y;
        values.RowDimensions = new[] { new Dimension(GridSizeMode.AutoSize) };
        values.ColumnDimensions = new[] { new Dimension(), new Dimension(GridSizeMode.Absolute, 32), new Dimension(GridSizeMode.AutoSize) };
        values.Content = new[] { new Drawable[] {
            new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 15), Children = new Drawable[] {
                    ranks, new Container { RelativeSizeAxes = Axes.X, Height = 60, Children = new Drawable[] { graph, accuracyGraph, historyHint } },
                    new Container { RelativeSizeAxes = Axes.X, Height = 38, Children = new Drawable[] {
                        new FillFlowContainer { AutoSizeAxes = Axes.Both, Direction = FillDirection.Horizontal,
                            Spacing = new Vector2(10, 0), Children = new Drawable[] { medalCount, pp, playTime } }, grades } }
                }
            },
            new Box { Width = 2, RelativeSizeAxes = Axes.Y, Anchor = Anchor.TopCentre, Origin = Anchor.TopCentre, Colour = colours.Background6 },
            new Container
            {
                Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft,
                AutoSizeAxes = Axes.Both, Masking = true, CornerRadius = 6,
                Children = new Drawable[] {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = colours.Background4 },
                    new FillFlowContainer
                    {
                        AutoSizeAxes = Axes.Both, Direction = FillDirection.Horizontal,
                        Padding = new MarginPadding { Horizontal = 12, Vertical = 14 }, Spacing = new Vector2(20, 0),
                        Children = new Drawable[] { labels, numbers }
                    }
                }
            }
        }};
        Add(values);
    }


    private static ScoreRank parseGrade(string grade) => grade == "SS" ? ScoreRank.X : Enum.Parse<ScoreRank>(grade);

    private void addMedals(Dictionary<string, DateTimeOffset> earned)
    {
        var panel = new MedalsPanel();
        var gallery = new FillFlowContainer { RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Full, Spacing = new Vector2(10, 8) };
        foreach (var medal in PianoMedal.All)
        {
            bool unlocked = earned.TryGetValue(medal.Id, out var date);
            gallery.Add(new ProfileItemContainer
            {
                RelativeSizeAxes = Axes.None, Size = new Vector2(248, 78),
                Children = new Drawable[] {
                    new Sprite { Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft, X = 6,
                        Size = new Vector2(58), Texture = medalTextures.Get(medal.ToMedal().ImageUrl), Alpha = unlocked ? 1 : 0.32f },
                    new FillFlowContainer { Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft, X = 70, Width = 172,
                        AutoSizeAxes = Axes.Y, Direction = FillDirection.Vertical, Children = new Drawable[] {
                            new OsuSpriteText { RelativeSizeAxes = Axes.X, AllowMultiline = true, Text = medal.Name, Font = OsuFont.GetFont(size: 15, weight: FontWeight.Bold) },
                            new OsuSpriteText { RelativeSizeAxes = Axes.X, AllowMultiline = true, Text = medal.Description, Font = OsuFont.GetFont(size: 12) },
                            new OsuSpriteText { Text = unlocked ? $"Unlocked {date.LocalDateTime:d}" : "Locked",
                                Font = OsuFont.GetFont(size: 12), Colour = unlocked ? palette.Highlight1 : palette.Foreground1 }
                        } }
                }
            });
        }
        panel.Add(gallery);
        Panels.Add(panel);
    }

    private void addPlays(ProfileSection panel, string title, Play[] plays, string empty)
    {
        panel.Add(new ProfileSubsectionHeader(title, CounterVisibilityState.AlwaysHidden));
        if (plays.Length == 0)
            panel.Add(new OsuSpriteText { Text = empty, Colour = palette.Foreground1, Font = OsuFont.Default.With(size: 14) });
        foreach (var play in plays)
        {
            var icons = new FillFlowContainer { AutoSizeAxes = Axes.Both, Direction = FillDirection.Horizontal,
                Anchor = Anchor.CentreRight, Origin = Anchor.CentreRight, Spacing = new Vector2(2, 0) };
            foreach (var acronym in play.Mods ?? Array.Empty<string>())
                if (piano.CreateModFromAcronym(acronym) is { } mod)
                    icons.Add(new ModIcon(mod) { Scale = new Vector2(0.35f) });
            panel.Add(new ProfileItemContainer
            {
                RelativeSizeAxes = Axes.X, Height = 40, Margin = new MarginPadding { Bottom = 3 },
                Child = new GridContainer
                {
                    RelativeSizeAxes = Axes.Both, Padding = new MarginPadding { Left = 20 },
                    ColumnDimensions = new[] { new Dimension(GridSizeMode.Absolute, 60), new Dimension(),
                        new Dimension(GridSizeMode.AutoSize), new Dimension(GridSizeMode.Absolute, 85), new Dimension(GridSizeMode.Absolute, 95) },
                    Content = new[] { new Drawable[] {
                        new DrawableRank(parseGrade(play.Grade)) { RelativeSizeAxes = Axes.None, Size = new Vector2(40,20),
                            Anchor = Anchor.Centre, Origin = Anchor.Centre },
                        new Container { RelativeSizeAxes = Axes.Both, Padding = new MarginPadding { Vertical = 4 }, Children = new Drawable[] {
                            new TruncatingSpriteText { RelativeSizeAxes = Axes.X, Text = string.IsNullOrEmpty(play.Artist) ? play.Title : $"{play.Title} by {play.Artist}", Font = OsuFont.Default.With(size: 14, weight: FontWeight.SemiBold) },
                            new GridContainer { RelativeSizeAxes = Axes.X, Height = 15, Anchor = Anchor.BottomLeft, Origin = Anchor.BottomLeft,
                                ColumnDimensions = new[] { new Dimension(GridSizeMode.AutoSize), new Dimension() },
                                Content = new[] { new Drawable[] { new DrawableDate(play.Date, 12) { Colour = palette.Foreground1, Margin = new MarginPadding { Right = 10 } },
                                    new TruncatingSpriteText { RelativeSizeAxes = Axes.X, Text = play.Difficulty, Colour = colours.Yellow, Font = OsuFont.Default.With(size: 12) } } } }
                        } },
                        icons,
                        new FillFlowContainer { AutoSizeAxes = Axes.Both, Direction = FillDirection.Vertical, Anchor = Anchor.Centre, Origin = Anchor.Centre,
                            Children = new Drawable[] { new OsuSpriteText { Text = play.Accuracy.ToString("P2"), Colour = colours.Yellow, Font = OsuFont.Default.With(size: 14, weight: FontWeight.Bold) },
                                new OsuSpriteText { Text = play.Total.ToString("N0"), Font = OsuFont.Default.With(size: 12) } } },
                        new Container { RelativeSizeAxes = Axes.Both, Children = new Drawable[] {
                            new Box { RelativeSizeAxes = Axes.Both, Colour = palette.Background3 },
                            new OsuSpriteText { Anchor = Anchor.Centre, Origin = Anchor.Centre, Text = $"{play.Pp:N2} pp",
                                Colour = palette.Highlight1, Font = OsuFont.Default.With(size: 15, weight: FontWeight.Bold) } } }
                    }}
                }
            });
        }
    }

    private static FillFlowContainer column() => new()
    {
        AutoSizeAxes = Axes.Both, Direction = FillDirection.Vertical, Spacing = new Vector2(0, 4)
    };

    public void Refresh(string username)
    {
        status.Text = "Loading Piano statistics…";
        status.Show();
        values.Hide();
        Panels.Clear();
        grades.Clear();
        _ = fetch(username, ++request);
    }

    private static string rank(int? value) => value.HasValue ? $"#{value.Value:N0}" : "—";

    private async Task fetch(string username, int generation)
    {
        try
        {
            var data = await PianoOnline.Client.GetFromJsonAsync<Stats>($"players/{Uri.EscapeDataString(username)}/stats").ConfigureAwait(false)
                       ?? throw new InvalidOperationException();
            Schedule(() =>
            {
                if (generation != request) return;
                global.Content.Text = rank(data.GlobalRank);
                country.Content.Text = rank(data.CountryRank);
                medalCount.Content.Text = data.Medals == null ? "—" : PianoMedal.All.Count(m => data.Medals.ContainsKey(m.Id)).ToString();
                if (data.Medals != null) addMedals(data.Medals);
                var elapsed = TimeSpan.FromSeconds(data.TotalPlaySeconds ?? 0);
                playTime.Content.Text = data.TotalPlaySeconds.HasValue
                    ? elapsed.ToString(elapsed.Days > 0 ? @"d'd 'h'h 'm'm'" : @"h'h 'm'm'") : "—";
                playTime.Content.TooltipText = "Calculated from completed Piano replays, adjusted for playback speed.";
                pp.Content.Text = data.Pp.ToString("N2");
                rankedScore.Text = data.RankedScore.ToString("N0");
                accuracy.Text = data.Accuracy?.ToString("P2") ?? "—";
                plays.Text = data.PlayCount.ToString("N0");
                total.Text = data.TotalScore.ToString("N0");
                hits.Text = data.TotalHits.ToString("N0");
                hitsPerPlay.Text = data.PlayCount == 0 ? "—" : (data.TotalHits / data.PlayCount).ToString("N0");
                combo.Text = data.MaxCombo.ToString("N0");
                if (data.GradeCounts != null)
                {
                    foreach (var grade in new[] { "SS", "S", "A", "B" })
                        grades.Add(new FillFlowContainer
                        {
                            Width = 44, AutoSizeAxes = Axes.Y, Direction = FillDirection.Vertical,
                            Children = new Drawable[] {
                                new DrawableRank(parseGrade(grade)) { RelativeSizeAxes = Axes.X, Height = 22 },
                                new OsuSpriteText { Anchor = Anchor.TopCentre, Origin = Anchor.TopCentre,
                                    Font = OsuFont.GetFont(size: 12, weight: FontWeight.Bold), Text = data.GradeCounts.GetValueOrDefault(grade).ToString("N0") }
                            }
                        });
                }
                bool hasTrend = data.RankHistory?.Count(r => r > 0) >= 2;
                graph.Alpha = hasTrend ? 1 : 0;
                var recent = data.RecentScores ?? Array.Empty<Play>();
                accuracyGraph.Alpha = !hasTrend && recent.Length >= 2 ? 1 : 0;
                accuracyGraph.SetPlays(recent);
                historyHint.Anchor = historyHint.Origin = Anchor.TopLeft;
                historyHint.Text = hasTrend ? "" : recent.Length >= 2 ? $"Hit accuracy · last {recent.Length} plays"
                    : recent.Length == 1 ? $"Latest hit accuracy · {recent[0].Accuracy:P2}" : "No plays yet";
                graph.Statistics.Value = new UserStatistics { IsRanked = data.GlobalRank.HasValue,
                    RankHistory = new APIRankHistory { Data = data.RankHistory ?? Array.Empty<int>() } };
                var scores = new ScoresPanel();
                if (data.BestPerformances != null)
                    addPlays(scores, "Best Performance", data.BestPerformances, "No plays worth pp yet");
                if (data.RecentScores != null)
                    addPlays(scores, "Recent Scores", data.RecentScores, "No uploaded scores yet");
                Panels.Add(scores);
                if (data.MonthlyPlays != null)
                {
                    var historical = new HistoryPanel();
                    historical.Add(new ProfileSubsectionHeader("Play History · last 12 months", CounterVisibilityState.AlwaysHidden));
                    var today = DateTime.UtcNow;
                    var month = new DateTime(today.Year, today.Month, 1);
                    var months = Enumerable.Range(-11, 12).Select(i => month.AddMonths(i)).Select(date =>
                        new APIUserHistoryCount { Date = date, Count = data.MonthlyPlays.GetValueOrDefault(date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)) }).ToArray();
                    if (months.Any(m => m.Count > 0))
                        historical.Add(new ProfileLineChart("Plays") { Values = months });
                    else
                        historical.Add(new OsuSpriteText { Text = "No uploads in the last 12 months", Colour = palette.Foreground1 });
                    Panels.Add(historical);
                }
                status.Hide();
                values.Show();
            });
        }
        catch (Exception error)
        {
            osu.Framework.Logging.Logger.Log($"Piano statistics unavailable: {error.Message}");
            Schedule(() => { if (generation == request) status.Text = "Piano statistics unavailable"; });
        }
    }
}
