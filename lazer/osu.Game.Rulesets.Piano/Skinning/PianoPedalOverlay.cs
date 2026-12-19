using System;
using System.Linq;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mania.UI;
using osu.Game.Rulesets.UI.Scrolling;
using osuTK;

namespace osu.Game.Rulesets.Piano.Skinning;

internal partial class PianoPedalOverlay : Container
{
    internal static readonly Colour4 Gold = Colour4.FromHex("FFCF42");
    private static readonly Colour4 lift = Colour4.FromHex("74E6FF");
    private static readonly Colour4 muted = Colour4.FromHex("97B1C6");
    private static readonly Colour4 bed = Colour4.FromHex("0B1725");
    internal bool IsGuide { get; }

    internal PianoPedalOverlay(MusicXmlKeyboard keyboard, PianoBeatmap map, Stage stage, PianoPedalChallenge? challenge)
    {
        IsGuide = challenge != null || map.Profile.Pedal == PianoPedalMode.Guide;
        Name = challenge != null ? "Pedal Challenge" : IsGuide ? "Pedal Guide" : "Sustain pedal";
        Depth = -90; // Keep hand movements and the practice countdown in front.
        Masking = true;
        if (IsGuide)
        {
            RelativeSizeAxes = Axes.Y;
            Anchor = Origin = Anchor.TopCentre;
            Add(new FallingCues(keyboard, map, stage, challenge));
        }
        else
        {
            Height = 30;
            addFreePlayStatus(keyboard);
        }
    }

    private void addFreePlayStatus(MusicXmlKeyboard keyboard)
    {
        Add(new Box { RelativeSizeAxes = Axes.Both, Colour = bed });
        var edge = new Box { RelativeSizeAxes = Axes.X, Height = 2, Colour = muted, Alpha = 0.4f };
        Add(edge);
        Add(new Box { Anchor = Anchor.CentreLeft, X = 12, Y = 6, Width = 33, Height = 3, Colour = muted });
        var lever = new Box
        {
            Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft, X = 13, Y = 2, Width = 29, Height = 5,
            Rotation = -22, Colour = muted
        };
        Add(lever);
        var state = text(Anchor.CentreLeft, 54);
        var count = text(Anchor.CentreRight, -13);
        count.Colour = Gold;
        Add(state);
        Add(count);
        bool down = false;
        OnUpdate += _ =>
        {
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
            int n = keyboard.SustainedCount;
            count.Text = n == 0 ? "" : n == 1 ? "1 sustained note" : $"{n} sustained notes";
        };
    }

    private static OsuSpriteText text(Anchor anchor, float x) => new()
    {
        Anchor = anchor, Origin = anchor, X = x, Font = OsuFont.GetFont(size: 16, weight: FontWeight.Bold)
    };

    private partial class FallingCues : Container
    {
        private readonly Stage stage;
        private readonly MusicXmlKeyboard keyboard;
        private readonly PianoPedalGuide guide;
        private readonly int[][] occupied;
        private readonly Box indicator;
        private readonly Container ribbons;

        internal FallingCues(MusicXmlKeyboard keyboard, PianoBeatmap map, Stage stage, PianoPedalChallenge? challenge)
        {
            this.stage = stage;
            this.keyboard = keyboard;
            guide = challenge?.Guide ?? new PianoPedalGuide(map);
            occupied = new int[guide.Spans.Length][];
            // Reserve the lanes used throughout a gesture so the two labels
            // stay together even when the player moves to another octave.
            var notes = map.HitObjects.OrderBy(n => n.StartTime).ToArray();
            int next = 0;
            var ends = Enumerable.Repeat(double.NegativeInfinity, stage.Columns.Length).ToArray();
            for (int i = 0; i < guide.Spans.Length; i++)
            {
                var span = guide.Spans[i];
                while (next < notes.Length && notes[next].StartTime <= span.Release + 200)
                {
                    var note = notes[next++];
                    ends[note.Column] = Math.Max(ends[note.Column], note is HoldNote h ? h.EndTime : note.StartTime);
                }
                occupied[i] = Enumerable.Range(0, ends.Length).Where(l => ends[l] >= span.Press - 250)
                                        .OrderBy(l => map.Profile.Layout == PianoLayout.Midi ? map.Profile.Keys[l].Pitch : l).ToArray();
            }
            RelativeSizeAxes = Axes.X;
            Masking = true;
            Add(ribbons = new Container { RelativeSizeAxes = Axes.Both });
            Add(indicator = new Box { Name = "Pedal down", RelativeSizeAxes = Axes.X, Height = 4, Colour = Gold });
            if (challenge != null) addChallengeStatus(challenge);
        }

        private void addChallengeStatus(PianoPedalChallenge challenge)
        {
            var status = text(Anchor.Centre, 0);
            var tag = new Container
            {
                Anchor = Anchor.TopRight, Origin = Anchor.TopRight, X = -8, Y = 8,
                Size = new Vector2(188, 26), Masking = true, CornerRadius = 6,
                Children = [new Box { RelativeSizeAxes = Axes.Both, Colour = bed, Alpha = 0.9f }, status]
            };
            Add(tag);
            int previous = -1;
            OnUpdate += _ =>
            {
                if (previous == challenge.Judged) return;
                previous = challenge.Judged;
                string result = previous == 0 ? "Pedal" : challenge.LastPoints switch
                {
                    2 => "Pedal hit",
                    1 => "Lift missed",
                    _ => "Pedal missed"
                };
                status.Text = challenge.Count == 0 ? "No pedal cues" : $"{result}   {challenge.Hits}/{2 * challenge.Count}";
                status.Colour = previous == 0 ? Gold : challenge.LastPoints == 2 ? lift : Colour4.FromHex("FF8AAB");
                tag.FadeIn().Delay(1400).FadeOut(250);
            };
        }

