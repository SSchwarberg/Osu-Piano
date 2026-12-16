using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using osu.Framework.Platform;
using osu.Framework.Graphics.Textures;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Logging;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Game.Beatmaps;
using osu.Game.Online;
using osu.Game.Online.API;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Online.Leaderboards;
using osu.Game.Overlays;
using osu.Game.Overlays.Mods;
using osu.Game.Rulesets.Mods;
using osu.Game.Overlays.Profile;
using osu.Game.Overlays.Profile.Header.Components;
using osu.Game.Overlays.Profile.Header;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays.Notifications;
using osu.Game.Rulesets.Mania.Scoring;
using osu.Game.Scoring;
using osu.Game.Database;
using osu.Game.Screens.Ranking;
using osu.Game.Screens.Ranking.Expanded.Statistics;
using osu.Framework.Localisation;
using osu.Game.Screens.Play;
using osu.Game.Screens.Play.Leaderboards;
using osu.Game.Screens.Select;
using osu.Game.Users;

namespace osu.Game.Rulesets.Piano;

// One adapter per host game, including stock lazer. The toolbar constructs a ruleset icon at startup.
internal partial class PianoNativeOnline : Component
{
    private static readonly ConditionalWeakTable<OsuGame, PianoNativeOnline> adapters = new();

    public static void Attach(OsuGame game)
    {
        if (adapters.TryGetValue(game, out _)) return;
        var adapter = new PianoNativeOnline();
        adapters.Add(game, adapter);
        game.Add(adapter);
        game.Add(new PianoArchiveDrop());
    }

    [Resolved] private LeaderboardManager manager { get; set; } = null!;
    [Resolved] private LocalUserStatisticsProvider statistics { get; set; } = null!;
    [Resolved] private OsuGame game { get; set; } = null!;
    [Resolved] private IAPIProvider api { get; set; } = null!;
    [Resolved] private IBindable<RulesetInfo> mode { get; set; } = null!;
    [Resolved] private IBindable<WorkingBeatmap> map { get; set; } = null!;
    [Resolved] private INotificationOverlay notifications { get; set; } = null!;

    [Resolved] private BeatmapManager beatmaps { get; set; } = null!;
    [Resolved] private RulesetStore rulesets { get; set; } = null!;
    private SoloSpectatorScreen? watchScreen;
    private RoundedButton? pianoWatch;
    private bool findingSession;

    private readonly Bindable<LeaderboardScores?> board = new();
    private int boardRequest;
    private bool publishingBoardFailure;
    [Resolved] private UserProfileOverlay profiles { get; set; } = null!;
    private ProfileHeader? attachedHeader;
    private PianoProfileSelector? profileSelector;
    private PianoProfileView? pianoStats;
    private bool showPianoProfile;
    private SectionsContainer<ProfileSection>? styledSections;
    private UserProfileData? displayedProfile;
    private int profileRequest;
    private int replayRequest;
    private int revision;
    private LargeTextureStore medalTextures = null!;
    private readonly HashSet<string> queuedMedals = new();


    // Stock lazer exposes the cache as read-only. Its protected publisher refreshes all native rank panels.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "UpdateStatistics")]
    private static extern void publishStatistics(LocalUserStatisticsProvider provider, UserStatistics value, RulesetInfo ruleset, Action<UserStatisticsUpdate>? callback);

    [BackgroundDependencyLoader]
    private void load(LoginOverlay login, GameHost host)
    {
        medalTextures = new LargeTextureStore(host.Renderer, host.CreateTextureLoaderStore(new PianoMedalResources()));
        login.State.BindValueChanged(e =>
        {
            if (e.NewValue == Visibility.Visible) Schedule(refreshProfile);
        });
    }

