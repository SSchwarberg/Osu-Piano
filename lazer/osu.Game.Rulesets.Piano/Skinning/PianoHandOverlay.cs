using System;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mania.UI;
using osu.Game.Rulesets.Objects.Drawables;
using osu.Game.Rulesets.UI;
using osu.Game.Rulesets.UI.Scrolling;
using osuTK;

namespace osu.Game.Rulesets.Piano.Skinning;

internal partial class PianoHandOverlay : CompositeDrawable
{
    private readonly PianoHandGuide guide;
    private readonly PianoBeatmap map;
    private readonly PianoAdaptivePlayback? adaptive;
    private readonly OsuSpriteText? countdown;
    private readonly Column[] columns;
    // A badge belongs to the same finger for the entire song, even across keys.
    private readonly Marker[] markers = Enumerable.Range(0, 10).Select(i => new Marker(i < 5, i % 5 + 1)).ToArray();
    private readonly ShiftCue[] shifts = [new ShiftCue(true), new ShiftCue(false)];
    internal (float Left, float Right) VisibleArea { private get; set; }
    private double lastTime = double.NegativeInfinity;
    private bool lastUp;
    private static readonly Colour4[] colours =
    [
        Colour4.FromHex("71DEFF"), Colour4.FromHex("FFD166"), Colour4.FromHex("C3A2FF"),
        Colour4.FromHex("6DE8AC"), Colour4.FromHex("FF91AF")
    ];

    internal static Colour4 SlotColour(int slot) => colours[slot - 1];
    // Mania pools its drawables. Refresh on reuse and when the guide is disabled.
    internal static void BindNoteColour(Drawable piece, DrawableRuleset? ruleset, DrawableHitObject? drawable, Action<int> apply)
    {
        if (ruleset is not DrawablePianoRuleset { HandGuide: { } guide } || drawable == null) return;
        ManiaHitObject? previous = null;
        piece.OnUpdate += _ =>
        {
            var note = guide.Enabled ? drawable.HitObject as ManiaHitObject : null;
            if (ReferenceEquals(previous, note)) return;
            previous = note;
            apply(note == null ? 0 : guide.NoteSlot(note.Column, note.StartTime, note is TailNote));
        };
    }

    private static string caption(bool left, int slot)
    {
        string hand = left ? "L" : "R";
        return slot > 0 ? hand + slot : hand;
    }

    private readonly IBindable<ScrollingDirection> direction = new Bindable<ScrollingDirection>();
    private bool up;

    internal PianoHandOverlay(PianoHandGuide guide, PianoBeatmap map, Stage stage, PianoAdaptivePlayback? adaptive)
    {
        this.guide = guide;
        this.map = map;
        columns = stage.Columns;
        RelativeSizeAxes = Axes.Both;
        Depth = -100;
        AddRangeInternal(markers);
        AddRangeInternal(shifts);
        this.adaptive = adaptive;
        if (adaptive != null)
        {
            AddInternal(countdown = new OsuSpriteText
            {
                Anchor = Anchor.Centre, Origin = Anchor.Centre, Alpha = 0,
                Font = OsuFont.GetFont(size: 56, weight: FontWeight.Bold),
                Colour = Colour4.FromHex("80EEFF"), Shadow = true
            });
        }
    }

    [BackgroundDependencyLoader]
    private void load(IScrollingInfo scrolling)
    {
        direction.BindTo(scrolling.Direction);
        direction.BindValueChanged(e => up = e.NewValue == ScrollingDirection.Up, true);
    }

