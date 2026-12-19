using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input;
using osu.Framework.IO.Stores;
using osu.Framework.Platform;
using osu.Game.Beatmaps;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.Containers;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.UI;
using osu.Game.Screens.Play;
using osu.Game.Screens.Play.HUD.JudgementCounter;
using osu.Game.Skinning;
using osu.Game.Skinning.Components;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Piano.Skinning;

// Keep the HUD's legacy sprites, number font and health textures in the same
// skin source so lazer's live HUD components use the original card geometry.
internal partial class PrismaHud : SkinProvidingContainer
{
    private (Drawable Drawable, bool Left)[] pieces = [];
    private float previousLeft;
    private float previousRight;
    private SidebarTab leftTab = null!;
    private SidebarTab rightTab = null!;
    private InputManager? inputManager;
    private Vector2? previousMousePosition;
    private long? lastMouseMovement;
    private const double sidebarIdleMilliseconds = 1200;
    private const double sidebarFadeMilliseconds = 300;
    private HUDOverlay? overlay;
    private FillFlowContainer<ModIcon>? trainingIcons;

    [Resolved]
    private GameHost host { get; set; } = null!;

    private HudSkin? hudSkin;
    private JudgementCounterDisplay hitResults = null!;
    private float hitResultsCentreOffset;

    private readonly int keyCount;

    private readonly bool hasBacking;

    public PrismaHud(int keyCount, bool hasBacking)
    {
        this.hasBacking = hasBacking;
        this.keyCount = keyCount;
        Anchor = Origin = Anchor.Centre;
    }

    protected override void LoadComplete()
    {
        base.LoadComplete();
        inputManager = GetContainingInputManager();
        previousMousePosition = inputManager?.CurrentState.Mouse.Position;
    }

    protected override void Update()
    {
        base.Update();
        // The original artwork occupies 228 units per side at 1366 × 768.
        // Keep each card anchored to its screen edge in a narrower window.
        float scale = PianoSidebar.HorizontalScale(Parent?.ChildSize.X ?? DrawWidth);
        Width = 1 / scale;
        Scale = new Vector2(scale, 1);

        // lazer places its mod strip (and the replay settings cog below it) after the
        // lowest top-right HUD component. Keep the counter aligned to the centre-based artwork.
        hitResults.Y = ChildSize.Y / 2 + hitResultsCentreOffset;

        float left = PianoSidebar.Left.Hidden;
        float right = PianoSidebar.Right.Hidden;
        if (left != previousLeft || right != previousRight)
        {
            foreach (var (drawable, isLeft) in pieces)
                drawable.X += (isLeft ? previousLeft - left : right - previousRight) * PianoSidebar.Width;
            previousLeft = left;
            previousRight = right;
        }

        leftTab.Place(left);
        rightTab.Place(right);
        var mousePosition = inputManager?.CurrentState.Mouse.Position;
        if (mousePosition != previousMousePosition)
        {
            previousMousePosition = mousePosition;
            lastMouseMovement = Stopwatch.GetTimestamp();
        }

        if (lastMouseMovement is long timestamp)
        {
            double idle = Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
            float alpha = (float)Math.Clamp(1 - (idle - sidebarIdleMilliseconds) / sidebarFadeMilliseconds, 0, 1);
            leftTab.Alpha = rightTab.Alpha = alpha;
            if (alpha == 0)
                lastMouseMovement = null;
        }
        // The mod strip and replay cog are positioned by lazer outside the skin's drawable tree.
        overlay ??= this.FindClosestParent<HUDOverlay>();
        if (overlay != null)
        {
            overlay.TopRightElements.X = right * PianoSidebar.Width * scale;
            // Keep the native intro and replay strip. Take over when it fades during play.
            if (trainingIcons != null)
                trainingIcons.Alpha = (1 - overlay.ModDisplay.Alpha) * (1 - right);
        }
    }