    protected override void LoadComplete()
    {
        base.LoadComplete();
        PianoPrivacy.Account = api;
        startRankedRevisionRefresh();
        PianoOnline.ScoreAccepted += scoreAccepted;
        Scheduler.AddDelayed(checkMedals, 60000, true);
        Scheduler.AddDelayed(checkLivePlayer, 1800, true);
        board.BindTo((Bindable<LeaderboardScores?>)manager.Scores);
        board.BindValueChanged(e =>
        {
            if (PianoPrivacy.Current == null || publishingBoardFailure || e.NewValue?.FailState is not (LeaderboardFailState.RulesetUnavailable or LeaderboardFailState.NotLoggedIn)) return;
            var criteria = manager.CurrentCriteria;
            if (criteria?.Ruleset?.ShortName != "piano" || criteria.Beatmap == null ||
                criteria.Scope == BeatmapLeaderboardScope.Local) return;

            int request = ++boardRequest;
            Schedule(() =>
            {
                if (!currentBoard(criteria, request)) return;
                board.Value = null;
                _ = fetchBoard(criteria, request);
            });
        }, true);
        mode.BindValueChanged(_ => Schedule(() =>
        {
            refreshProfile();
            updateProfileView();
        }), true);
        rankings.State.BindValueChanged(e =>
        {
            if (e.NewValue == Visibility.Visible) Schedule(attachRankings);
        });
        profiles.State.BindValueChanged(e => Schedule(() =>
        {
            if (e.NewValue == Visibility.Visible && e.OldValue != Visibility.Visible)
                showPianoProfile = mode.Value?.ShortName == "piano";
            displayedProfile = null;
            updateProfileView();
        }));
        api.LocalUser.BindValueChanged(_ => Schedule(() =>
        {
            refreshProfile();
            if (manager.CurrentCriteria is { Ruleset.ShortName: "piano" } active && social(active.Scope))
                manager.FetchWithCriteria(active, true);
        }));
        api.LocalUserState.Friends.BindCollectionChanged((_, _) => Scheduler.AddOnce(refreshFriends));
        Scheduler.AddDelayed(() =>
        {
#if PIANO_STANDALONE
            var songSelect = game.ScreenStack?.CurrentScreen as SongSelect;
            if (songSelect != lastModScreen && songSelect != null) attachTrainingColumns();
            lastModScreen = songSelect;
#endif
            attachRankings();
            updateResultsPerformance();
            int uploaded = Volatile.Read(ref PianoOnline.UploadRevision);
            if (game.ScreenStack?.CurrentScreen is ResultsScreen { Score: { } played } results &&
                played.Ruleset.ShortName == "piano" && played.BeatmapInfo?.Ruleset.ShortName == "piano" &&
                results.ChildrenOfType<CollectionButton>().FirstOrDefault()?.Parent is FillFlowContainer buttons)
            {
                var voting = buttons.Children.OfType<PianoDifficultyVote>().FirstOrDefault();
                if (voting == null) buttons.Add(voting = new PianoDifficultyVote(api, played.BeatmapHash));
                voting.Refresh(uploaded);
            }
            // The host can replace the profile header after loading the viewed player's colour scheme.
            updateProfileView(force: revision != uploaded);
            if (revision == uploaded) return;
            revision = uploaded;
            refreshProfile();
            if (manager.CurrentCriteria is { Ruleset.ShortName: "piano", Scope: not BeatmapLeaderboardScope.Local } current)
                manager.FetchWithCriteria(current, true);
        }, 1000, true);
    }

#if PIANO_STANDALONE
    // Stock lazer has a fixed set of mod columns. Piano reserves the otherwise empty
    // Fun column for Training. Bind to each overlay so switching rulesets restores its label.
    private SongSelect? lastModScreen;
    private readonly ConditionalWeakTable<ModSelectOverlay, ModColumn> practiceColumns = new();
    private void attachTrainingColumns()
    {
        foreach (var overlay in game.ChildrenOfType<ModSelectOverlay>())
        {
            if (practiceColumns.TryGetValue(overlay, out _)) continue;
            var column = overlay.ChildrenOfType<ModColumn>().FirstOrDefault(c => c.ModType == ModType.Fun);
            if (column == null) continue;
            practiceColumns.Add(overlay, column);
            overlay.AvailableMods.BindValueChanged(change =>
            {
                var mods = change.NewValue.GetValueOrDefault(ModType.Fun);
                column.HeaderText = mods is { Count: > 0 } && mods.All(state => state.Mod is PianoModStopMotion)
                    ? "Training" : "Fun";
            }, true);
        }
    }
#endif

