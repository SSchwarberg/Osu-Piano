using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osuTK;

namespace osu.Game.Rulesets.Piano.Skinning;

// Four white keys with the three black keys shown as cut-outs in the toolbar tint.
internal partial class PianoIcon : CompositeDrawable
{
    public PianoIcon()
    {
        Size = new Vector2(32);
        for (int key = 0; key < 4; key++)
        {
            float x = key * 8;
            float left = key == 0 ? 0 : 2;
            float right = key == 3 ? 0 : 2;
            addKeyPart(x + left, 4, 7 - left - right, 15);
            addKeyPart(x, 19, 7, 9);
        }
    }

    [Resolved(canBeNull: true)]
    private OsuGame? game { get; set; }

    protected override void LoadComplete()
    {
        base.LoadComplete();
        if (game != null) PianoNativeOnline.Attach(game);
    }

    private void addKeyPart(float x, float y, float width, float height) => AddInternal(new Box
    {
        RelativePositionAxes = Axes.Both,
        RelativeSizeAxes = Axes.Both,
        Position = new Vector2(x, y) / 32,
        Size = new Vector2(width, height) / 32
    });
}
