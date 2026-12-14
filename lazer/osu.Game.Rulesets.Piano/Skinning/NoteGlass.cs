using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Piano.Skinning;

internal partial class NoteGlass : CompositeDrawable
{
    public NoteGlass(Color4 tint, bool tapGlint = false)
    {
        RelativeSizeAxes = Axes.Both;
        var shade = new Color4(tint.R * 0.42f, tint.G * 0.42f, tint.B * 0.42f, 1);
        AddInternal(new Box { RelativeSizeAxes = Axes.Both, Colour = ColourInfo.GradientHorizontal(tint, shade) });
        if (tapGlint)
            AddInternal(reflection(0.28f, 7));
        AddInternal(endShade(Anchor.TopCentre));
        AddInternal(endShade(Anchor.BottomCentre));
    }

    private static Container reflection(float position, float height)
    {
        var clear = new Color4(235, 248, 255, 0);
        var gleam = new Color4(235, 248, 255, 65);
        return new Container
        {
            RelativeSizeAxes = Axes.X, RelativePositionAxes = Axes.Y, Origin = Anchor.CentreLeft,
            Y = position, Height = height, Shear = new Vector2(0, 0.36f),
            Children =
            [
                new Box { RelativeSizeAxes = Axes.Both, Height = 0.5f, Colour = ColourInfo.GradientVertical(clear, gleam) },
                new Box
                {
                    RelativeSizeAxes = Axes.Both, Anchor = Anchor.BottomLeft, Origin = Anchor.BottomLeft,
                    Height = 0.5f, Colour = ColourInfo.GradientVertical(gleam, clear)
                }
            ]
        };
    }

    private static Box endShade(Anchor end)
    {
        var shade = new Color4(9, 24, 40, 120);
        var clear = new Color4(9, 24, 40, 0);
        return new Box
        {
            Anchor = end, Origin = end, RelativeSizeAxes = Axes.X, Height = 3,
            Colour = end == Anchor.TopCentre ? ColourInfo.GradientVertical(shade, clear) : ColourInfo.GradientVertical(clear, shade)
        };
    }
}
