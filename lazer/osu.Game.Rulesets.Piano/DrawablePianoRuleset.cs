using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Audio.Sample;
using osu.Framework.Extensions;
using osu.Framework.Testing;
using osu.Game.Scoring;
using osu.Game.Screens;
using osu.Game.Screens.Play;
using osu.Game.Users;
using osu.Game.Online.API;
using osu.Game.Online.Spectator;
using osu.Game.Configuration;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Input.States;
using osu.Framework.Platform;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Mania.Beatmaps;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mania.UI;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Piano.Skinning;
using osu.Game.Rulesets.UI;
using osu.Game.Rulesets.UI.Scrolling;
using osuTK;

namespace osu.Game.Rulesets.Piano;

internal partial class DrawablePianoRuleset(PianoRuleset ruleset, IBeatmap beatmap, IReadOnlyList<Mod>? mods)
    : DrawableManiaRuleset(ruleset, beatmap, mods)
{
    [Resolved(canBeNull: true)]
    private GameplayState? gameplay { get; set; }

    [Resolved(canBeNull: true)]
    private IBindable<WorkingBeatmap>? workingBeatmap { get; set; }

    [Resolved(canBeNull: true)] private IAPIProvider? api { get; set; }
    [Resolved(canBeNull: true)] private OsuConfigManager? config { get; set; }

    [Resolved(canBeNull: true)] private SpectatorClient? spectatorClient { get; set; }

    [Resolved(canBeNull: true)] private BeatmapManager? beatmaps { get; set; }

    private Score? recordedScore;
    private PianoSharing? sharingAtStart;
    private PianoLivePublisher? live;
    private bool isSoloPlay;

#if PIANO_STANDALONE
    [Resolved(canBeNull: true)] private osu.Game.Online.Chat.ChannelManager? chat { get; set; }
    private StandalonePianoNowPlaying? nowPlaying;
#endif

    private bool checkedSoloActivity;
    private bool menusStyled;

    private void updateSoloActivity()
    {
        if (this.FindClosestParent<SoloPlayer>() is not IOsuScreen player)
        {
            checkedSoloActivity = true;
            return;
        }

        if (player.Activity.Value == null) return;
        checkedSoloActivity = true;
        if (player.Activity.Value is not UserActivity.InSoloGame solo) return;

        isSoloPlay = true;
        if (PianoPrivacy.Current == null) return;
        int keys = ((PianoBeatmap)Beatmap).Profile.Keys.Length;
#if PIANO_STANDALONE
        if (chat != null && api != null)
            nowPlaying = new StandalonePianoNowPlaying(chat.CurrentChannel, solo, api.Endpoints.WebsiteUrl, ruleset.Description, keys);
#endif
        player.Activity.Value = new UserActivity.InSoloGame
        {
            BeatmapID = solo.BeatmapID,
            BeatmapDisplayTitle = solo.BeatmapDisplayTitle,
            RulesetID = solo.RulesetID,
            RulesetPlayingVerb = $"Playing {keys}K osu!Piano",
        };
    }

    protected override ReplayRecorder CreateReplayRecorder(Score score)
    {
        recordedScore = score;
        sharingAtStart = PianoPrivacy.Current;
        return base.CreateReplayRecorder(score);
    }

    public override void SetReplayScore(Score replayScore)
    {
        base.SetReplayScore(replayScore);
        if (replayScore != null && gameplay?.ScoreProcessor is PianoScoreProcessor score)
            score.RestorePedalFactor(replayScore.ScoreInfo);
    }

    [Resolved(canBeNull: true)] private GameplayClockContainer? clockContainer { get; set; }
    private FramedBeatmapClock? songClock;
    private PianoHandGuide? guide;
    internal PianoHandGuide? HandGuide => guide;
    private PianoAdaptivePlayback? adaptive;
    private MusicXmlKeyboard? keyboard;
    internal MusicXmlKeyboard? PedalKeyboard => pedal == null ? null : keyboard;
    private PianoPedalInput? pedal;
    private PianoPedalChallenge? challenge;
    [Resolved(canBeNull: true)] private GameHost? host { get; set; }
    private Sample? rewindSound;
    private PianoModStopMotion.Playback? waitForInput => StopMotion ?? adaptive?.Entry;
    internal PianoModStopMotion.Playback? StopMotion { get; set; }

    protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
    {
        var dependencies = base.CreateChildDependencies(parent);
        if (!Mods.Any(mod => mod is PianoModStopMotion or PianoModAdaptiveLearning) || parent.Get<GameplayClockContainer>() is not { } source)
            return dependencies;

        // The parent sample store does not include ruleset resources.
        if (Mods.Any(mod => mod is PianoModAdaptiveLearning))
            rewindSound = dependencies.Get<ISampleStore>().Get("Piano/rewind.ogg");

        var practiceDependencies = new DependencyContainer(dependencies);
        practiceDependencies.CacheAs<IGameplayClock>(new PianoModStopMotion.JudgementClock(source,
            time => gameplay == null || HasReplayLoaded.Value ? time : adaptive?.ReferenceTime ?? waitForInput?.LimitTime(time) ?? time));
        return practiceDependencies;
    }

    protected override void Update()
    {
        base.Update();
        pedal?.Update(host, gameplay is { HasCompleted: false, HasQuit: false, HasFailed: false } && !HasReplayLoaded.Value
                            && clockContainer?.IsPaused.Value == false && adaptive?.Pending != true);
        if (challenge != null && pedal?.Enabled == true && gameplay?.ScoreProcessor is PianoScoreProcessor score)
        {
            challenge.Update(FrameStableClock.CurrentTime, pedal.Down);
            score.SetPedalFactor(challenge.Factor);
        }
        if (StopMotion == null && guide == null) return;
        if (gameplay == null || clockContainer == null || clockContainer.IsPaused.Value || HasReplayLoaded.Value)
        {
            if (guide != null) guide.Enabled = false;
            return;
        }
        if (guide != null) guide.Enabled = !gameplay.HasCompleted;
        if (adaptive == null && StopMotion == null) return;
        songClock ??= clockContainer.ChildrenOfType<FramedBeatmapClock>().FirstOrDefault();
        if (songClock == null) return;
        if (adaptive is { Pending: true } && !gameplay.HasFailed && !gameplay.HasQuit)
        {
            live?.Close();
            live = null;
            if (adaptive.ReferenceTime == null)
            {
                ((ProfileBindings)((PianoInputManager)KeyBindingInputManager).KeyBindingContainer).ReleaseAutomaticKeys();
                if (keyboard != null) keyboard.Retrying = true;
                rewindSound?.Play();
            }
            if (adaptive.Update(FrameStableClock.CurrentTime, clockContainer.Clock.ElapsedFrameTime, songClock, clockContainer.Seek, resetAfterRetry)) return;
            if (keyboard != null) keyboard.Retrying = false;
        }
        waitForInput?.Update(songClock, clockContainer.Seek, gameplay.HasCompleted);
    }

    private void resetAfterRetry(double target)
    {
        // Discard the abandoned take before recording the replacement inputs.
        recordedScore?.Replay.Frames.RemoveAll(frame => frame.Time >= target);
        StopMotion?.Rewind(target);
        if (challenge != null && gameplay?.ScoreProcessor is PianoScoreProcessor score)
        {
            challenge.Rewind(target);
            score.SetPedalFactor(challenge.Factor);
        }
        var bindings = (ProfileBindings)((PianoInputManager)KeyBindingInputManager).KeyBindingContainer;
        bindings.Autoplay?.Rewind(target);
    }

    protected override void UpdateAfterChildren()
    {
        base.UpdateAfterChildren();
        if (adaptive is { Pending: true }) return;
        if (!menusStyled)
            menusStyled = this.FindClosestParent<Player>() is not { } player || PianoGameplayMenu.Apply(player);
        if (!checkedSoloActivity) updateSoloActivity();
        if (isSoloPlay && recordedScore != null && gameplay != null && !HasReplayLoaded.Value)
        {
            bool visible = sharingAtStart is { Live: true } sharing && PianoPrivacy.Current == sharing
                           && api?.IsLoggedIn == true && sharing.UserId == api.LocalUser.Value.Id
                           && recordedScore.ScoreInfo.User.Id == sharing.UserId
                           && config?.Get<UserStatus>(OsuSetting.UserOnlineStatus) == UserStatus.Online;
            bool watched = visible && spectatorClient?.WatchingUsers.Count > 0;
            if (watched && live == null && !gameplay.HasCompleted && !gameplay.Mods.Any(m => m is ModAutoplay))
            {
                var layout = (PianoBeatmap)Beatmap;
                live = new PianoLivePublisher(new PianoLiveSession(Guid.NewGuid().ToString("N"), api!.LocalUser.Value.Id,
                    recordedScore.ScoreInfo.BeatmapHash, layout.Profile.Notes, layout.MiddleKeyOnRight, recordedScore.ScoreInfo.ModsJson, SpaceRepeats: true));
            }
            if (watched)
                live?.Update(gameplay, gameplay.HasCompleted);
            else if (live != null)
            {
                live.Close();
                live = null;
            }
        }
        if (recordedScore == null || gameplay?.HasPassed != true || HasReplayLoaded.Value || workingBeatmap == null)
            return;

        var score = recordedScore;
        recordedScore = null;
        if (PianoPrivacy.Current is not { } grant || grant.Session != sharingAtStart?.Session
            || api?.IsLoggedIn != true || api.LocalUser.Value.Id <= 1 || score.ScoreInfo.User.Id != api.LocalUser.Value.Id
            || gameplay.Mods.Any(m => m is ModAutoplay) || score.Replay.Frames.Count == 0)
            return;

        var playable = (PianoBeatmap)Beatmap;
        // A one-sided chart can be entirely automatic even without full Autoplay.
        if (playable.AutoplayLanes is { } auto && playable.HitObjects.All(n => auto[n.Column])) return;
        var map = workingBeatmap.Value;
        bool native = map.BeatmapInfo.Ruleset.ShortName == "piano";
        if (!native && !PianoOnline.IsEligibleConversion(map.BeatmapInfo)) return;
        var submission = PianoSubmission.Capture(score, playable.Profile.Notes) with
        {
            Native = native,
            SourceLoved = !native && map.BeatmapInfo.Status == BeatmapOnlineStatus.Loved,
            SourceOnlineId = map.BeatmapInfo.OnlineID,
            SourceRanked = map.BeatmapInfo.Status switch
            {
                BeatmapOnlineStatus.None or BeatmapOnlineStatus.LocallyModified => null,
                BeatmapOnlineStatus.Ranked => true,
                _ => false
            }
        };
        // Never publish earlier inputs if the player enabled replays during this play.
        if (grant.ReplaySession != sharingAtStart.ReplaySession) grant = grant with { ReplaySession = Guid.Empty };
        var scoreMods = gameplay.Mods.ToArray();
        int userId = api.LocalUser.Value.Id;
        _ = Task.Run(() => PianoOnline.Upload(submission, map, ruleset, scoreMods, api, userId, beatmaps, grant));
    }

    protected override void Dispose(bool isDisposing)
    {
#if PIANO_STANDALONE
        nowPlaying?.Dispose();
#endif
        if (isDisposing) pedal?.Dispose();
        if (gameplay != null) live?.Update(gameplay, true);
        base.Dispose(isDisposing);
    }

    public override int Variant => 0;

    protected override Playfield CreatePlayfield()
    {
        var bindings = (ProfileBindings)((PianoInputManager)KeyBindingInputManager).KeyBindingContainer;
        var map = (PianoBeatmap)Beatmap;
        keyboard = map.CreateKeyboard(() => bindings.MidiVelocity);
        bool scoredPedal = Mods.Any(m => m is PianoModPedalChallenge);
        if ((scoredPedal || map.Profile.Pedal != PianoPedalMode.Off) && !Mods.Any(m => m is ModAutoplay))
        {
            if (scoredPedal) challenge = new PianoPedalChallenge(map);
            pedal = bindings.Pedal = new PianoPedalInput(map.Profile);
            // Non-instrument charts keep their original audio and samples.
            keyboard ??= new MusicXmlKeyboard(map.SamplePitches, () => bindings.MidiVelocity, muteBackingTrack: false) { PedalOnly = true };
            keyboard.Pedal = pedal;
            keyboard.AutomaticLanes = map.AutoplayLanes;
        }
        var playfield = new PianoPlayfield(Beatmap.Stages, keyboard);
        if (pedal != null)
            playfield.AddPedal(new PianoPedalOverlay(keyboard!, map, playfield.Stages[0], challenge),
                HasReplayLoaded);
        if (Mods.Any(m => m is PianoModHandGuide))
        {
            guide = new PianoHandGuide(map, Mods.OfType<PianoModHandGuide>());
            if (Mods.OfType<PianoModAdaptiveLearning>().FirstOrDefault() is { } learning)
            {
                adaptive = new PianoAdaptivePlayback(map, learning);
                bindings.Adaptive = adaptive;
                NewResult += result =>
                {
                    if (guide.Enabled && !HasReplayLoaded.Value && result.HitObject is Note note)
                        adaptive.Judge(note, result.Type, FrameStableClock.CurrentTime);
                };
            }
            playfield.AddGuide(new PianoHandOverlay(guide, map, playfield.Stages[0], adaptive));
        }
        if (map.Backing.Length > 0)
        {
            var pitches = map.SamplePitches;
            foreach (var group in map.Backing.GroupBy(n => n.Pitch))
            {
                int lane = Array.IndexOf(pitches, group.Key);
                if (lane < 0) continue;
                var column = playfield.Stages[0].Columns[lane];
                column.UnderlayElements.Add(new PianoBackingLane(column, group.ToArray()));
            }
        }
        if (map.AutoplayLanes is { } lanes)
        {
            foreach (var column in playfield.Stages[0].Columns)
                if (lanes[column.Index]) column.Colour = PianoSkin.AutomaticTint;

            bindings.Autoplay = new PianoModSideAutoplay.Playback(map.HitObjects, lanes);
            bindings.HasReplay = HasReplayLoaded;
        }
        return playfield;
    }

    private partial class PianoPlayfield : ManiaPlayfield
    {
        private readonly bool stretchToHud;
        private PianoHandOverlay? handOverlay;
        private PianoPedalOverlay? strip;
        private IBindable<bool>? replay;

        public void AddPedal(PianoPedalOverlay overlay, IBindable<bool> hasReplay)
        {
            AddInternal(strip = overlay);
            replay = hasReplay;
        }

        public void AddGuide(PianoHandOverlay overlay) => AddInternal(handOverlay = overlay);

        public PianoPlayfield(List<StageDefinition> stages, MusicXmlKeyboard? keyboard)
            : base(stages)
        {
            if (keyboard != null) AddInternal(keyboard);

            // Small custom piano ranges should keep the same key proportions as a preset.
            stretchToHud = stages[0] is MidiKeyboardLayout layout && layout.Width >= MidiKeyboardLayout.FullWidth - 0.01f;
            AddInternal(new Box { RelativeSizeAxes = Axes.Both, Colour = PianoSkin.StageColour, Depth = float.MaxValue });
#if !PIANO_STANDALONE
            foreach (var stage in Stages)
                foreach (var column in stage.Columns)
                    column.HitObjectArea.ClipAtHitPosition = true;
#endif
        }

#if PIANO_STANDALONE
        protected override void LoadComplete()
        {
            base.LoadComplete();
            foreach (var stage in Stages)
                StandaloneStage.Apply(stage);
        }
#endif

        protected override void Update()
        {
            base.Update();
            var stage = Stages[0];
            if (stage.DrawWidth <= 0 || DrawWidth <= 0 || DrawHeight <= 0) return;

            float scale = PianoSidebar.HorizontalScale(DrawWidth);
            float expandedWidth = DrawWidth - 2 * PianoSidebar.Width * scale;
            float reclaimed = (PianoSidebar.Width - PianoSidebar.TabWidth) * scale;
            float left = reclaimed * PianoSidebar.Left.Hidden;
            float right = reclaimed * PianoSidebar.Right.Hidden;
            float initialWidth = stretchToHud ? expandedWidth : Math.Min(stage.DrawWidth, expandedWidth);
            stage.Scale = new Vector2((initialWidth + left + right) / stage.DrawWidth, 1);
            stage.X = (right - left) / 2;
            if (handOverlay != null)
                handOverlay.VisibleArea = (PianoSidebar.Width * scale - left, DrawWidth - PianoSidebar.Width * scale + right);
            if (strip != null)
            {
                bool up = ScrollingInfo.Direction.Value == ScrollingDirection.Up;
                strip.Alpha = replay!.Value ? 0 : 1;
                // Only free play has a status strip. Guide cues use the full note area.
                if (!strip.IsGuide)
                {
                    float height = replay.Value ? 0 : strip.Height;
                    stage.Height = 1 - height / DrawHeight;
                    stage.Y = (up ? 1 : -1) * height / 2;
                    strip.Anchor = strip.Origin = up ? Anchor.TopCentre : Anchor.BottomCentre;
                }
                strip.X = stage.X;
                strip.Width = expandedWidth + left + right;
            }
        }
    }

    protected override PassThroughInputManager CreateInputManager()
        => new PianoInputManager(Ruleset.RulesetInfo, (PianoBeatmap)Beatmap);

    private partial class PianoInputManager : ManiaInputManager
    {
        public PianoInputManager(RulesetInfo info, PianoBeatmap map)
            : base(info, 0)
        {
            ((ProfileBindings)KeyBindingContainer).Mappings = (
                from lane in Enumerable.Range(0, map.Profile.Keys.Length)
                where map.AutoplayLanes?[lane] != true
                from input in map.Profile.Keys[lane].Inputs()
                select new KeyBinding(Enum.Parse<InputKey>(input), (ManiaAction)lane)).ToArray();
        }

        protected override KeyBindingContainer<ManiaAction> CreateKeyBindingContainer(RulesetInfo ruleset, int variant, SimultaneousBindingMode unique)
            => new ProfileBindings(unique);
    }

    internal partial class ProfileBindings(SimultaneousBindingMode mode) : KeyBindingContainer<ManiaAction>(mode)
    {
        internal PianoPedalInput? Pedal { get; set; }

        // KeyBindingPressEvent carries only the action. Keep its originating MIDI velocity
        // available during synchronous dispatch, including when the pitch has been remapped.
        public byte? MidiVelocity { get; private set; }

        protected override bool Handle(UIEvent e)
        {
            if (Pedal?.Handle(e) == true) return true;
            var previous = MidiVelocity;
            MidiVelocity = (e as MidiDownEvent)?.Velocity;
            try
            {
                return base.Handle(e);
            }
            finally
            {
                MidiVelocity = previous;
            }
        }

        public PianoModSideAutoplay.Playback? Autoplay { get; set; }
        internal PianoAdaptivePlayback? Adaptive { get; set; }
        private readonly HashSet<ManiaAction> automaticHeld = new();

        internal void ReleaseAutomaticKeys()
        {
            foreach (var key in automaticHeld)
                base.PropagateReleased(KeyBindingInputQueue, GetContainingInputManager().CurrentState, key);
            automaticHeld.Clear();
        }
        public IBindable<bool>? HasReplay { get; set; }

        // Dispatch through Mania on its frame-stable clock. Replays already contain both hands.
        protected override void Update()
        {
            base.Update();
            if (Autoplay != null && Adaptive?.Pending != true) PlayUntil(Time.Current, GetContainingInputManager().CurrentState);
        }

        internal void PlayUntil(double time, InputState state)
        {
            if (Autoplay == null || HasReplay?.Value == true) return;
            foreach (var e in Autoplay.TakeUntil(time))
            {
                if (e.Down)
                {
                    automaticHeld.Add(e.Key);
                    base.PropagatePressed(KeyBindingInputQueue, state, e.Key, 0, false, false);
                }
                else
                {
                    automaticHeld.Remove(e.Key);
                    base.PropagateReleased(KeyBindingInputQueue, state, e.Key);
                }
            }
        }

        // Touch receptors can trigger actions directly, bypassing the keyboard and MIDI mappings.
        private bool automated(ManiaAction key) => HasReplay?.Value != true && Autoplay?.Owns(key) == true;

        protected override Drawable? PropagatePressed(IEnumerable<Drawable> drawables, InputState state, ManiaAction pressed,
                                                      float scrollAmount, bool isPrecise, bool repeat)
        {
            if (automated(pressed) || Adaptive?.ReferenceTime != null) return null;
            return base.PropagatePressed(drawables, state, pressed, scrollAmount, isPrecise, repeat);
        }

        protected override void PropagateReleased(IEnumerable<Drawable> drawables, InputState state, ManiaAction released)
        {
            if (!automated(released)) base.PropagateReleased(drawables, state, released);
        }

        public KeyBinding[] Mappings { get; set; } = [];
        public override IEnumerable<IKeyBinding> DefaultKeyBindings => Mappings;
        protected override bool HandleRepeats => false;
    }
}