    [BackgroundDependencyLoader]
    private void load(SkinManager skins, IBindable<IReadOnlyList<Mod>> mods, IBindable<WorkingBeatmap> beatmap)
    {
        hudSkin = new HudSkin(skins);
        SetSources([hudSkin]);
        var layout = hudSkin.LayoutInfos[GlobalSkinnableContainers.MainHUDComponents].DrawableInfo["piano"];
        string? song = PackSongTitle(beatmap.Value.BeatmapInfo);
        foreach (var item in layout)
        {
            if (song != null && item.Type == typeof(BeatmapAttributeText) && item.Settings.GetValueOrDefault("template") as string == "{Title}")
                Add(createPackTitle(song, item.Position));
            else
                Add(item.CreateInstance());
        }
        hitResults = Children.OfType<JudgementCounterDisplay>().Single();
        hitResultsCentreOffset = hitResults.Y;
        hitResults.Anchor = Anchor.TopRight;
        Add(new PianoSongDuration
        {
            Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft,
            Position = new Vector2(160, -209.06667f), Scale = new Vector2(0.37f)
        });

        // The reference artwork has the mode caption baked into the song card.
        Add(new Container
        {
            Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft,
            Position = new Vector2(57, -244), Size = new Vector2(80, 16),
            Children = new Drawable[]
            {
                new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(8, 15, 23, 255) },
                new OsuSpriteText { Text = "osu!piano", Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft,
                    X = 3, Font = osu.Game.Graphics.OsuFont.GetFont(size: 13), Colour = new Color4(213, 226, 238, 255) },
            }
        });

        const float artScale = 768f / 1080;
        Add(new Container
        {
            Name = "Keys card",
            Anchor = Anchor.CentreLeft,
            Origin = Anchor.TopLeft,
            Y = (530 - 540) * artScale,
            Size = new Vector2(312, 62) * artScale,
            Children = new Drawable[]
            {
                new Sprite { RelativeSizeAxes = Axes.Both, Texture = hudSkin.GetTexture("sidebars/keys-card") },
                new SpriteIcon
                {
                    Icon = FontAwesome.Solid.Keyboard, Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft,
                    X = 22 * artScale, Size = new Vector2(26, 22) * artScale, Colour = new Color4(97, 219, 240, 255)
                },
                new OsuSpriteText
                {
                    Text = "KEYS", Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft,
                    X = 64 * artScale, Font = OsuFont.GetFont(size: 16, weight: FontWeight.Bold)
                },
                new OsuSpriteText
                {
                    Text = keyCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Anchor = Anchor.CentreRight, Origin = Anchor.CentreRight, X = -17 * artScale,
                    Font = OsuFont.GetFont(size: 23, weight: FontWeight.Medium),
                    Colour = new Color4(215, 247, 249, 255)
                }
            }
        });

        if (hasBacking)
        {
            var state = new OsuSpriteText
            {
                Anchor = Anchor.CentreRight, Origin = Anchor.CentreRight, X = -12,
                Font = OsuFont.GetFont(size: 16, weight: FontWeight.Bold)
            };
            void refresh()
            {
                bool visible = PianoProfiles.Current.ShowAutoplayKeys;
                state.Text = visible ? "ON" : "OFF";
                state.Colour = visible ? Colour4.FromHex("61DBF0") : Colour4.FromHex("A1ADBA");
            }

            refresh();
            Add(new OsuClickableContainer
            {
                Name = "Show auto-play keys",
                Anchor = Anchor.CentreLeft, Origin = Anchor.TopLeft, Position = new Vector2(6, 44),
                Size = new Vector2(216, 34), Masking = true, CornerRadius = 5,
                Children =
                [
                    new Box { RelativeSizeAxes = Axes.Both, Colour = Colour4.FromHex("0C1D28") },
                    new OsuSpriteText
                    {
                        Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft, X = 12,
                        Text = "Show auto-play keys", Font = OsuFont.GetFont(size: 16)
                    },
                    state
                ],
                Action = () =>
                {
                    var library = PianoProfiles.Current;
                    try
                    {
                        PianoProfiles.Save(library with { ShowAutoplayKeys = !library.ShowAutoplayKeys });
                        refresh();
                    }
                    catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
                    {
                        osu.Framework.Logging.Logger.Error(error, "Could not save auto-play key visibility.");
                    }
                }
            });
        }

        if (mods.Value.Any(showModIcon))
        {
            trainingIcons = CreateTrainingIcons(mods.Value);
            Add(trainingIcons);
        }

