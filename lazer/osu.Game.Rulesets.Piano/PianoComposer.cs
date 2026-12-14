#if !PIANO_STANDALONE
using System;
using System.Collections.Generic;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Mania.Beatmaps;
using osu.Game.Rulesets.Mania.Edit;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.UI;
using osuTK;

namespace osu.Game.Rulesets.Piano;

internal sealed class PianoEditorLayout : Mod, IApplicableToBeatmapConverter
{
    public override string Name => "Piano editor layout";
    public override string Acronym => "PEL";
    public override LocalisableString Description => "Preserve chart lanes and hitsounds while editing.";
    public override ModType Type => ModType.System;
    public override bool UserPlayable => false;

    public void ApplyToBeatmapConverter(IBeatmapConverter converter) => ((PianoConverter)converter).ForEditor = true;
}

internal partial class PianoComposer(PianoRuleset ruleset) : ManiaHitObjectComposer(ruleset)
{
    protected override DrawableManiaEditorRuleset CreateEditorRuleset(Ruleset ruleset, IBeatmap beatmap, IReadOnlyList<Mod> mods) =>
        new PianoEditorRuleset(ruleset, (PianoBeatmap)beatmap, mods);

    private partial class PianoEditorRuleset(Ruleset ruleset, PianoBeatmap chart, IReadOnlyList<Mod> mods)
        : DrawableManiaEditorRuleset(ruleset, chart, mods)
    {
        protected override Playfield CreatePlayfield() => new PianoEditorPlayfield(chart)
        {
            Anchor = Anchor.Centre,
            Origin = Anchor.Centre,
            Size = Vector2.One
        };
    }

    private partial class PianoEditorPlayfield : ManiaEditorPlayfield
    {
        public PianoEditorPlayfield(PianoBeatmap chart)
            : base([new EditorStageLayout(chart.TotalColumns)])
        {
            if (chart.CreateKeyboard(() => null) is { } keyboard)
                AddInternal(keyboard);
        }

        protected override void Update()
        {
            base.Update();
            var stage = Stages[0];
            if (stage.DrawWidth > 0)
                stage.Scale = new Vector2(Math.Min(1, DrawWidth / stage.DrawWidth), 1);
        }
    }

    // Give each semitone its own mouse target, including sharps between adjacent white keys.
    private sealed class EditorStageLayout(int columns) : StageDefinition(columns), IStageColumnLayout
    {
        private readonly float laneWidth = Math.Min(64, 720f / columns);
        public float Width => Columns * laneWidth;
        public (float X, float Width, float Depth) GetColumn(int index) => (index * laneWidth, laneWidth, 0);
    }
}
#endif
