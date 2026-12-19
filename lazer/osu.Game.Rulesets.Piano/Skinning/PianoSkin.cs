using System;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Utils;
using osu.Game.Audio;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Mania.Beatmaps;
using osu.Game.Rulesets.Mania.Edit;
using osu.Game.Rulesets.Mania.Objects.Drawables;
using osu.Game.Rulesets.Mania.Skinning;
using osu.Game.Rulesets.Mania.Skinning.Default;
using osu.Game.Rulesets.Mania.Skinning.Legacy;
using osu.Game.Rulesets.Mania.UI;
using osu.Game.Rulesets.Objects.Drawables;
using osu.Game.Rulesets.Objects.Legacy;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.UI;
using osu.Game.Rulesets.UI.Scrolling;
using osu.Game.Skinning;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Piano.Skinning
{
    public partial class PianoSkin : SkinTransformer
    {
        private static readonly PianoGlobalHudLayout globalHudLayout = new();
        private const float key_height = 76;
        private readonly int[] notes;
        private readonly float laneWidth;
        private readonly bool hasBacking;
        private readonly bool replaceHitSounds;
        internal static readonly Color4 StageColour = new(12, 14, 18, 255);
        private readonly int firstRightLane;
        private readonly PianoProfile profile;
        private readonly ManiaLegacySkinTransformer? ownSkin;
        private bool skipBeatmapArtwork => profile.Layout == PianoLayout.OwnSkin && Skin is LegacyBeatmapSkin;
        private readonly MidiKeyboardLayout? keyboard;
        private bool midiLayout => keyboard != null;
        private bool sparseKeyboard => keyboard != null && keyboard.LastPitch - keyboard.FirstPitch + 1 > notes.Length;
        private float KeyHeight => keyboard?.KeyHeight ?? (profile.Layout == PianoLayout.Circles ? 14 : key_height);

        public PianoSkin(ISkin skin, PianoBeatmap map)
            : base(skin)
        {
            profile = map.Profile;
            hasBacking = map.Backing.Length > 0;
            replaceHitSounds = map.LiveTone != null && (map.KeyboardSound != null || profile.Layout != PianoLayout.OwnSkin);
            if (profile.Layout == PianoLayout.OwnSkin && skin is LegacySkin and not LegacyBeatmapSkin)
                ownSkin = new ManiaLegacySkinTransformer(skin, new ManiaBeatmap(new StageDefinition(7)) { BeatmapInfo = map.BeatmapInfo });
            firstRightLane = map.FirstRightLane;
            notes = profile.Notes;
            keyboard = map.Stages[0] as MidiKeyboardLayout;
            laneWidth = Math.Min(72, 900f / Math.Max(1, notes.Length));
        }

        public override Texture? GetTexture(string componentName, WrapMode wrapModeS, WrapMode wrapModeT) =>
            skipBeatmapArtwork ? null : base.GetTexture(componentName, wrapModeS, wrapModeT);

        public override ISample? GetSample(ISampleInfo sampleInfo)
        {
            if (replaceHitSounds && sampleInfo is HitSampleInfo) return new SampleVirtual();

            // Explicit filenames can carry part of the song, while normal hit banks belong to the chosen skin.
            if (skipBeatmapArtwork && sampleInfo is HitSampleInfo and not ConvertHitObjectParser.FileHitSampleInfo)
                return null;

            return ownSkin != null ? ownSkin.GetSample(sampleInfo) : base.GetSample(sampleInfo);
        }

        public override Drawable? GetDrawableComponent(ISkinComponentLookup lookup)
        {
            if (lookup is BackingLookup backing)
                return new BackingPiece(this, backing.Lane);

            if (lookup is GlobalSkinnableContainerLookup { Lookup: GlobalSkinnableContainers.MainHUDComponents } hud)
                return hud.Ruleset == null ? new Container { RelativeSizeAxes = Axes.Both } : new PrismaHud(notes.Length, hasBacking);

            if (lookup is SkinComponentLookup<HitResult> hit && hit.Component is
                HitResult.Perfect or HitResult.Great or HitResult.Good or HitResult.Ok or HitResult.Meh or HitResult.Miss)
            {
                if (skipBeatmapArtwork) return null;
                if (ownSkin != null) return ownSkin.GetDrawableComponent(hit);
                return new PianoJudgement(hit.Component);
            }

            if (lookup is ManiaSkinComponentLookup mania)
            {
                if (skipBeatmapArtwork) return null;
                if (ownSkin != null)
                {
                    return mania.Component switch
                    {
                        ManiaSkinComponents.ColumnBackground => new OwnSkinColumnBackground(this),
                        ManiaSkinComponents.StageBackground => new LegacyStageBackground(),
                        ManiaSkinComponents.StageForeground => new LegacyStageForeground(),
                        // The legacy stage draws the judgement line behind the column lighting.
                        ManiaSkinComponents.HitTarget => Drawable.Empty(),
                        ManiaSkinComponents.HitExplosion => new LegacyHitExplosion(),
                        ManiaSkinComponents.BarLine => new LegacyBarLine(),
                        ManiaSkinComponents.KeyArea => new LegacyKeyArea(),
                        ManiaSkinComponents.Note => new OwnSkinNote(new LegacyNotePiece()),
                        ManiaSkinComponents.HoldNoteHead => new OwnSkinNote(new LegacyHoldNoteHeadPiece()),
                        ManiaSkinComponents.HoldNoteTail => new OwnSkinNote(new LegacyHoldNoteTailPiece()),
                        ManiaSkinComponents.HoldNoteBody => new OwnSkinNote(new LegacyBodyPiece()),
                        _ => base.GetDrawableComponent(lookup)
                    };
                }

                switch (mania.Component)
                {
                    case ManiaSkinComponents.HoldNoteTail:
                    case ManiaSkinComponents.HoldNoteHead:
                        // Stock mania insets the body by half the height of each end piece.
                        // Zero-height ends give the single glass surface the entire note.
                        return new Container { RelativeSizeAxes = Axes.X, Height = 0 };
                    case ManiaSkinComponents.ColumnBackground:
                    case ManiaSkinComponents.Note:
                        return midiLayout ? new LanePiece(this, mania.Component) : new StandardPiece(this, mania.Component);
                    case ManiaSkinComponents.HoldNoteBody:
                        return new PianoHoldBody(this);
                    case ManiaSkinComponents.KeyArea:
                        return new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Children = new Drawable[]
                            {
                                midiLayout ? new MidiKeyArea(this) : profile.Layout is PianoLayout.Rectangles or PianoLayout.OwnSkin ? new RectangleKeys(this) : new Container(),
                                new PianoLighting(this)
                            }
                        };
                    case ManiaSkinComponents.HitTarget:
                        return new PianoHitTarget(this);
                    case ManiaSkinComponents.StageBackground when sparseKeyboard:
                    case ManiaSkinComponents.StageForeground when sparseKeyboard:
                        return new InactiveKeys(this, mania.Component == ManiaSkinComponents.StageForeground);
                }
            }

            return globalHudLayout.GetDrawableComponent(lookup) ?? base.GetDrawableComponent(lookup);
        }

        public override IBindable<TValue>? GetConfig<TLookup, TValue>(TLookup lookup)
        {
            if (lookup is ManiaSkinConfigurationLookup mania)
            {
                // Keep piano's lane geometry. Resolve artwork, colours, timing and effect sizes from 7K.
                if (mania.Lookup is not (LegacyManiaSkinConfigurationLookups.ColumnWidth or
                    LegacyManiaSkinConfigurationLookups.LeftColumnSpacing or LegacyManiaSkinConfigurationLookups.RightColumnSpacing))
                {
                    if (skipBeatmapArtwork) return null;
                    if (ownSkin != null) return GetOwnSkinConfig<TValue>(Skin, mania.Lookup, mania.ColumnIndex);
                }

                switch (mania.Lookup)
                {
                    case LegacyManiaSkinConfigurationLookups.ColumnWidth:
#if PIANO_STANDALONE
                        // Stock mania uses these flow slots to measure the stage; the visible columns have piano geometry.
                        if (keyboard != null) return SkinUtils.As<TValue>(new Bindable<float>(keyboard.Width / notes.Length));
#endif
                        return SkinUtils.As<TValue>(new Bindable<float>(mania.ColumnIndex is int lane ? widthFor(lane) : laneWidth));

                    case LegacyManiaSkinConfigurationLookups.LeftColumnSpacing:
                    case LegacyManiaSkinConfigurationLookups.RightColumnSpacing:
                        return SkinUtils.As<TValue>(new Bindable<float>(0));

                    case LegacyManiaSkinConfigurationLookups.HitPosition:
                        return SkinUtils.As<TValue>(new Bindable<float>(KeyHeight));

                    case LegacyManiaSkinConfigurationLookups.ColumnBackgroundColour when mania.ColumnIndex is int index:
                        return SkinUtils.As<TValue>(new Bindable<Color4>(midiLayout ? StageColour : standardLaneColour(index)));
                }
            }

            return base.GetConfig<TLookup, TValue>(lookup);
        }

        internal static IBindable<T>? GetOwnSkinConfig<T>(ISkin skin, LegacyManiaSkinConfigurationLookups lookup, int? lane) where T : notnull
        {
            int? column = lane % 2;
            var configured = skin.GetConfig<LegacyManiaSkinConfigurationLookup, T>(new LegacyManiaSkinConfigurationLookup(7, lookup, column));
            if (configured != null || column == null) return configured;

            // Legacy mania normally mirrors its default filenames from the stage edges.
            // Supply the two names explicitly so the pattern continues across the midpoint.
            int number = column.Value + 1;
            string? name = lookup switch
            {
                LegacyManiaSkinConfigurationLookups.KeyImage => $"mania-key{number}",
                LegacyManiaSkinConfigurationLookups.KeyImageDown => $"mania-key{number}D",
                LegacyManiaSkinConfigurationLookups.NoteImage => $"mania-note{number}",
                LegacyManiaSkinConfigurationLookups.HoldNoteHeadImage => $"mania-note{number}H",
                LegacyManiaSkinConfigurationLookups.HoldNoteBodyImage => $"mania-note{number}L",
                LegacyManiaSkinConfigurationLookups.HoldNoteTailImage => $"mania-note{number}T",
                _ => null
            };
            return name == null ? null : SkinUtils.As<T>(new Bindable<string>(name));
        }

        // Tint the parent so legacy animations and their miss transitions stay intact.
        private partial class OwnSkinNote : Container
        {
            public OwnSkinNote(Drawable piece)
            {
                RelativeSizeAxes = piece.RelativeSizeAxes;
                AutoSizeAxes = piece is LegacyBodyPiece ? Axes.None : Axes.Y;
                Child = piece;
            }

            [BackgroundDependencyLoader(true)]
            private void load(DrawableRuleset? ruleset, DrawableHitObject? drawable)
            {
                PianoHandOverlay.BindNoteColour(this, ruleset, drawable,
                    slot => Colour = slot > 0 ? PianoHandOverlay.SlotColour(slot) : Colour4.White);
            }
        }

        private partial class OwnSkinColumnBackground(PianoSkin skin) : LegacyColumnBackground
        {
            protected override void LoadComplete()
            {
                base.LoadComplete();
                if (skin.startsRightHand(Column.Index)) AddInternal(octaveDivider());
            }
        }

        private partial class PianoJudgement(HitResult result) : DefaultManiaJudgementPiece(result)
        {
            protected override void LoadComplete()
            {
                base.LoadComplete();
                // Match the six printed rows in the Prisma right sidebar.
                var (label, colour) = Result switch
                {
                    HitResult.Perfect => ("MAX", new Color4(174, 145, 252, 255)),
                    HitResult.Great => ("300", new Color4(57, 205, 229, 255)),
                    HitResult.Good => ("200", new Color4(136, 233, 159, 255)),
                    HitResult.Ok => ("100", new Color4(233, 211, 97, 255)),
                    HitResult.Meh => ("50", new Color4(229, 173, 131, 255)),
                    HitResult.Miss => ("MISS", new Color4(234, 88, 178, 255)),
                    _ => throw new ArgumentOutOfRangeException()
                };
                JudgementText.Text = label;
                JudgementText.Font = OsuFont.GetFont(size: 34, weight: FontWeight.Bold);
                JudgementText.Colour = colour;
                JudgementText.Shadow = true;
            }
        }

        private static Box octaveDivider() => new() { RelativeSizeAxes = Axes.Y, Width = 1.5f, Colour = new Color4(142, 150, 164, 255) };

        private bool isBlackKey(int index) => MidiKeyboardLayout.IsSharp(notes[index]);

        private float widthFor(int index) => keyboard?.GetColumn(index).Width ?? laneWidth;

        private bool usesBluePalette(int index) => keyboard == null
            ? index < firstRightLane
            : (notes[index] / 12 - keyboard.FirstPitch / 12) % 2 == 0;

        private Color4 standardLaneColour(int index) => StandardNoteShape.LaneColour(profile.Layout, usesBluePalette(index), index);

        private bool startsRightHand(int lane) => keyboard == null && lane > 0 && lane == firstRightLane;

        private Color4 accent(int index) => usesBluePalette(index)
            ? (isBlackKey(index) ? new Color4(54, 100, 235, 255) : new Color4(61, 186, 255, 255))
            : (isBlackKey(index) ? new Color4(224, 86, 34, 255) : new Color4(255, 162, 77, 255));

        internal static Sprite Artwork(TextureStore textures, string name) => new()
        {
            Name = name,
            Texture = textures.Get($"Prisma/{name}@2x") ?? textures.Get($"Prisma/{name}"),
            Anchor = Anchor.Centre, Origin = Anchor.Centre,
            RelativeSizeAxes = Axes.Both,
            Size = Vector2.One
        };

        private OsuSpriteText label(int index, Color4 colour, ReadableKeyCombinationProvider names, bool includeOctave)
        {
            float width = widthFor(index);
            bool rotate = includeOctave ? width < 28 : isBlackKey(index) && width < 18;
            float size = includeOctave ? Math.Min(18, width < 28 ? width : width / 2.4f) : Math.Min(26, width * (isBlackKey(index) ? 0.92f : 1.2f));
            bool rectangleKey = includeOctave && profile.Layout == PianoLayout.Rectangles;
            if (rectangleKey) size = Math.Min(24, (rotate ? KeyHeight : width) * 0.72f);
            string text = profile.IsMidiPreset
                ? (includeOctave ? PianoProfile.NoteName(notes[index]) : PianoProfile.PitchClassName(notes[index]))
                : PianoKey.DisplayInput(profile.Keys[index].Input, names);
            if (!profile.IsMidiPreset)
                size = Math.Min(size, (rotate ? KeyHeight * 0.55f : width) / Math.Max(1, text.Length * 0.7f));
            return new OsuSpriteText
            {
                Text = text,
                Anchor = Anchor.Centre, Origin = Anchor.Centre,
                Rotation = rotate ? -90 : 0,
                Font = OsuFont.GetFont(size: size, weight: includeOctave && !rectangleKey ? FontWeight.Medium : FontWeight.Bold),
                Colour = colour,
                Shadow = !includeOctave,
                ShadowColour = new Color4(9, 13, 24, 255),
            };
        }

        private Container noteCaption(int index, ReadableKeyCombinationProvider names)
        {
            var result = new Container { RelativeSizeAxes = Axes.Both };
            var text = label(index, Color4.White, names, includeOctave: false);
            float stroke = Math.Clamp(widthFor(index) * 0.035f, 0.55f, 1.8f);
            foreach (var offset in new[] { -Vector2.UnitX, Vector2.UnitX, -Vector2.UnitY, Vector2.UnitY })
            {
                var outline = label(index, new Color4(13, 20, 34, 255), names, includeOctave: false);
                outline.Shadow = false;
                outline.Position = offset * stroke;
                result.Add(outline);
            }
            text.Shadow = false;
            result.Add(text);
            return result;
        }

        internal readonly record struct BackingLookup(int Lane) : ISkinComponentLookup;
        internal static readonly Colour4 AutomaticTint = Colour4.FromHex("AAAAAA");

        // Match the glass and label of a played hold without creating a judged
        // hit object or requiring a DrawableHoldNote for the accompaniment.
        private partial class BackingPiece(PianoSkin skin, int lane) : CompositeDrawable
        {
            private Container? caption;
            private readonly IBindable<ScrollingDirection> direction = new Bindable<ScrollingDirection>();

            [BackgroundDependencyLoader]
            private void load(IScrollingInfo scrolling, ReadableKeyCombinationProvider names)
            {
                RelativeSizeAxes = Axes.X;
                Colour = AutomaticTint;
                if (!skin.midiLayout)
                {
                    InternalChild = new StandardNoteShape(skin.profile.Layout, skin.usesBluePalette(lane), lane, ShapePart.Hold);
                    return;
                }
                Masking = true;
                CornerRadius = Math.Min(4, skin.widthFor(lane) / 3);
                AddInternal(new NoteGlass(skin.accent(lane)));
                AddInternal(caption = skin.noteCaption(lane, names));
                caption.RelativeSizeAxes = Axes.X;
                float whiteWidth = skin.widthFor(lane) / (skin.isBlackKey(lane) ? MidiKeyboardLayout.SharpWidthRatio : 1);
                caption.Height = Math.Clamp(whiteWidth * 0.55f, 25, 36);
                direction.BindTo(scrolling.Direction);
                direction.BindValueChanged(e => caption.Anchor = caption.Origin =
                    e.NewValue == ScrollingDirection.Down ? Anchor.BottomCentre : Anchor.TopCentre, true);
            }

            protected override void Update()
            {
                base.Update();
                if (caption != null) caption.Alpha = DrawHeight >= caption.Height * 0.75f ? 1 : 0;
            }
        }

        private partial class PianoHoldBody(PianoSkin skin) : CompositeDrawable, IHoldNoteBody
        {
            public bool CoversHeadAndTail => true;

            private readonly IBindable<bool> holding = new Bindable<bool>();
            private readonly IBindable<ScrollingDirection> direction = new Bindable<ScrollingDirection>();
            private DrawableHoldNote hold = null!;
            private Drawable highlight = null!;
            private Drawable? marker;

            [BackgroundDependencyLoader]
            private void load(Column column, DrawableHitObject drawableObject, IScrollingInfo scrolling, ReadableKeyCombinationProvider names)
            {
                hold = (DrawableHoldNote)drawableObject;
                RelativeSizeAxes = Axes.Both;
                Masking = true;
                if (skin.midiLayout)
                    CornerRadius = Math.Min(4, skin.widthFor(column.Index) / 3);

                Drawable surface() => skin.midiLayout
                    ? new NoteGlass(skin.accent(column.Index))
                    : new StandardNoteShape(skin.profile.Layout, skin.usesBluePalette(column.Index), column.Index, ShapePart.Hold);
                AddInternal(surface());
                AddInternal(highlight = surface());
                highlight.Blending = BlendingParameters.Additive;
                holding.BindTo(hold.IsHolding);
                holding.BindValueChanged(e => highlight.Alpha = e.NewValue ? 0.40f : 0, true);

                if (skin.midiLayout)
                {
                    var caption = skin.noteCaption(column.Index, names);
                    caption.RelativeSizeAxes = Axes.X;
                    float whiteWidth = skin.widthFor(column.Index) / (skin.isBlackKey(column.Index) ? MidiKeyboardLayout.SharpWidthRatio : 1);
                    caption.Height = Math.Clamp(whiteWidth * 0.55f, 25, 36);
                    marker = caption;
                }

                if (marker == null) return;
                marker.Anchor = Anchor.TopCentre;
                marker.Origin = Anchor.Centre;
                AddInternal(marker);
                direction.BindTo(scrolling.Direction);
            }

            protected override void Update()
            {
                base.Update();
                // Match legacy mania's 60 ms dim from the first missed part of the hold.
                Colour = hold.MissingStartTime.Value is double missedAt
                    ? Interpolation.ValueAt(Math.Clamp(Time.Current - missedAt, 0, 60), Color4.White, Color4.DarkGray, 0, 60)
                    : Color4.White;

                if (marker == null || hold.HitObject == null || hold.Head == null) return;

                // In stock lazer the body keeps scrolling behind a mask while the head
                // stays on the judgement line. Position the label inside the visible glass.
                float edge = ToLocalSpace(hold.Head.ToScreenSpace(Vector2.Zero)).Y;
                float halfHeight = marker.DrawHeight / 2;
                bool down = direction.Value == ScrollingDirection.Down;
                float visible = Math.Clamp(down ? edge : DrawHeight - edge, 0, DrawHeight);
                marker.Y = down ? visible - Math.Min(halfHeight, visible / 2)
                                : DrawHeight - visible + Math.Min(halfHeight, visible / 2);
            }

            public void Recycle() { }
        }

        private partial class LanePiece : CompositeDrawable
        {
            private readonly PianoSkin skin;
            private readonly ManiaSkinComponents component;

            public LanePiece(PianoSkin skin, ManiaSkinComponents component)
            {
                this.skin = skin;
                this.component = component;
                RelativeSizeAxes = component == ManiaSkinComponents.ColumnBackground ? Axes.Both : Axes.X;
                if (RelativeSizeAxes == Axes.X)
                    Height = 32;
                Masking = true;
            }

            [BackgroundDependencyLoader]
            private void load(Column column, ReadableKeyCombinationProvider names)
            {
                if (component == ManiaSkinComponents.Note)
                {
                    float whiteWidth = skin.widthFor(column.Index);
                    if (skin.isBlackKey(column.Index))
                        whiteWidth /= MidiKeyboardLayout.SharpWidthRatio;
                    Height = Math.Clamp(whiteWidth * 0.86f, 25, 54);
                }
                switch (component)
                {
                    case ManiaSkinComponents.ColumnBackground:
                        if (!skin.sparseKeyboard) AddInternal(new Box { RelativeSizeAxes = Axes.Both, Colour = StageColour });
                        if ((!skin.sparseKeyboard && skin.profile.StartsOctave(column.Index)) || skin.startsRightHand(column.Index))
                            AddInternal(octaveDivider());
                        break;

                    default:
                        CornerRadius = Math.Min(4, skin.widthFor(column.Index) / 3);
                        AddInternal(new NoteGlass(skin.accent(column.Index), tapGlint: true));
                        AddInternal(skin.noteCaption(column.Index, names));
                        break;
                }
            }
        }

        private partial class StandardPiece(PianoSkin skin, ManiaSkinComponents component) : CompositeDrawable
        {
            [BackgroundDependencyLoader]
            private void load(Column column)
            {
                if (component == ManiaSkinComponents.ColumnBackground)
                {
                    RelativeSizeAxes = Axes.Both;
                    InternalChild = new Box { RelativeSizeAxes = Axes.Both, Colour = column.Index % 2 == 0 ? StageColour : new Color4(23, 24, 32, 255) };
                    if (skin.startsRightHand(column.Index)) AddInternal(octaveDivider());
                    return;
                }

                RelativeSizeAxes = Axes.X;
                AutoSizeAxes = Axes.Y;
                InternalChild = new StandardNoteShape(skin.profile.Layout, skin.usesBluePalette(column.Index), column.Index, ShapePart.Tap) { Anchor = Anchor.Centre, Origin = Anchor.Centre };
            }
        }

        private partial class PianoHitTarget(PianoSkin skin) : CompositeDrawable
        {
            [Resolved]
            private Column column { get; set; } = null!;
            private readonly IBindable<ScrollingDirection> direction = new Bindable<ScrollingDirection>();
            [BackgroundDependencyLoader]
            private void load(IScrollingInfo scrolling)
            {
                RelativeSizeAxes = Axes.X;
                var colour = skin.midiLayout ? skin.accent(column.Index) : skin.standardLaneColour(column.Index);
                Drawable target = skin.profile.Layout == PianoLayout.Circles
                    ? new StandardNoteShape(PianoLayout.Circles, skin.usesBluePalette(column.Index), column.Index, ShapePart.Socket)
                    : new Box { RelativeSizeAxes = Axes.X, Height = 2, Colour = skin.midiLayout ? new Color4(132, 143, 151, 255) : colour };
                AddInternal(target);
                bool ringTick = skin.profile.Layout == PianoLayout.Circles && (column.Index + 1) % 4 == 0;
                Box? guide = null;
                if (ringTick)
                {
                    guide = new Box
                    {
                        Anchor = Anchor.Centre, Width = 3, Height = 5,
                        Colour = colour, Alpha = 0.9f
                    };
                    AddInternal(guide);
                }
                direction.BindTo(scrolling.Direction);
                direction.BindValueChanged(e =>
                {
                    bool up = e.NewValue == ScrollingDirection.Up;
                    target.Anchor = Anchor.Centre;
                    target.Origin = up ? Anchor.TopCentre : Anchor.BottomCentre;
                    if (guide != null)
                    {
                        guide.Origin = up ? Anchor.BottomCentre : Anchor.TopCentre;
                        guide.Y = up ? -3 : 3;
                    }
                }, true);
            }

        }

        private partial class PianoLighting(PianoSkin skin) : CompositeDrawable
        {
            [Resolved]
            private Column column { get; set; } = null!;
            [Resolved]
            private ManiaInputManager input { get; set; } = null!;
            private readonly IBindable<ScrollingDirection> direction = new Bindable<ScrollingDirection>();
            private Sprite press = null!;
            private bool pressed;

            [BackgroundDependencyLoader]
            private void load(IScrollingInfo scrolling, TextureStore textures)
            {
                RelativeSizeAxes = Axes.Both;
                press = Artwork(textures, "press");
                press.Colour = skin.midiLayout ? skin.accent(column.Index) : skin.standardLaneColour(column.Index);
                press.RelativeSizeAxes = Axes.X;
                press.Blending = BlendingParameters.Additive;
                press.Alpha = 0;
                press.Height = 320;
                AddInternal(press);
                direction.BindTo(scrolling.Direction);
                direction.BindValueChanged(e =>
                {
                    bool up = e.NewValue == ScrollingDirection.Up;
                    press.Anchor = up ? Anchor.TopCentre : Anchor.BottomCentre;
                    press.Origin = Anchor.BottomCentre;
                    press.Y = up ? skin.KeyHeight : -skin.KeyHeight;
                    press.Scale = new Vector2(1, up ? -1 : 1);
                }, true);
            }

            protected override void Update()
            {
                base.Update();
                bool down = input.KeyBindingContainer.PressedActions.Contains(column.Action.Value);
                if (down != pressed)
                {
                    pressed = down;
                    press.FadeTo(down ? 1 : 0, down ? 25 : 120);
                }

            }
        }

        // Colour only the key face. A real press lights the separate layer above it.
        private static void bindBackingKey(Column column, Sprite face, bool black)
        {
            var lane = column.UnderlayElements.Children.OfType<PianoBackingLane>().FirstOrDefault();
            if (lane == null) return;

            var tint = black ? Colour4.FromHex("719AB8") : Colour4.FromHex("627B92");
            face.OnUpdate += _ => face.Colour = lane.IsPlaying ? tint : Colour4.White;
        }

        // A separate full-size layer inside each key respects the actual sharp
        // overlap, key height and caption, even with reverse scrolling.
        internal static Box SustainFace(DrawableRuleset? ruleset, int lane, Drawable owner, OsuSpriteText? label = null)
        {
            var fill = new Box
            {
                Name = "Sustain", RelativeSizeAxes = Axes.Both, Alpha = 0,
                Colour = PianoPedalOverlay.Gold
            };
            if (ruleset is DrawablePianoRuleset { PedalKeyboard: { } instrument })
            {
                var original = label?.Colour;
                bool lit = false;
                owner.OnUpdate += _ =>
                {
                    bool next = instrument.Sustaining(lane);
                    if (next == lit) return;
                    lit = next;
                    fill.FadeTo(next ? 0.96f : 0, next ? 28 : 90);
                    if (label != null) label.Colour = next ? Colour4.Black : original!.Value;
                };
            }
            return fill;
        }

        private partial class RectangleKeys(PianoSkin skin) : CompositeDrawable, IKeyBindingHandler<ManiaAction>
        {
            private readonly IBindable<ScrollingDirection> direction = new Bindable<ScrollingDirection>();
            private Sprite light = null!;
            [Resolved]
            private Column column { get; set; } = null!;

            [BackgroundDependencyLoader(true)]
            private void load(IScrollingInfo scrolling, TextureStore textures, ReadableKeyCombinationProvider names, DrawableRuleset? ruleset)
            {
                RelativeSizeAxes = Axes.Both;
                bool black = column.Index % 2 == 1;
                var face = Artwork(textures, black ? "ebony" : "ivory");
                light = Artwork(textures, black ? "ebony-lit" : "ivory");
                bindBackingKey(column, face, black);
                light.Colour = skin.standardLaneColour(column.Index);
                light.Alpha = 0;
                var caption = skin.label(column.Index, black ? Color4.White : Color4.Black, names, includeOctave: true);
                var bed = new Container { RelativeSizeAxes = Axes.X, Height = key_height, Children = new Drawable[] { face, light, SustainFace(ruleset, column.Index, this, caption), caption } };
                InternalChild = bed;
                direction.BindTo(scrolling.Direction);
                direction.BindValueChanged(e =>
                {
                    bool up = e.NewValue == ScrollingDirection.Up;
                    bed.Anchor = bed.Origin = up ? Anchor.TopCentre : Anchor.BottomCentre;
                    face.Scale = light.Scale = new Vector2(1, up ? -1 : 1);
                }, true);
            }

            public bool OnPressed(KeyBindingPressEvent<ManiaAction> e)
            {
                if (e.Action == column.Action.Value) light.FadeTo(0.85f, 35);
                return false;
            }

            public void OnReleased(KeyBindingReleaseEvent<ManiaAction> e)
            {
                if (e.Action == column.Action.Value) light.FadeOut(120);
            }
        }

        // Unassigned pitches fill the gaps in a sparse MIDI layout. Naturals sit behind
        // active keys and sharps in front, without creating extra playable columns.
        private partial class InactiveKeys(PianoSkin skin, bool sharps) : CompositeDrawable
        {
            private readonly IBindable<ScrollingDirection> direction = new Bindable<ScrollingDirection>();

            [BackgroundDependencyLoader]
            private void load(IScrollingInfo scrolling, TextureStore textures)
            {
                var keyboard = skin.keyboard!;
                RelativeSizeAxes = Axes.Both;
                if (!sharps) AddInternal(new Box { RelativeSizeAxes = Axes.Both, Colour = StageColour });
                var bed = new Container { RelativeSizeAxes = Axes.X, Height = keyboard.KeyHeight };
                AddInternal(bed);
                var assigned = skin.notes.ToHashSet();
                for (int pitch = keyboard.FirstPitch; pitch <= keyboard.LastPitch; pitch++)
                {
                    var column = keyboard.ForPitch(pitch);
                    if (!sharps && pitch > keyboard.FirstPitch && pitch % 12 == 0)
                    {
                        var divider = octaveDivider();
                        divider.RelativePositionAxes = Axes.X;
                        divider.X = column.X / keyboard.Width;
                        AddInternal(divider);
                    }
                    if (assigned.Contains(pitch) || MidiKeyboardLayout.IsSharp(pitch) != sharps) continue;
                    var face = Artwork(textures, sharps ? "ebony" : "ivory");
                    face.Colour = new Color4(120, 120, 130, 255);
                    bed.Add(new Container
                    {
                        RelativeSizeAxes = Axes.X, RelativePositionAxes = Axes.X, X = column.X / keyboard.Width,
                        Width = column.Width / keyboard.Width, Height = sharps ? keyboard.SharpHeight : keyboard.KeyHeight, Child = face
                    });
                }
                if (!sharps)
                    bed.Add(new Box { RelativeSizeAxes = Axes.X, Height = 2, Colour = new Color4(132, 143, 151, 255) });
                direction.BindTo(scrolling.Direction);
                direction.BindValueChanged(e =>
                {
                    bool up = e.NewValue == ScrollingDirection.Up;
                    bed.Anchor = bed.Origin = up ? Anchor.TopCentre : Anchor.BottomCentre;
                    bed.Scale = new Vector2(1, up ? -1 : 1);
                    // Flip around the centre of the key bed rather than its screen edge.
                    bed.Y = up ? keyboard.KeyHeight : 0;
                }, true);
            }
        }

        // The column normally accepts touches anywhere in its bounds, including below the sharp.
        private partial class InactiveTouchArea : Drawable
        {
            protected override bool OnTouchDown(TouchDownEvent e) => true;
        }

        private partial class MidiKeyArea : CompositeDrawable, IKeyBindingHandler<ManiaAction>
        {
            private readonly PianoSkin skin;
            private readonly IBindable<ScrollingDirection> direction = new Bindable<ScrollingDirection>();
            private Sprite light = null!;

            [Resolved]
            private Column column { get; set; } = null!;

            public MidiKeyArea(PianoSkin skin)
            {
                this.skin = skin;
                RelativeSizeAxes = Axes.Both;
            }

            [BackgroundDependencyLoader(true)]
            private void load(IScrollingInfo scrolling, TextureStore textures, ReadableKeyCombinationProvider names, DrawableRuleset? ruleset)
            {
                bool black = skin.isBlackKey(column.Index);
                string materialName = black ? "ebony" : "ivory";
                var face = Artwork(textures, materialName);
                light = Artwork(textures, black ? "ebony-lit" : "ivory");
                bindBackingKey(column, face, black);
                light.Colour = skin.accent(column.Index);
                light.Alpha = 0;
                var caption = skin.label(column.Index, black ? Color4.White : Color4.Black, names, includeOctave: true);
                var key = new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Width = 1,
                    Height = black ? skin.keyboard!.SharpHeight : skin.KeyHeight,
                    Children = new Drawable[] { face, light, SustainFace(ruleset, column.Index, this, caption), caption }
                };
                Sprite? castShadow = null;
                float width = skin.widthFor(column.Index);
                if (black)
                {
                    castShadow = Artwork(textures, "ebony-shadow");
                    castShadow.Depth = 1;
                    castShadow.Size = new Vector2(93f / 77, 259f / 243);
                    castShadow.X = Math.Min(2.2f, width * 0.06f);
                    key.Add(castShadow);
                }
                if (skin.profile.IsMidiPreset)
                    caption.Font = OsuFont.GetFont(size: Math.Min(black ? 20 : 28, width * (width < 28 ? 0.93f : 0.52f)), weight: FontWeight.Bold);
                if (skin.profile.StartsOctave(column.Index) || skin.startsRightHand(column.Index))
                    key.Add(octaveDivider());

                var keyBed = new Container { RelativeSizeAxes = Axes.X, Height = skin.KeyHeight, Child = key };
                Container? edgeFill = null;
                var keyboard = skin.keyboard!;
                // Compose has equal, non-overlapping mouse targets. Slice the ivory faces at
                // lane boundaries so they meet beneath each sharp without moving the targets.
                if (column is EditorColumn)
                {
                    int lane = column.Index;
                    keyBed.Masking = true;
                    if (black)
                    {
                        key.Width = 0.86f;
                        for (int side = -1; side <= 1; side += 2)
                        {
                            int neighbour = lane + side;
                            bool adjacent = neighbour >= 0 && neighbour < skin.notes.Length
                                            && skin.notes[neighbour] == skin.notes[lane] + side;
                            var ivory = Artwork(textures, "ivory");
                            ivory.Anchor = ivory.Origin = side < 0 ? Anchor.CentreRight : Anchor.CentreLeft;
                            ivory.Width = adjacent ? 2 * editorIvoryWidth(neighbour) : 2;
                            keyBed.Add(new Container
                            {
                                RelativeSizeAxes = Axes.Both, Width = 0.5f, Depth = 1, Masking = true,
                                Anchor = side < 0 ? Anchor.CentreLeft : Anchor.CentreRight,
                                Origin = side < 0 ? Anchor.CentreLeft : Anchor.CentreRight,
                                Child = ivory
                            });
                            direction.BindValueChanged(e => ivory.Scale = new Vector2(1, e.NewValue == ScrollingDirection.Up ? -1 : 1), true);
                        }
                    }
                    else
                    {
                        face.Width = light.Width = editorIvoryWidth(lane);
                        face.RelativePositionAxes = light.RelativePositionAxes = Axes.X;
                        face.X = light.X = (hasAdjacentSharp(lane, 1) ? 0.25f : 0) - (hasAdjacentSharp(lane, -1) ? 0.25f : 0);
                    }
                }
                else if (skin.notes[column.Index] == keyboard.LastPitch && keyboard.RightEdgeFillFraction > 0)
                {
                    edgeFill = new Container
                    {
                        Anchor = Anchor.CentreRight, Origin = Anchor.CentreRight, Depth = 1,
                        RelativeSizeAxes = Axes.Both, Width = keyboard.RightEdgeFillFraction,
                        Children = new Drawable[]
                        {
                            Artwork(textures, "ivory"),
                            new InactiveTouchArea
                            {
                                Anchor = Anchor.BottomRight, Origin = Anchor.BottomRight,
                                RelativeSizeAxes = Axes.Both, Height = 1 - keyboard.SharpHeight / keyboard.KeyHeight
                            }
                        }
                    };
                    keyBed.Add(edgeFill);
                }
                InternalChild = keyBed;
                direction.BindTo(scrolling.Direction);
                direction.BindValueChanged(change =>
                {
                    bool up = change.NewValue == ScrollingDirection.Up;
                    keyBed.Anchor = keyBed.Origin = up ? Anchor.TopCentre : Anchor.BottomCentre;
                    key.Anchor = key.Origin = up ? Anchor.BottomCentre : Anchor.TopCentre;
                    face.Scale = light.Scale = new Vector2(1, up ? -1 : 1);
                    if (edgeFill != null) edgeFill.Scale = face.Scale;
                    if (castShadow != null)
                    {
                        castShadow.Scale = face.Scale;
                        castShadow.Y = up ? -2.5f : 2.5f;
                    }
                    // Leave natural labels visible below the overhanging sharps.
                    caption.RelativePositionAxes = Axes.Y;
                    caption.Y = (up ? -1 : 1) * (black ? 0.23f : 0.34f);
                }, true);
            }

            private bool hasAdjacentSharp(int lane, int side)
            {
                int other = lane + side;
                return other >= 0 && other < skin.notes.Length && skin.notes[other] == skin.notes[lane] + side && skin.isBlackKey(other);
            }

            private float editorIvoryWidth(int lane) => 1 + (hasAdjacentSharp(lane, -1) ? 0.5f : 0) + (hasAdjacentSharp(lane, 1) ? 0.5f : 0);

            public bool OnPressed(KeyBindingPressEvent<ManiaAction> press)
            {
                if (press.Action == column.Action.Value)
                    light.FadeTo(0.85f, 35);
                return false;
            }

            public void OnReleased(KeyBindingReleaseEvent<ManiaAction> release)
            {
                if (release.Action == column.Action.Value)
                    light.FadeOut(150);
            }
        }
    }
}
