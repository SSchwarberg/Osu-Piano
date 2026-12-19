using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Game.Rulesets.Piano.Skinning;
using osu.Game.Skinning;
using osu.Game.Rulesets.Mania.UI;

namespace osu.Game.Rulesets.Piano;

// Draw behind playable notes using the column's own scrolling speed and direction.
internal partial class PianoBackingLane : CompositeDrawable
{
    private readonly Column column;
    private readonly PianoBackingNote[] notes;
    [Resolved]
    private ISkinSource skin { get; set; } = null!;

    private int first;
    internal bool IsPlaying { get; private set; }

    public PianoBackingLane(Column column, PianoBackingNote[] notes)
    {
        this.column = column;
        this.notes = notes;
        RelativeSizeAxes = Axes.Both;
        Masking = true;
    }

    protected override void Update()
    {
        base.Update();
        double now = Time.Current;
        IsPlaying = false;
        int visible = 0;
        if (PianoProfiles.Current.ShowAutoplayKeys)
        {
            while (first > 0 && notes[first - 1].End > now) first--;
            while (first < notes.Length && notes[first].End <= now) first++;
            for (int i = first; i < notes.Length; i++)
            {
                var note = notes[i];
                IsPlaying |= note.Start <= now;
                float start = ToLocalSpace(column.ScreenSpacePositionAtTime(Math.Max(now, note.Start))).Y;
                if (start < -1 || start > DrawHeight + 1) break;
                float end = ToLocalSpace(column.ScreenSpacePositionAtTime(note.End)).Y;
                if (visible == InternalChildren.Count)
                {
                    var piece = skin.GetDrawableComponent(new PianoSkin.BackingLookup(column.Index));
                    if (piece == null) break;
                    AddInternal(piece);
                }

                var guide = InternalChildren[visible++];
                guide.Y = Math.Min(start, end);
                guide.Height = Math.Max(3, Math.Abs(end - start));
                guide.Alpha = 1;
            }
        }
        for (int i = visible; i < InternalChildren.Count; i++) InternalChildren[i].Alpha = 0;
    }
}