        protected override void Update()
        {
            base.Update();
            var column = stage.Columns[0];
            var area = column.UnderlayElements.ScreenSpaceDrawQuad;
            float top = Parent!.ToLocalSpace(area.TopLeft).Y;
            float bottom = Parent.ToLocalSpace(area.BottomRight).Y;
            Y = Math.Min(top, bottom);
            Height = Math.Abs(bottom - top);
            bool up = stage.ScrollingInfo.Direction.Value == ScrollingDirection.Up;
            indicator.Anchor = indicator.Origin = up ? Anchor.TopLeft : Anchor.BottomLeft;
            indicator.Alpha = keyboard.Pedal?.Down == true ? 1 : 0;

            // Sample the same time-to-screen transform as the notes, including
            // scroll speed changes, direction reversals and practice seeks.
            int visible = 0;
            for (int i = guide.FirstVisible(Time.Current); i < guide.Spans.Length; i++)
            {
                var span = guide.Spans[i];
                float press = ToLocalSpace(column.ScreenSpacePositionAtTime(span.Press)).Y;
                if (up ? press > DrawHeight : press < 0) break;
                float release = ToLocalSpace(column.ScreenSpacePositionAtTime(span.Release)).Y;
                if (visible == ribbons.Count) ribbons.Add(new Ribbon());
                var ribbon = (Ribbon)ribbons[visible++];
                ribbon.Place(press, release, badgeCentre(occupied[i]), up);
            }
            for (int i = visible; i < ribbons.Count; i++) ribbons[i].Alpha = 0;
        }

        private float? badgeCentre(int[] lanes)
        {
            // Prefer a gap close to the notes. Dense chords can occupy the
            // entire field, in which case only the coloured lines are shown.
            if (lanes.Length == 0) return null;
            var first = stage.Columns[lanes[0]].UnderlayElements.ScreenSpaceDrawQuad;
            var last = stage.Columns[lanes[^1]].UnderlayElements.ScreenSpaceDrawQuad;
            float target = (ToLocalSpace(first.TopLeft).X + ToLocalSpace(last.TopRight).X) / 2;
            float left = 0;
            float? best = null;
            float distance = float.PositiveInfinity;
            foreach (int lane in lanes)
            {
                var bounds = stage.Columns[lane].UnderlayElements.ScreenSpaceDrawQuad;
                float a = ToLocalSpace(bounds.TopLeft).X, b = ToLocalSpace(bounds.TopRight).X;
                consider(Math.Min(a, b));
                left = Math.Max(left, Math.Max(a, b));
            }
            consider(DrawWidth);
            return best;

            void consider(float right)
            {
                const float margin = Ribbon.BadgeWidth / 2 + 8;
                if (right - left < margin * 2) return;
                float x = Math.Clamp(target, left + margin, right - margin);
                float delta = Math.Abs(x - target);
                if (delta >= distance) return;
                best = x;
                distance = delta;
            }
        }
    }

    private partial class Ribbon : Container
    {
        internal const float BadgeWidth = 82;
        private readonly Container press = badge(true);
        private readonly Container release = badge(false);
        private readonly Box start = line(Gold);
        private readonly Box end = line(lift);
        private readonly Box duration = new() { Width = 3, Origin = Anchor.TopCentre, Colour = Gold };

        internal Ribbon()
        {
            RelativeSizeAxes = Axes.Both;
            Children = [duration, start, end, press, release];
        }

        private static Box line(Colour4 colour) => new() { RelativeSizeAxes = Axes.X, Height = 2, Colour = colour, Alpha = 0.65f };

        private static Container badge(bool down)
        {
            var colour = down ? Gold : lift;
            var label = text(Anchor.Centre, 10);
            label.Text = down ? "Pedal" : "Lift";
            label.Colour = bed;
            return new Container
            {
                Name = down ? "Pedal" : "Lift", Width = BadgeWidth, Height = 28, Masking = true,
                CornerRadius = 7, BorderThickness = 1.5f, BorderColour = Colour4.White,
                Children = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = colour },
                    new SpriteIcon
                    {
                        Icon = down ? FontAwesome.Solid.ArrowDown : FontAwesome.Solid.ArrowUp,
                        Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft, X = 9, Size = new Vector2(14), Colour = bed
                    },
                    label
                }
            };
        }

        internal void Place(float from, float to, float? centre, bool up)
        {
            Alpha = 1;
            start.Y = from;
            end.Y = to;
            press.Alpha = release.Alpha = centre.HasValue ? 1 : 0;
            duration.Alpha = centre.HasValue ? 0.8f : 0;
            if (!centre.HasValue) return;
            duration.X = press.X = release.X = centre.Value;
            duration.Y = Math.Min(from, to);
            duration.Height = Math.Abs(from - to);
            press.Origin = release.Origin = up ? Anchor.TopCentre : Anchor.BottomCentre;
            press.Y = from;
            release.Y = to;
        }
    }
}
