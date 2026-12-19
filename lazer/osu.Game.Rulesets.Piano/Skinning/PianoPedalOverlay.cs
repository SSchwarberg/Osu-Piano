using System;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osuTK;

namespace osu.Game.Rulesets.Piano.Skinning;

// Actual controller state at the left. The scrolling recommendations never
// operate the pedal or depend on the player's timing.
internal partial class PianoPedalOverlay : Container
{
    internal static readonly Colour4 Gold = Colour4.FromHex("FFCF42");
    private static readonly Colour4 lift = Colour4.FromHex("74E6FF");
    private static readonly Colour4 muted = Colour4.FromHex("97B1C6");
    private static readonly Colour4 bed = Colour4.FromHex("0B1725");
    private readonly MusicXmlKeyboard keyboard;
    private readonly PianoPedalGuide? guide;
    private readonly Box lever;
    private readonly OsuSpriteText state;
    private readonly OsuSpriteText prompt;
    private readonly Container rail;
    private readonly Segment[] segments;
    private readonly Box edge;
    private bool down;
    private const double horizon = 3000;

    public PianoPedalOverlay(MusicXmlKeyboard keyboard, PianoPedalGuide? guide)
    {
        this.keyboard = keyboard;
        this.guide = guide;
        Name = guide == null ? "Sustain pedal" : "Pedal Guide";
        Height = guide == null ? 30 : 44;
        Depth = -110;
        Masking = true;
        Add(new Box { RelativeSizeAxes = Axes.Both, Colour = bed });
        Add(edge = new Box { RelativeSizeAxes = Axes.X, Height = 2, Colour = muted, Alpha = 0.4f });
        Add(new Box { Anchor = Anchor.CentreLeft, X = 12, Y = 6, Width = 33, Height = 3, Colour = muted });
        Add(lever = new Box
        {
            Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft, X = 13, Y = 2, Width = 29, Height = 5,
            Rotation = -22, Colour = muted
        });
        Add(state = text(Anchor.CentreLeft, 54));
        Add(prompt = text(Anchor.CentreRight, -13));
        Add(rail = new Container { Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft, Height = Height, Masking = true });
        segments = guide == null ? [] : new Segment[7];
        if (guide == null) return;
        rail.Add(new Box { RelativeSizeAxes = Axes.X, Anchor = Anchor.CentreLeft, Height = 2, Colour = muted, Alpha = 0.45f });
        for (int i = 0; i < segments.Length; i++)
            rail.Add(segments[i] = new Segment());
        foreach (float y in new[] { -16f, 16f })
            rail.Add(new Box { X = 24, Y = y, Anchor = Anchor.CentreLeft, Origin = Anchor.Centre, Height = 8, Width = 3, Colour = Colour4.White });
    }

    private static OsuSpriteText text(Anchor anchor, float x) => new()
    {
        Anchor = anchor, Origin = anchor, X = x, Font = OsuFont.GetFont(size: 16, weight: FontWeight.Bold)
    };

    protected override void Update()
    {
        base.Update();
        bool pressed = keyboard.Pedal?.Down == true;
        if (pressed != down)
        {
            down = pressed;
            lever.RotateTo(down ? 0 : -22, 75, Easing.OutQuad);
            edge.Colour = lever.Colour = down ? Gold : muted;
            edge.Alpha = down ? 1 : 0.4f;
        }
        state.Text = down ? "Held" : "Sustain";
        state.Colour = down ? Gold : muted;
        if (guide == null)
        {
            int n = keyboard.SustainedCount;
            prompt.Colour = Gold;
            prompt.Text = n == 0 ? "" : n == 1 ? "1 sustained note" : $"{n} sustained notes";
            return;
        }

        bool narrow = DrawWidth < 480;
        rail.X = 124;
        rail.Width = Math.Max(0, DrawWidth - rail.X - (narrow ? 86 : 155));
        double now = Time.Current;
        float speed = Math.Max(0, rail.Width - 38) / (float)horizon;
        int index = guide.FirstVisible(now);
        int visible = 0;
        for (int i = index; i < guide.Spans.Length && visible < segments.Length; i++)
        {
            var span = guide.Spans[i];
            if (span.Press > now + horizon) break;
            float left = 24 + (float)(span.Press - now) * speed;
            float right = 24 + (float)(span.Release - now) * speed;
            segments[visible++].Place(left, right, span.Press <= now);
        }
        for (int i = visible; i < segments.Length; i++) segments[i].Alpha = 0;

        if (index >= guide.Spans.Length || guide.Spans[index].Press - now > horizon)
        {
            prompt.Text = down ? "Release" : "";
            prompt.Colour = lift;
            return;
        }
        var target = guide.Spans[index];
        bool hold = now >= target.Press;
        double until = (hold ? target.Release : target.Press) - now;
        if (hold != down)
        {
            prompt.Text = hold ? "Press" : "Release";
            prompt.Colour = hold ? Gold : lift;
        }
        else
        {
            string action = hold ? "Release" : "Press";
            prompt.Colour = hold ? lift : Gold;
            prompt.Text = narrow || until < 80 ? action : FormattableString.Invariant($"{action} in {until / 1000:0.0}s");
        }
    }

    private partial class Segment : Container
    {
        private readonly Box bar;
        private readonly Container press;
        private readonly Container release;

        internal Segment()
        {
            RelativeSizeAxes = Axes.Both;
            Add(bar = new Box { Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft, Height = 8, Colour = Gold });
            Add(press = cue(true));
            Add(release = cue(false));
        }

        private static Container cue(bool press) => new CircularContainer
        {
            Anchor = Anchor.CentreLeft, Origin = Anchor.Centre, Size = new Vector2(23), Masking = true,
            Children = new Drawable[]
            {
                new Box { RelativeSizeAxes = Axes.Both, Colour = press ? Gold : lift },
                new SpriteIcon
                {
                    Icon = press ? FontAwesome.Solid.ArrowDown : FontAwesome.Solid.ArrowUp,
                    Anchor = Anchor.Centre, Origin = Anchor.Centre, Size = new Vector2(14), Colour = bed
                }
            }
        };

        internal void Place(float left, float right, bool active)
        {
            Alpha = 1;
            bar.Alpha = active ? 1 : 0.65f;
            bar.X = press.X = left;
            bar.Width = right - left;
            release.X = right;
        }
    }
}
