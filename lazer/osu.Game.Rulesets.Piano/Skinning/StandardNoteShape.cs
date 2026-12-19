using System;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Textures;
using osu.Game.Rulesets.Objects.Drawables;
using osu.Game.Rulesets.UI;
using osu.Game.Rulesets.UI.Scrolling;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Piano.Skinning;

internal enum ShapePart { Tap, Hold, Socket }

internal partial class StandardNoteShape(PianoLayout layout, bool leftHand, int lane, ShapePart part = ShapePart.Tap, float? maxWidth = null) : CompositeDrawable
{
    private readonly IBindable<ScrollingDirection> direction = new Bindable<ScrollingDirection>(ScrollingDirection.Down);
    private Container face = null!;

    internal static bool IsDarkLane(PianoLayout layout, int lane) => (layout is PianoLayout.Rectangles or PianoLayout.Circles) && lane % 2 == 1;

    internal static Color4 LaneColour(PianoLayout layout, bool leftHand, int lane)
    {
        if (IsDarkLane(layout, lane))
            return leftHand ? new Color4(63, 109, 202, 255) : new Color4(157, 93, 53, 255);

        return leftHand ? new Color4(96, 207, 251, 255) : new Color4(255, 169, 107, 255);
    }

    [BackgroundDependencyLoader(true)]
    private void load(TextureStore textures, IScrollingInfo? scrolling, DrawableRuleset? ruleset, DrawableHitObject? drawable)
    {
        RelativeSizeAxes = part == ShapePart.Hold ? Axes.Both : Axes.X;
        var tint = LaneColour(layout, leftHand, lane);
        InternalChild = face = new Container
        {
            Name = part.ToString(), Anchor = Anchor.Centre, Origin = Anchor.Centre, Masking = true,
            BorderColour = tint
        };
        if (layout is (PianoLayout.Rectangles or PianoLayout.Circles) && part != ShapePart.Socket)
            face.Add(new NoteGlass(tint, tapGlint: part == ShapePart.Tap, frame: face));
        else
        {
            face.Add(new Box { RelativeSizeAxes = Axes.Both, Colour = tint, Alpha = part == ShapePart.Socket ? 0.15f : 0.3f });
            if (part == ShapePart.Socket)
                face.Add(PianoSkin.SustainFace(ruleset, lane, this));
            else
            {
                string material = leftHand ? "0-glass" : "1-glass";
                bool dark = IsDarkLane(layout, lane);
                var glass = PianoSkin.Artwork(textures, dark ? material + "-dark" : material);
                if (dark && !leftHand) glass.Colour = new Color4(205, 184, 165, 255);
                face.Add(glass);
                PianoHandOverlay.BindNoteColour(this, ruleset, drawable,
                    slot => face.Colour = slot > 0 ? PianoHandOverlay.SlotColour(slot) : Colour4.White);
            }
        }

        if (layout == PianoLayout.Rectangles && part == ShapePart.Tap)
        {
            var edge = new Box
            {
                RelativeSizeAxes = Axes.X, Height = 2,
                Colour = Color4.White,
                Alpha = 0.8f
            };
            face.Add(edge);
            void positionEdge(ScrollingDirection direction) =>
                edge.Anchor = edge.Origin = direction == ScrollingDirection.Down ? Anchor.BottomCentre : Anchor.TopCentre;
            if (scrolling != null) direction.BindTo(scrolling.Direction);
            direction.BindValueChanged(e => positionEdge(e.NewValue), true);
        }
    }

    protected override void Update()
    {
        base.Update();
        float width = Math.Min(maxWidth ?? (layout == PianoLayout.Circles ? 52 : 72), DrawWidth * 0.86f);
        if (width <= 0) return;

        // Stage width changes independently of scroll speed and height.
        var origin = ToScreenSpace(Vector2.Zero);
        float ratio = (ToScreenSpace(Vector2.UnitX) - origin).Length / Math.Max(0.001f, (ToScreenSpace(Vector2.UnitY) - origin).Length);
        if (ratio <= 0) return;
        float depth = part switch
        {
            ShapePart.Hold => DrawHeight / ratio,
            _ when layout == PianoLayout.Circles => width,
            _ => Math.Clamp(width * 0.46f, 9, 22)
        };
        face.Size = new Vector2(width, Math.Max(0, depth));
        face.Scale = new Vector2(1, ratio);
        face.CornerRadius = layout == PianoLayout.Circles ? Math.Min(width, face.Height) / 2 : Math.Min(2, face.Height / 2);
        face.BorderThickness = part switch
        {
            ShapePart.Hold when layout is PianoLayout.Rectangles or PianoLayout.Circles => 0,
            ShapePart.Socket => Math.Min(3, width / 8),
            _ => Math.Min(1.2f, width / 10)
        };
        if (part != ShapePart.Hold) Height = depth * ratio;
    }
}