    [Resolved] private RealmAccess realm { get; set; } = null!;
    private readonly Dictionary<Guid, (double Pp, DateTime Expires)> pendingPerformance = new();
    private readonly ConditionalWeakTable<PerformanceStatistic, ScoreInfo> updatedStatistics = new();

    private void scoreAccepted(Guid id, double pp) => Schedule(() =>
    {
        pendingPerformance[id] = (pp, DateTime.UtcNow.AddMinutes(2));
        updatedStatistics.Clear();
        updateResultsPerformance();
    });

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "performance")]
    private static extern ref Bindable<int> displayedPerformance(PerformanceStatistic statistic);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_TooltipText")]
    private static extern void setPerformanceTooltip(PerformanceStatistic statistic, LocalisableString tooltip);

    private void updateResultsPerformance()
    {
        // Upload can finish on either side of lazer importing the local replay.
        foreach (var entry in pendingPerformance.ToArray())
        {
            if (realm.Run(r => r.Find<ScoreInfo>(entry.Key) != null))
                realm.Write(r =>
                {
                    if (r.Find<ScoreInfo>(entry.Key) is { } saved) saved.PP = entry.Value.Pp;
                });
            else if (DateTime.UtcNow < entry.Value.Expires) continue;
            pendingPerformance.Remove(entry.Key);
        }

        if (game.ScreenStack?.CurrentScreen is not ResultsScreen results) return;
        foreach (var panel in results.ChildrenOfType<ScorePanel>())
        {
            var score = panel.Score;
            if (score.Ruleset.ShortName != "piano") continue;
            var statistic = panel.ChildrenOfType<PerformanceStatistic>().FirstOrDefault();
            if (statistic == null || !statistic.IsLoaded || updatedStatistics.TryGetValue(statistic, out _)) continue;
            double? pp = pendingPerformance.TryGetValue(score.ID, out var accepted) ? accepted.Pp
                : realm.Run(r => r.Find<ScoreInfo>(score.ID)?.PP) ?? score.PP;
            updatedStatistics.Add(statistic, score);
            if (pp == null) continue;
            displayedPerformance(statistic).Value = (int)Math.Round(pp.Value, MidpointRounding.AwayFromZero);
            setPerformanceTooltip(statistic, "Performance points awarded by osu!piano for this play.");
            statistic.Alpha = 1;
        }
    }

    private async void checkLivePlayer()
    {
        var screen = game.ScreenStack?.CurrentScreen as SoloSpectatorScreen;
        if (watchScreen != screen)
        {
            pianoWatch?.Expire();
            watchScreen = screen;
            pianoWatch = null;
        }
        if (PianoPrivacy.Current == null)
        {
            pianoWatch?.Expire();
            pianoWatch = null;
            return;
        }
        if (screen == null || findingSession) return;
        var panel = screen.ChildrenOfType<UserGridPanel>().FirstOrDefault();
        if (panel == null) return;
        findingSession = true;
        PianoLiveSession? session = null;
        try
        {
            session = await PianoOnline.Client.GetFromJsonAsync<PianoLiveSession>($"live/users/{panel.User.Id}").ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException) { }
        Schedule(() =>
        {
            findingSession = false;
            if (!screen.IsCurrentScreen()) return;
            if (session == null || session.UserId != panel.User.Id)
            {
                pianoWatch?.Hide();
                return;
            }
            if (pianoWatch == null)
            {
                var stack = screen.ChildrenOfType<FillFlowContainer>().FirstOrDefault(c => c.Children.Any(child => child is RoundedButton));
                if (stack == null) return;
                stack.Add(pianoWatch = new RoundedButton { Width = 320, Height = 40, Anchor = Anchor.Centre, Origin = Anchor.Centre });
            }
            var mapInfo = beatmaps.QueryBeatmap(b => b.Hash == session.Map);
            pianoWatch.Show();
            pianoWatch.Enabled.Value = mapInfo != null;
            pianoWatch.Text = mapInfo == null ? "Install the matching Piano beatmap to watch" : $"Watch {session.Pitches.Length}K osu!Piano live";
            pianoWatch.Action = () =>
            {
                var piano = rulesets.GetRuleset("piano");
                if (mapInfo == null || piano == null || !screen.IsCurrentScreen()) return;
                var info = new ScoreInfo(mapInfo, piano) { User = panel.User, ModsJson = session.ModsJson };
                info.Mods = [.. info.Mods, new PianoReplayLayout
                {
                    Pitches = { Value = string.Join(',', session.Pitches) },
                    PreferWhiteKeys = { Value = true },
                    MiddleKeyOnRight = { Value = session.MiddleKeyOnRight },
                    SpaceRepeats = { Value = session.SpaceRepeats }
                }];
                var score = new Score { ScoreInfo = info, Replay = { HasReceivedAllFrames = false } };
                screen.Beatmap.Value = beatmaps.GetWorkingBeatmap(mapInfo);
                screen.Ruleset.Value = piano;
                screen.Push(new SpectatorPlayerLoader(score, () => new PianoLivePlayer(score, session.Id)));
            };
        });
    }

    private static bool social(BeatmapLeaderboardScope scope) => scope is BeatmapLeaderboardScope.Friend or BeatmapLeaderboardScope.Team;

    private void refreshFriends()
    {
        if (manager.CurrentCriteria is { Ruleset.ShortName: "piano", Scope: BeatmapLeaderboardScope.Friend } active)
            manager.FetchWithCriteria(active, true);
    }

    private bool currentBoard(LeaderboardCriteria criteria, int request) =>
        request == boardRequest && ReferenceEquals(manager.CurrentCriteria, criteria);

    private static string country(APIUser user) => user.CountryCode.ToString() is { Length: 2 } code ? code : "";

    private async Task register(APIUser user)
    {
        using var request = PianoOnline.AccountRequest(api, user.Id, "players");
        if (request == null) return;
        // The local HTTP server uses Content-Length to bound the request body.
        using var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(new { player = user.Username, country = country(user), userId = user.Id, teamId = user.Team?.Id ?? 0 }));
        content.Headers.ContentType = new("application/json");
        request.Content = content;
        using var response = await PianoOnline.Client.SendAsync(request).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    private void refreshProfile()
    {
        int request = ++profileRequest;
        if (mode.Value?.ShortName == "piano" && PianoPrivacy.Current != null)
        {
            _ = fetchProfile(mode.Value, api.LocalUser.Value, request);
            checkMedals();
        }
    }

    private sealed record Rank(int? GlobalRank, int? CountryRank, decimal Pp);

    private static async Task<Rank> getRank(string username) =>
        await PianoOnline.Client.GetFromJsonAsync<Rank>($"players/{Uri.EscapeDataString(username)}/rank").ConfigureAwait(false)
        ?? throw new JsonException("Missing Piano profile statistics.");

    private void updateProfileView(bool force = false)
    {
        if (profiles.State.Value != Visibility.Visible) return;
        if (PianoPrivacy.Current == null)
        {
            if (profileSelector == null) return;
            showPianoProfile = false;
        }
        var header = profiles.Header;
        if (attachedHeader != header)
        {
            if (attachedHeader != null) attachedHeader.User.ValueChanged -= profileChanged;
            attachedHeader = header;
            header.User.ValueChanged += profileChanged;
            profileSelector = null;
            pianoStats = null;
            displayedProfile = null;
        }

        if (header.User.Value is not { } profile || header.Parent is not SectionsContainer<ProfileSection> sections) return;
        if (profileSelector == null)
        {
            var original = header.ChildrenOfType<ProfileRulesetSelector>().FirstOrDefault();
            var details = header.ChildrenOfType<DetailHeaderContainer>().FirstOrDefault();
            if (original?.Parent is not Container controls || details?.Parent is not FillFlowContainer flow ||
                rulesets.GetRuleset("piano") is not { } piano) return;

            pianoStats = new PianoProfileView(medalTextures);
            var children = flow.Children.ToArray();
            flow.Add(pianoStats);
            flow.Add(pianoStats.Panels);
            flow.SetLayoutPosition(pianoStats.Panels, children.Length);
            for (int i = 0; i < children.Length; i++)
                flow.SetLayoutPosition(children[i], i);
            flow.SetLayoutPosition(pianoStats, Array.IndexOf(children, details) + 0.5f);
            profileSelector = new PianoProfileSelector(original, piano, selected =>
            {
                showPianoProfile = selected;
                updateProfileView(force: true);
            }) { Anchor = Anchor.CentreRight, Origin = Anchor.CentreRight };
            original.Hide();
            controls.Add(profileSelector);
        }

        if (!profileSelector.IsLoaded) return;
        if (!force && displayedProfile == profile && styledSections == sections) return;
        displayedProfile = profile;
        styledSections = sections;
        profileSelector.Display(profile, showPianoProfile);
        foreach (var child in header.ChildrenOfType<DetailHeaderContainer>().Cast<Drawable>()
                                    .Concat(header.ChildrenOfType<LevelBadge>())
                                    .Concat(header.ChildrenOfType<LevelProgressBar>()))
            child.Alpha = showPianoProfile ? 0 : 1;
        foreach (var section in sections.Children)
            section.Alpha = showPianoProfile ? 0 : 1;
        if (sections.FixedHeader != null) sections.FixedHeader.Alpha = showPianoProfile ? 0 : 1;

        pianoStats!.Panels.Alpha = showPianoProfile ? 1 : 0;
        if (showPianoProfile)
        {
            pianoStats!.Show();
            pianoStats.Refresh(profile.User.Username);
        }
        else
            pianoStats!.Hide();
    }

    private void profileChanged(ValueChangedEvent<UserProfileData?> change) => Schedule(() => updateProfileView());

    private async Task fetchProfile(RulesetInfo ruleset, APIUser user, int request)
    {
        var value = new UserStatistics { User = user };
        try
        {
            await register(user).ConfigureAwait(false);
            if (PianoPrivacy.Current?.UserId != user.Id) return;
            var rank = await getRank(user.Username).ConfigureAwait(false);
            value.GlobalRank = rank.GlobalRank;
            value.CountryRank = rank.CountryRank;
            value.PP = rank.Pp;
            value.IsRanked = value.GlobalRank.HasValue;

        }
        catch (Exception error)
        {
            Logger.Log($"Could not fetch Piano profile: {error.Message}");
        }
        Schedule(() =>
        {
            if (request == profileRequest && mode.Value?.Equals(ruleset) == true && api.LocalUser.Value.Id == user.Id)
                publishStatistics(statistics, value, ruleset, null);
        });
    }

    private async void checkMedals()
    {
        var user = api.LocalUser.Value;
        if (PianoPrivacy.Current?.UserId != user.Id || mode.Value?.ShortName != "piano") return;
        try
        {
            var medals = await PianoOnline.Client.GetFromJsonAsync<Dictionary<string, DateTimeOffset>>(
                $"players/{Uri.EscapeDataString(user.Username)}/medals").ConfigureAwait(false);
            if (medals == null) return;
            Schedule(() =>
            {
                if (api.LocalUser.Value.Id == user.Id) notifyMedals(user.Id, medals);
            });
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException)
        {
            Logger.Log($"Could not check Piano medals: {e.Message}");
        }
    }

    private void notifyMedals(int userId, Dictionary<string, DateTimeOffset> earned)
    {
        if (earned.Count == 0 || game.ChildrenOfType<MedalOverlay>().FirstOrDefault() is not { IsLoaded: true } overlay) return;
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Osu-Piano", "medal-notifications", userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var medal in PianoMedal.All.Where(m => earned.ContainsKey(m.Id)).OrderBy(m => earned[m.Id]))
        {
            string marker = Path.Combine(directory, medal.Id);
            if (File.Exists(marker) || !queuedMedals.Add(marker)) continue;
            new PianoMedalAnimation(medal, medalTextures, () =>
            {
                try
                {
                    Directory.CreateDirectory(directory);
                    File.WriteAllText(marker, "");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Logger.Log($"Could not save Piano medal notification: {e.Message}");
                }
            }).Enqueue(overlay);
        }
    }

    protected override void Dispose(bool isDisposing)
    {
        if (isDisposing)
        {
            PianoOnline.ScoreAccepted -= scoreAccepted;
            medalTextures?.Dispose();
        }
        base.Dispose(isDisposing);
    }

    private async Task fetchBoard(LeaderboardCriteria criteria, int request)
    {
        var user = api.LocalUser.Value;
        var grant = PianoPrivacy.Current;
        if (grant == null || grant.UserId != user.Id) return;
        try
        {
            var source = criteria.Beatmap!;
            bool native = source.Ruleset.ShortName == "piano";
            bool eligibleConversion = PianoOnline.IsEligibleConversion(source);
            var scopeFailure = social(criteria.Scope) && !api.IsLoggedIn ? LeaderboardFailState.NotLoggedIn
                : criteria.Scope == BeatmapLeaderboardScope.Team && user.Team == null ? LeaderboardFailState.NoTeam
                : (LeaderboardFailState?)null;
            var query = new List<string>();
            if (criteria.ExactMods != null)
                query.Add("mods=" + Uri.EscapeDataString(string.Join(',', criteria.ExactMods.Select(m => m.Acronym).Order(StringComparer.Ordinal))));
            string endpoint = $"maps/{criteria.Beatmap!.Hash}/scores";
            string? friends = null;
            switch (criteria.Scope)
            {
                case BeatmapLeaderboardScope.Country:
                    query.Add("country=" + country(user));
                    break;
                case BeatmapLeaderboardScope.Friend:
                    endpoint += "/friends";
                    friends = string.Join(',', api.LocalUserState.Friends.Select(r => r.TargetID).Append(user.Id).Distinct());
                    break;
                case BeatmapLeaderboardScope.Team:
                    endpoint += "/team";
                    if (user.Team != null) query.Add($"teamId={user.Team.Id}");
                    break;
            }
            if (!await PianoOnline.AllowsScores(source.Hash, native, eligibleConversion, !native && source.Status == BeatmapOnlineStatus.Loved).ConfigureAwait(false))
                scopeFailure = LeaderboardFailState.BeatmapUnavailable;
            if (scopeFailure is { } failure)
            {
                Schedule(() =>
                {
                    if (!currentBoard(criteria, request)) return;
                    publishingBoardFailure = true;
                    try { board.Value = LeaderboardScores.Failure(failure); }
                    finally { publishingBoardFailure = false; }
                });
                return;
            }
            if (criteria.Scope != BeatmapLeaderboardScope.Global)
                await register(user).ConfigureAwait(false);
            await PianoOnline.RetryPending(api, beatmaps).ConfigureAwait(false);
            if (PianoPrivacy.Current?.Session != grant.Session) return;
            using var message = new HttpRequestMessage(HttpMethod.Get, endpoint + "?" + string.Join('&', query));
            if (friends != null) message.Headers.Add("X-Piano-Player-Ids", friends);
            using var response = await PianoOnline.Client.SendAsync(message).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var rows = await response.Content.ReadFromJsonAsync<PianoRanking[]>().ConfigureAwait(false);
            var scores = createScores(rows!, criteria);

            Schedule(() =>
            {
                if (!currentBoard(criteria, request)) return;
                board.Value = LeaderboardScores.Success(scores, 50, scores.Length, null);
                if (scores.Length > 0) bindReplayActions(criteria, request, scores, rows!.Where(r => r.HasReplay != false).Select(r => r.Id).ToHashSet());
            });
        }
        catch (Exception error)
        {
            Logger.Log($"Could not fetch Piano leaderboard: {error.Message}");
            Schedule(() => { if (currentBoard(criteria, request)) board.Value = LeaderboardScores.Failure(LeaderboardFailState.NetworkFailure); });
        }
    }

    private static ScoreInfo[] createScores(PianoRanking[] rows, LeaderboardCriteria criteria)
    {
        var processor = new ManiaScoreProcessor();
        return rows.Select((row, i) =>
        {
            var info = new ScoreInfo(criteria.Beatmap, criteria.Ruleset)
            {
                ID = row.Id, TotalScore = row.Total, Accuracy = row.Accuracy, PP = row.Pp, MaxCombo = row.Combo, Date = row.Date,
                Position = i + 1, ModsJson = row.ModsJson,
                User = new APIUser { Username = row.Player, Colour = row.NameColor, Id = row.UserId ?? 1,
                    CountryCode = Enum.TryParse<CountryCode>(row.Country, out var code) ? code : CountryCode.Unknown },
                Statistics = PianoSubmission.Judgements.Zip(row.Hits).ToDictionary(pair => pair.First, pair => pair.Second)
            };
            info.Rank = processor.RankFromScore(info.Accuracy, info.Statistics);
            return info;
        }).ToArray();
    }

    // The native wedge creates rows asynchronously. Only attach handlers to the rows from this response.
    private void bindReplayActions(LeaderboardCriteria criteria, int request, ScoreInfo[] scores, HashSet<Guid> available)
    {
        if (!currentBoard(criteria, request)) return;
        var screen = game.ScreenStack.CurrentScreen as SongSelect;
        var wedge = screen?.ChildrenOfType<BeatmapLeaderboardWedge>().FirstOrDefault(w => w.State.Value == Visibility.Visible);
        if (wedge == null) return; // Opening Ranking creates a new wedge and fetches again.

        var pendingRows = scores.ToHashSet(ReferenceEqualityComparer.Instance);
        // OnUpdate also runs when a previously hidden Ranking tab opens. Stop observing once
        // all rows are wired or the selection changes. A hidden tab does no polling.
        wedge.OnUpdate += wireRows;
        void wireRows(Drawable drawable)
        {
            if (currentBoard(criteria, request))
            {
                foreach (var row in wedge.ChildrenOfType<BeatmapLeaderboardScore>())
                {
                    if (!pendingRows.Remove(row.Score)) continue;
                    if (row.Score.User.Colour is string color &&
                        row.ChildrenOfType<TruncatingSpriteText>().FirstOrDefault(t => t.Text == row.Score.User.Username) is { } label)
                        label.Colour = Colour4.FromHex(color);
                    row.Action = available.Contains(row.Score.ID) ? () => _ = watch(screen!, criteria, row.Score, ++replayRequest) : null;
                }
                if (pendingRows.Count > 0) return;
            }
            wedge.OnUpdate -= wireRows;
        }
    }

    private async Task watch(SongSelect screen, LeaderboardCriteria criteria, ScoreInfo row, int request)
    {
        try
        {
            if (PianoPrivacy.Current == null) return;
            var data = await PianoOnline.Client.GetFromJsonAsync<PianoSubmission>($"replays/{row.ID}").ConfigureAwait(false);
            if (data?.Id != row.ID || data.Map != criteria.Beatmap!.Hash) throw new InvalidOperationException("Mismatched Piano replay.");
            var score = data.CreateScore(criteria.Beatmap, criteria.Ruleset!, row.PP ?? 0);
            Schedule(() =>
            {
                if (request == replayRequest && screen.IsCurrentScreen() && map.Value.BeatmapInfo.Hash == data.Map && mode.Value.ShortName == "piano")
                    screen.Push(new ReplayPlayerLoader(score));
            });
        }
        catch (Exception error)
        {
            Logger.Log($"Could not open Piano replay: {error.Message}");
            Schedule(() => notifications.Post(new SimpleNotification { Text = "Could not load the Piano replay from the local server." }));
        }
    }
}
