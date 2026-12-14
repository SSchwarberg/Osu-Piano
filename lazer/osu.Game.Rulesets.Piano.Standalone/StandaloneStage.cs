using System.Linq;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Game.Rulesets.Mania.UI;

namespace osu.Game.Rulesets.Piano;

internal static class StandaloneStage
{
    internal static void Apply(Stage stage)
    {
        foreach (var column in stage.Columns)
        {
            // The note container fills the area between the entrance and the judgement line.
            ((Container)column.HitObjectContainer.Parent!).Masking = true;
        }

        if (stage.Definition is not MidiKeyboardLayout keyboard) return;

        // Keep the stock flow for stage measurement and bar lines. Its slots all
        // measure Width / key count. The actual keys share one layer for sharp overlap.
        var flow = stage.Columns[0].FindClosestParent<ColumnFlow<Column>>()!;
        var stageContents = (Container)flow.Parent!;
        var layer = new Container { RelativeSizeAxes = Axes.Y, Width = keyboard.Width, Masking = true };
        foreach (var overlay in stageContents.Children.SkipWhile(child => child != flow).Skip(1).ToArray())
            stageContents.ChangeChildDepth(overlay, layer.Depth - 1);
        stageContents.Add(layer);

        foreach (var column in stage.Columns)
        {
            var bounds = keyboard.GetColumn(column.Index);
            ((Container<Column>)column.Parent!).Remove(column, false);
            column.RelativeSizeAxes = Axes.Y;
            column.X = bounds.X;
            column.Width = bounds.Width;
            column.Depth = bounds.Depth;
            layer.Add(column);
        }
    }
}