        // Keep the serialisable counters as direct children for lazer's HUD editor and layout lookup.
        pieces = Children.Select(d => (d, d.Anchor.HasFlag(Anchor.x0))).ToArray();
        Add(leftTab = new SidebarTab(true));
        Add(rightTab = new SidebarTab(false));
    }

    internal static string? PackSongTitle(BeatmapInfo info)
    {
        // MusicXmlSong puts the individual title in Version only for song packs.
        if (info.Metadata.Source != "MusicXML" || !info.Metadata.Tags.Split(' ').Any(t => t.StartsWith("pack-", StringComparison.Ordinal)))
            return null;
        string version = info.DifficultyName;
        int separator = version.IndexOf(" · ", StringComparison.Ordinal);
        string song = (separator < 0 ? version : version[(separator + 3)..]).Trim();
        return song.Length == 0 ? null : song;
    }

    private static Container createPackTitle(string song, Vector2 position)
    {
        var title = new Container
        {
            Anchor = Anchor.CentreLeft, Origin = Anchor.CentreRight, Position = position,
            Size = new Vector2(194, 30)
        };
        int split = song.Length <= 32 ? 0 : Enumerable.Range(0, song.Length).Where(i => song[i] == ' ')
                                                      .DefaultIfEmpty().MinBy(i => Math.Abs(i - song.Length / 2));
        if (split == 0) addLine(song, 0);
        else
        {
            addLine(song[..split], -8);
            addLine(song[(split + 1)..], 6);
        }
        return title;

        void addLine(string text, float offset)
        {
            var line = new OsuSpriteText
            {
                Anchor = Anchor.CentreRight, Origin = Anchor.CentreRight, Y = offset,
                Font = OsuFont.GetFont(size: split == 0 ? 16 : 14, weight: FontWeight.Bold), Text = text
            };
            line.OnUpdate += _ => line.Scale = new Vector2(Math.Min(1, title.DrawWidth / Math.Max(1, line.DrawWidth)));
            title.Add(line);
        }
    }

    private static bool showModIcon(Mod mod) => mod is PianoModTraining or PianoModPedalChallenge;

    internal static FillFlowContainer<ModIcon> CreateTrainingIcons(IReadOnlyList<Mod> mods)
    {
        var icons = new FillFlowContainer<ModIcon>
        {
            Name = "Active training mods",
            Anchor = Anchor.BottomRight, Origin = Anchor.BottomRight,
            Position = new Vector2(-12, -24),
            Width = PianoSidebar.Width - 24, AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Full, Spacing = new Vector2(0, -4), Alpha = 0
        };
        foreach (var mod in mods.AsOrdered().Where(showModIcon))
            icons.Add(new ModIcon(mod, showExtendedInformation: false)
            {
                Anchor = Anchor.TopCentre, Origin = Anchor.TopCentre,
                Scale = new Vector2(0.5f)
            });
        return icons;
    }

    private partial class SidebarTab : OsuClickableContainer
    {
        private readonly bool left;
        private readonly PianoSidebar side;
        private readonly SpriteIcon chevron;

        public SidebarTab(bool left)
        {
            this.left = left;
            side = left ? PianoSidebar.Left : PianoSidebar.Right;
            Name = left ? "Left sidebar toggle" : "Right sidebar toggle";
            Alpha = 0;
            Anchor = Origin = left ? Anchor.CentreLeft : Anchor.CentreRight;
            RelativePositionAxes = Axes.Y;
            Y = 0.30f;
            Size = new Vector2(PianoSidebar.TabWidth, 36);
            Masking = true;
            CornerRadius = 5;
            BorderThickness = 1;
            BorderColour = new Color4(60, 151, 178, 255);
            Children =
            [
                new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(12, 29, 40, 245) },
                chevron = new SpriteIcon
                {
                    Anchor = Anchor.Centre, Origin = Anchor.Centre, Size = new Vector2(12),
                    Colour = new Color4(115, 222, 246, 255)
                }
            ];
            Action = () =>
            {
                side.Toggle();
                updateIcon();
            };
            updateIcon();
        }

        private void updateIcon()
        {
            chevron.Icon = left == side.Collapsed ? FontAwesome.Solid.ChevronRight : FontAwesome.Solid.ChevronLeft;
            TooltipText = $"{(side.Collapsed ? "Open" : "Collapse")} {(left ? "song" : "score")} panel";
        }

        public void Place(float hidden) =>
            X = (left ? 1 : -1) * (PianoSidebar.Width - PianoSidebar.TabWidth) * (1 - hidden);
    }

    protected override void Dispose(bool isDisposing)
    {
        if (previousRight > 0 && overlay is { } hud)
            host.UpdateThread.Scheduler.Add(() => hud.TopRightElements.X = 0);
        base.Dispose(isDisposing);
        hudSkin?.Dispose();
    }

    private sealed class HudSkin(SkinManager skins)
        : LegacySkin(new SkinInfo("osu!piano"), skins,
            new NamespacedResourceStore<byte[]>(new DllResourceStore(typeof(PrismaHud).Assembly), "Resources/Hud"));
}
