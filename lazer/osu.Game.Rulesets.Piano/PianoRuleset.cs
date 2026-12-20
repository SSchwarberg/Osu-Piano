using System.Collections.Generic;
using System.Linq;
using osu.Framework.Localisation;
using osu.Game.Localisation;
using osu.Framework.Graphics;
using osu.Framework.Input.Bindings;
using osu.Framework.Allocation;
using osu.Game.Beatmaps;
using osu.Game.Configuration;
using osu.Game.Overlays.Settings;
using osu.Game.Rulesets.Configuration;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Edit;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Mania.Configuration;
using osu.Game.Rulesets.Mania.Mods;
using osu.Game.Rulesets.Mania.Scoring;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Piano.Skinning;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.UI;
using osu.Game.Skinning;
using osu.Game.Scoring;
using osu.Game.Screens.Edit.Setup;

namespace osu.Game.Rulesets.Piano;

public sealed class PianoRuleset : Ruleset
{
    static PianoRuleset() => PianoFileDecoder.RegisterPiano();

    public override string ShortName => "piano";
    public override string Description => "osu!piano";
    public override string RulesetAPIVersionSupported => CURRENT_RULESET_API_VERSION;
    public override Drawable CreateIcon() => new PianoIcon();
    // Song select uses gameplay variants for the badge beside each difficulty.
    public override IEnumerable<int> GameplayVariants =>
        new[] { 24, 26, 48, 52 }.Concat(MusicXmlSong.KeyboardSizes).Concat(PianoProfiles.Current.Profiles.Select(p => p.Keys.Length)).Distinct().Order();

    public override LocalisableString VariantDescription => "Keys";

    public override LocalisableString GetVariantName(int variant) => variant is >= 1 and <= 88 ? $"{variant}K" : base.GetVariantName(variant);

    public override int GetVariantForBeatmap(IBeatmapInfo beatmapInfo, IReadOnlyList<Mod>? mods = null) =>
        beatmapInfo.Ruleset.ShortName == ShortName ? (int)beatmapInfo.Difficulty.CircleSize : PianoProfiles.Current.Selected.Keys.Length;

    public override IEnumerable<RulesetBeatmapAttribute> GetBeatmapAttributesForDisplay(IBeatmapInfo beatmapInfo, IReadOnlyCollection<Mod> mods)
    {
        int keys = GetVariantForBeatmap(beatmapInfo);
        yield return new RulesetBeatmapAttribute(SongSelectStrings.KeyCount, "KC", keys, keys, 88);
        foreach (var attribute in base.GetBeatmapAttributesForDisplay(beatmapInfo, mods))
        {
            if (attribute.Acronym != "CS")
                yield return attribute;
        }
    }

#if !PIANO_STANDALONE
    public override IReadOnlyList<Mod> EditorConversionMods => [new PianoEditorLayout()];

    public override HitObjectComposer CreateHitObjectComposer() => new PianoComposer(this);

#else
    public override HitObjectComposer CreateHitObjectComposer() => new StandalonePianoComposer(this);
#endif

    public override IEnumerable<KeyBinding> GetDefaultKeyBindings(int variant = 0) =>
        variant == EDITOR_VARIANT ? new ManiaRuleset().GetDefaultKeyBindings(variant) : base.GetDefaultKeyBindings(variant);

    public override IEnumerable<Drawable> CreateEditorSetupSections() =>
#if PIANO_STANDALONE
        [new MetadataSection(), new StandalonePianoSaveSection(), new StandalonePianoDifficultySection(), new ResourcesSection(), new DesignSection()];
#else
        [new MetadataSection(), new PianoDifficultySection(), new ResourcesSection(), new DesignSection()];
#endif

    public override RulesetSettingsSubsection CreateSettings() => new PianoSection(this);

    private partial class PianoSection(Ruleset ruleset) : RulesetSettingsSubsection(ruleset)
    {
        public override IEnumerable<osu.Framework.Localisation.LocalisableString> FilterTerms =>
            ["Songs", "Sound", "Online & updates", "Check for updates", "Discord", "Privacy", "Enable online features", "Share leaderboard replays", "Allow live spectating", "Piano strike volume", "Browse piano songs",
             "Song packs", "Import song folder", "bmson", "MusicXML", "Pro Keys", "Keyboard profiles", "Key bindings"];

        [BackgroundDependencyLoader]
        private void load() => Add(new PianoSettingsAccordion());
    }
#if !PIANO_STANDALONE
    public override SettingsSubsection CreateKeyBindingSettings() => new PianoSettings();
#endif
    public override osu.Game.Rulesets.Filter.IRulesetFilterCriteria CreateRulesetFilterCriteria() => new PianoFilterCriteria();
    public override IRulesetConfigManager CreateConfig(SettingsStore? settings) => new ManiaRulesetConfigManager(settings, RulesetInfo);
    public override IBeatmapConverter CreateBeatmapConverter(IBeatmap beatmap) => new PianoConverter(beatmap, this, PianoProfiles.Current);
    public override DrawableRuleset CreateDrawableRulesetWith(IBeatmap beatmap, IReadOnlyList<Mod>? mods = null) => new DrawablePianoRuleset(this, beatmap, mods);
    public override ISkin? CreateSkinTransformer(ISkin skin, IBeatmap beatmap) => beatmap is PianoBeatmap piano ? new PianoSkin(skin, piano) : null;
    public override DifficultyCalculator CreateDifficultyCalculator(IWorkingBeatmap beatmap) => new PianoDifficultyCalculator(RulesetInfo, beatmap);
    public override ScoreMultiplierCalculator CreateScoreMultiplierCalculator(ScoreMultiplierContext context) => new PianoScoreMultiplierCalculator(context);
    public override ScoreProcessor CreateScoreProcessor() => new PianoScoreProcessor(this);
    public override HealthProcessor CreateHealthProcessor(double drainStartTime) => new ManiaHealthProcessor(drainStartTime);
    public override IEnumerable<HitResult> GetValidHitResults() => new ManiaRuleset().GetValidHitResults();
    public override IEnumerable<Mod> GetModsFor(ModType type) => type switch
    {
        ModType.System => [new PianoReplayLayout(), new PianoLegacyHandMovement()],
        ModType.Automation => [new PianoModAutoplay()],
        ModType.DifficultyReduction => [new ManiaModEasy(), new ManiaModNoFail(), new ManiaModHalfTime(), new ManiaModNoRelease()],
        ModType.DifficultyIncrease => [new ManiaModHardRock(), new MultiMod(new ManiaModSuddenDeath(), new ManiaModPerfect()),
            new ManiaModDoubleTime(), new MultiMod(new ManiaModFadeIn(), new ManiaModHidden()), new PianoModPedalChallenge()],
        PianoModTraining.Category => [new PianoModStopMotion(), new PianoModAutoplayLeft(), new PianoModAutoplayRight(),
                                      new PianoModHandPositionPreview(), new PianoModRewind()],
        _ => []
    };
}
