using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Game.Beatmaps;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets.Mods;
using osu.Game.Utils;

namespace osu.Game.Rulesets.Piano.Skinning;

internal partial class PianoSongDuration : OsuSpriteText
{
    [BackgroundDependencyLoader]
    private void load(IBindable<WorkingBeatmap> beatmap, IBindable<IReadOnlyList<Mod>> mods)
    {
        Font = OsuFont.GetFont(size: 40);
        var duration = beatmap.Value.BeatmapInfo.Length / ModUtils.CalculateRateWithMods(mods.Value);
        int seconds = (int)(Math.Max(0, Math.Round(duration)) / 1000);
        Text = $"{seconds / 60}:{seconds % 60:D2}";
    }
}