    protected override void Update()
    {
        base.Update();
        if (countdown != null && adaptive != null)
        {
            countdown.Alpha = guide.Enabled && adaptive.Pending ? 1 : 0;
            countdown.Text = adaptive.Countdown switch { 2 => "2", 1 => "1", _ => "Rewind" };
        }
        double time = Time.Current;
        guide.UpdateMarks(time);
        bool snap = time < lastTime || time - lastTime > 200 || lastUp != up;
        lastTime = time;
        lastUp = up;

        int visible = 0;
        for (int lane = 0; lane < columns.Length; lane++)
        {
            var mark = guide.Marks[lane];
            if (mark.Slot == 0) continue;
            int index = (guide.Left[lane] ? 0 : 5) + mark.Slot - 1;
            visible |= 1 << index;
            var bounds = columns[lane].UnderlayElements.ScreenSpaceDrawQuad;
            var a = ToLocalSpace(up ? bounds.TopLeft : bounds.BottomLeft);
            var b = ToLocalSpace(up ? bounds.TopRight : bounds.BottomRight);
            float width = Math.Abs(b.X - a.X);
            bool sharp = map.Profile.Layout == PianoLayout.Midi && MidiKeyboardLayout.IsSharp(map.Profile.Keys[lane].Pitch);
            // Only the moving finger changes rows. Its neighbours stay put.
            float keyWidth = sharp ? width / MidiKeyboardLayout.SharpWidthRatio : width;
            bool stagger = sharp && keyWidth / 2 < 43;
            float offset = map.Profile.Layout switch
            {
                PianoLayout.Midi => stagger ? 38 : 13,
                PianoLayout.Rectangles => 14,
                _ => -16
            };
            var target = new Vector2((a.X + b.X) / 2, a.Y + (up ? -offset : offset));
            markers[index].Place(lane, stagger, target, time, snap, mark.Arrival);
            markers[index].Set(mark.Light, guide.ShowNumbers, keyWidth);
        }
        for (int i = 0; i < markers.Length; i++)
            if ((visible & (1 << i)) == 0) markers[i].Alpha = 0;

        for (int i = 0; i < shifts.Length; i++)
        {
            var shift = shifts[i];
            if (guide.Movements[i] is not { } movement)
            {
                shift.Alpha = 0;
                continue;
            }

            // Follow the leading note beside its column, staying in the reading
            // area while it is off-screen or close to the strike line.
            var column = columns[movement.Lane];
            var bounds = column.UnderlayElements.ScreenSpaceDrawQuad;
            var a = ToLocalSpace(bounds.TopLeft);
            var b = ToLocalSpace(bounds.BottomRight);
            float y = ToLocalSpace(column.ScreenSpacePositionAtTime(movement.Arrival)).Y;
            // Put the badge alongside the body, clear of the previous note's tail.
            y += (up ? 1 : -1) * (shift.Height / 2 + 8);
            float inset = Math.Abs(b.Y - a.Y) * 0.21f;
            y = Math.Clamp(y, Math.Min(a.Y, b.Y) + inset, Math.Max(a.Y, b.Y) - inset);
            shift.Set(movement, time);
            float x = ShiftX(VisibleArea, Math.Min(a.X, b.X), Math.Max(a.X, b.X), shift.Width, movement.Direction);
            if (i == 1 && shifts[0].Alpha > 0 && Math.Abs(x - shifts[0].X) < (shift.Width + shifts[0].Width) / 2 + 6 && Math.Abs(y - shifts[0].Y) < shift.Height + 6)
                y = shifts[0].Y + (up ? -1 : 1) * (shift.Height + 8);
            shift.Position = new Vector2(x, y);
        }
    }

    internal static float ShiftX((float Left, float Right) area, float noteLeft, float noteRight, float width, int direction)
    {
        // Keep the entire badge and glow inside the moving sidebar edges.
        // Switch sides of the note before clamping so the badge doesn't cover it.
        float margin = width / 2 + 12;
        float min = area.Left + margin, max = area.Right - margin;
        if (min >= max) return (area.Left + area.Right) / 2;
        float left = noteLeft - width / 2 - 8;
        float right = noteRight + width / 2 + 8;
        if (direction > 0 && left >= min) return left;
        if (direction < 0 && right <= max) return right;
        return Math.Clamp(direction > 0 ? right : left, min, max);
    }

    internal sealed partial class Marker : Container
    {
        private readonly Box dim;
        private readonly OsuSpriteText label;
        private readonly Colour4 colour;
        private readonly string numbered;
        private readonly string hand;
        private int lane = -1;
        private bool staggered;
        private double start;
        private Vector2 from;

        public Marker(bool left, int slot)
        {
            numbered = caption(left, slot);
            hand = caption(left, 0);
            Name = numbered;
            colour = SlotColour(slot);
            Origin = Anchor.Centre;
            Alpha = 0;
            Masking = true;
            CornerRadius = 5;
            BorderColour = Colour4.White;
            Children = new Drawable[]
            {
                new Box { RelativeSizeAxes = Axes.Both, Colour = colour },
                dim = new Box { RelativeSizeAxes = Axes.Both, Colour = Colour4.Black },
                label = new OsuSpriteText
                {
                    Anchor = Anchor.Centre, Origin = Anchor.Centre, Colour = Colour4.FromHex("071521"),
                    Font = OsuFont.GetFont(size: 16, weight: FontWeight.Bold)
                }
            };
        }

