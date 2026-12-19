using System;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Cursor;
using osu.Game.Graphics.UserInterface;
using osu.Game.Rulesets.Piano.Skinning;
using osu.Game.Skinning;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoSettings
{
    private static readonly Color4 panel = new(40, 37, 48, 255);
    private static readonly Color4 control = new(60, 55, 70, 255);
    private static readonly Color4 selected = new(90, 71, 118, 255);
    private static readonly Color4 accent = new(198, 175, 249, 255);
    private static readonly Color4 muted = new(194, 187, 205, 255);
    private static readonly Color4 mint = new(130, 226, 202, 255);

    private static FillFlowContainer flow(float spacing = 6) => new()
    {
        RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Direction = FillDirection.Vertical, Spacing = new Vector2(0, spacing)
    };

    private static OsuSpriteText label(string text, float size = 16, Color4? colour = null, bool bold = false) => new TruncatingSpriteText()
    {
        Text = text, Colour = colour ?? Color4.White, Font = OsuFont.GetFont(size: size, weight: bold ? FontWeight.Bold : FontWeight.Regular)
    };

    private static Container card(FillFlowContainer contents)
    {
        contents.Padding = new MarginPadding(10);
        return new Container
        {
            RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Masking = true, CornerRadius = 7,
            Children = new Drawable[] { new Box { RelativeSizeAxes = Axes.Both, Colour = panel }, contents }
        };
    }

    private static Container row(float height, params (float Width, Drawable Item)[] items)
    {
        var result = new Container { RelativeSizeAxes = Axes.X, Height = height };
        float x = 0;
        foreach (var (width, item) in items)
        {
            item.Anchor = item.Origin = Anchor.CentreLeft;
            result.Add(new Container
            {
                RelativeSizeAxes = Axes.Both, RelativePositionAxes = Axes.X, Width = width, X = x,
                Padding = new MarginPadding { Right = 3 }, Child = item
            });
            x += width;
        }
        return result;
    }

    private partial class ProfileButton : OsuButton
    {
        public ProfileButton(string text, Action action, Color4 background, Color4? foreground = null, bool leftAligned = false)
        {
            Text = text;
            Action = action;
            BackgroundColour = background;
            SpriteText.Colour = foreground ?? Color4.White;
            RelativeSizeAxes = Axes.X;
            Height = 30;
            if (leftAligned)
            {
                SpriteText.Anchor = SpriteText.Origin = Anchor.CentreLeft;
                SpriteText.X = 8;
            }
        }

        protected override SpriteText CreateText() => new TruncatingSpriteText
        {
            Anchor = Anchor.Centre, Origin = Anchor.Centre, Font = OsuFont.GetFont(size: 15, weight: FontWeight.SemiBold),
            Depth = -1
        };
    }

    private static ProfileButton button(string text, Action action, bool highlight = false) => new(text, action, highlight ? selected : control);
    private static ProfileButton primary(string text, Action action) => new(text, action, accent, panel);

    private partial class ClearPedalKey : OsuButton, IHasTooltip
    {
        public LocalisableString TooltipText => "Clear key. MIDI pedal stays enabled.";

        public ClearPedalKey(Action clear)
        {
            Anchor = Origin = Anchor.CentreRight;
            Size = new Vector2(30);
            BackgroundColour = Color4.Transparent;
            Action = clear;
            Add(new SpriteIcon
            {
                Anchor = Anchor.Centre, Origin = Anchor.Centre, Icon = FontAwesome.Solid.Times,
                Size = new Vector2(12), Colour = muted
            });
        }
    }

    private partial class ProfileList : RearrangeableListContainer<PianoProfile>
    {
        private readonly MoveCursor cursor = new();
        private readonly Guid active;
        private readonly Action<PianoProfile> edit;
        private readonly Action<Guid[]> saveOrder;

        public ProfileList(PianoLibrary library, Action<PianoProfile> edit, Action<Guid[]> saveOrder)
        {
            active = library.Active;
            this.edit = edit;
            this.saveOrder = saveOrder;
            RelativeSizeAxes = Axes.X;
            Height = Math.Min(6, library.Profiles.Length) * ProfileListItem.RowHeight;
            AddInternal(cursor);
            Items.AddRange(library.Profiles);
        }

        protected override ScrollContainer<Drawable> CreateScrollContainer() => new OsuScrollContainer { ScrollbarOverlapsContent = false };

        protected override RearrangeableListItem<PianoProfile> CreateDrawable(PianoProfile item) =>
            new ProfileListItem(item, item.Id == active, cursor, edit, () => Schedule(() => saveOrder(Items.Select(p => p.Id).ToArray())));
    }

    private partial class MoveCursor : CursorContainer
    {
        public MoveCursor()
        {
            State.Value = Visibility.Hidden;
            Depth = -100;
        }

        protected override Drawable CreateCursor() => new SpriteIcon
        {
            Icon = FontAwesome.Solid.ArrowsAltV, Size = new Vector2(22), Origin = Anchor.Centre,
            Colour = Color4.White, Shadow = true
        };
    }

    private partial class ProfileGrip : Container, IProvideCursor
    {
        public CursorContainer Cursor { get; }
        public bool ProvidingUserCursor => true;
        private readonly SpriteIcon bars;
        private readonly Action<bool> highlight;

        public ProfileGrip(MoveCursor cursor, Action<bool> highlight)
        {
            Cursor = cursor;
            this.highlight = highlight;
            Width = 24;
            RelativeSizeAxes = Axes.Y;
            Child = bars = new SpriteIcon
            {
                Icon = FontAwesome.Solid.Bars, Size = new Vector2(12), Colour = muted,
                Anchor = Anchor.Centre, Origin = Anchor.Centre
            };
        }

        protected override bool OnHover(HoverEvent e)
        {
            bars.Alpha = 0.25f;
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e) => bars.Alpha = 1;

        protected override bool OnMouseDown(MouseDownEvent e)
        {
            if (e.Button == MouseButton.Left) highlight(true);
            return false; // Let the rearrangeable list handle the drag.
        }

        protected override void OnMouseUp(MouseUpEvent e)
        {
            if (e.Button == MouseButton.Left) highlight(false);
        }
    }

    private partial class ProfileListItem : RearrangeableListItem<PianoProfile>
    {
        internal const float RowHeight = 46;
        private readonly ProfileGrip grip;
        private readonly Action dropped;

        public ProfileListItem(PianoProfile profile, bool active, MoveCursor cursor, Action<PianoProfile> edit, Action dropped)
            : base(profile)
        {
            this.dropped = dropped;
            RelativeSizeAxes = Axes.X;
            Height = RowHeight;
            Padding = new MarginPadding { Right = 5 };
            var highlight = new Container
            {
                RelativeSizeAxes = Axes.Both, Masking = true, CornerRadius = 5, Alpha = 0,
                BorderThickness = 2, BorderColour = mint,
                Child = new Box { RelativeSizeAxes = Axes.Both, Colour = mint, Alpha = 0.18f }
            };
            InternalChildren =
            [
                grip = new ProfileGrip(cursor, held => highlight.Alpha = held ? 1 : 0),
                new Container
                {
                    RelativeSizeAxes = Axes.Both, Padding = new MarginPadding { Left = grip.Width },
                    Child = new ProfileRow(profile, active, () => edit(profile))
                },
                highlight
            ];
        }

        protected override bool IsDraggableAt(Vector2 screenSpacePos) => grip.ReceivePositionalInputAt(screenSpacePos);

        protected override void OnDragEnd(DragEndEvent e)
        {
            base.OnDragEnd(e);
            dropped();
        }
    }

    private partial class ProfileRow : OsuButton
    {
        public ProfileRow(PianoProfile profile, bool active, Action open)
        {
            RelativeSizeAxes = Axes.X;
            Height = ProfileListItem.RowHeight;
            Action = open;
            BackgroundColour = active ? selected : control;
            var details = flow(0);
            details.Anchor = details.Origin = Anchor.CentreLeft;
            details.Padding = new MarginPadding { Left = 10, Right = active ? 76 : 28 };
            var title = label(profile.Name, 17, bold: true);
            title.RelativeSizeAxes = Axes.X;
            details.Add(title);
            var description = label($"{profile.Keys.Length} keys  ·  {(profile.IsMidiPreset ? "MIDI keyboard" : "Custom keys")}", 13, muted);
            description.RelativeSizeAxes = Axes.X;
            details.Add(description);
            Add(details);
            var state = label(active ? "●  Active" : "›", 14, active ? mint : muted, true);
            state.Anchor = state.Origin = Anchor.CentreRight;
            state.X = -10;
            Add(state);
        }
    }

    [Resolved]
    private SkinManager skins { get; set; } = null!;

    private Drawable previewNote(PianoProfile profile, int lane)
    {
        if (profile.Layout == PianoLayout.OwnSkin && skins.CurrentSkin.Value is LegacySkin skin)
        {
            string name = PianoSkin.GetOwnSkinConfig<string>(skin, LegacyManiaSkinConfigurationLookups.NoteImage, lane)!.Value;
            if (skins.GetAnimation(name, true, true) is Drawable note)
            {
                note.RelativeSizeAxes = Axes.Both;
                note.Size = Vector2.One;
                note.FillMode = FillMode.Fit;
                note.Anchor = note.Origin = Anchor.Centre;
                return note;
            }
        }

        return new StandardNoteShape(profile.Layout, lane < PianoProfile.FirstRightLane(profile.Keys.Length), lane, maxWidth: 22)
        {
            Anchor = Anchor.Centre, Origin = Anchor.Centre
        };
    }

    private Container preview(PianoProfile profile)
    {
        if (profile.Layout != PianoLayout.Midi)
        {
            var lanes = new Container { RelativeSizeAxes = Axes.X, Height = 30 };
            for (int i = 0; i < profile.Keys.Length; i++)
                lanes.Add(new Container
                {
                    RelativeSizeAxes = Axes.Both, RelativePositionAxes = Axes.X, Width = 1f / profile.Keys.Length, X = (float)i / profile.Keys.Length,
                    Child = previewNote(profile, i)
                });
            if (profile.Layout == PianoLayout.OwnSkin && profile.Keys.Length > 1)
                lanes.Add(new Box
                {
                    RelativeSizeAxes = Axes.Y, RelativePositionAxes = Axes.X,
                    X = (float)PianoProfile.FirstRightLane(profile.Keys.Length) / profile.Keys.Length, Width = 1.5f, Colour = muted
                });
            return lanes;
        }

        var notes = profile.Notes.ToHashSet();
        int first = notes.Min(), last = notes.Max();
        var pitches = Enumerable.Range(first, last - first + 1).ToArray();
        var layout = new MidiKeyboardLayout(pitches);
        var keys = new Container { RelativeSizeAxes = Axes.X, Height = 34, CornerRadius = 3, Masking = true };
        if (layout.RightEdgeFillFraction > 0)
        {
            keys.Add(new Box
            {
                Anchor = Anchor.TopRight, Origin = Anchor.TopRight,
                RelativeSizeAxes = Axes.Both, Width = layout.ForPitch(last).Width * layout.RightEdgeFillFraction / layout.Width,
                Colour = muted
            });
        }
        for (int i = 0; i < pitches.Length; i++)
        {
            var col = layout.GetColumn(i);
            bool black = MidiKeyboardLayout.IsSharp(pitches[i]);
            var colour = black ? (notes.Contains(pitches[i]) ? selected : panel) : (notes.Contains(pitches[i]) ? accent : muted);
            keys.Add(new Container
            {
                RelativeSizeAxes = Axes.Both, RelativePositionAxes = Axes.X, Depth = col.Depth,
                X = col.X / layout.Width, Width = col.Width / layout.Width, Height = black ? 0.65f : 1,
                Children = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = colour },
                    new Box { Anchor = Anchor.TopRight, Origin = Anchor.TopRight, RelativeSizeAxes = Axes.Y, Width = 1.25f, Colour = panel }
                }
            });
        }
        return keys;
    }
}