        public void Place(int next, bool stagger, Vector2 target, double time, bool snap, double arrival = double.PositiveInfinity)
        {
            const double duration = PianoHandGuide.SlideDuration;
            if (snap || Alpha == 0)
                start = double.NegativeInfinity;
            else if (lane != next || staggered != stagger)
            {
                // Catch up if the first frame of the slide is late. At the
                // strike line the song clock can stop, even on this first frame.
                from = Position;
                start = Math.Min(time, arrival - duration);
            }
            lane = next;
            staggered = stagger;
            Alpha = 1;
            float t = (float)Math.Clamp((time - start) / duration, 0, 1);
            Position = t >= 1 ? target : Vector2.Lerp(from, target, 1 - (1 - t) * (1 - t) * (1 - t));
        }

        public void Set(float light, bool showNumbers, float width)
        {
            Width = Math.Clamp(width - 1, 11, 42);
            Height = 23;
            label.Text = showNumbers ? numbered : hand;
            label.Scale = new Vector2(Math.Min(1, (Width - 3) / 18));
            BorderThickness = Math.Min(Width / 8, 2.5f * light);
            dim.Alpha = 0.4f * (1 - light);
            EdgeEffect = new EdgeEffectParameters
            {
                Type = EdgeEffectType.Glow, Radius = 9, Hollow = true, Colour = colour.Opacity(0.85f * light)
            };
        }
    }

    internal sealed partial class ShiftCue : Container
    {
        private readonly SpriteIcon chevrons;
        private readonly Container hand;
        private readonly OsuSpriteText distance;
        private int shift;

        public ShiftCue(bool left)
        {
            Name = left ? "Left hand shift" : "Right hand shift";
            Height = 38;
            Origin = Anchor.Centre;
            Alpha = 0;
            Masking = true;
            CornerRadius = 10;
            BorderThickness = 2;
            var accent = Colour4.FromHex(left ? "54E5FF" : "FFB562");
            BorderColour = accent;
            var ink = Colour4.FromHex("081422");
            EdgeEffect = new EdgeEffectParameters
            {
                Type = EdgeEffectType.Glow, Colour = accent.Opacity(0.75f), Radius = 12, Hollow = true
            };
            Children = new Drawable[]
            {
                new Box { RelativeSizeAxes = Axes.Both, Colour = ink },
                hand = new Container
                {
                    Anchor = Anchor.Centre, Origin = Anchor.Centre, Size = new Vector2(28), Masking = true, CornerRadius = 6,
                    Children = new Drawable[]
                    {
                        new Box { RelativeSizeAxes = Axes.Both, Colour = accent },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.Centre, Origin = Anchor.Centre, Text = left ? "L" : "R",
                            Font = OsuFont.GetFont(size: 23, weight: FontWeight.Bold), Colour = ink
                        }
                    }
                },
                distance = new OsuSpriteText { Anchor = Anchor.Centre, Origin = Anchor.Centre, Font = OsuFont.GetFont(size: 23, weight: FontWeight.Bold) },
                chevrons = new SpriteIcon { Anchor = Anchor.Centre, Origin = Anchor.Centre, Size = new Vector2(21), Colour = accent }
            };
        }

        public void Set(PianoHandGuide.Movement movement, double time)
        {
            int sign = movement.Direction;
            if (movement.Shift != shift)
            {
                shift = movement.Shift;
                int steps = Math.Abs(shift);
                Width = steps >= 10 ? 106 : 94;
                hand.X = sign * (19 - Width / 2);
                distance.Text = steps.ToString();
                distance.X = sign * 30;
                chevrons.Icon = sign > 0 ? FontAwesome.Solid.AngleDoubleRight : FontAwesome.Solid.AngleDoubleLeft;
            }
            chevrons.X = sign * (50 - Width / 2 + 2 * (float)Math.Sin((time - movement.Start) * Math.PI / 240));
            Alpha = (float)Math.Clamp((movement.Arrival - time) / 100, 0, 1);
        }
    }
}
