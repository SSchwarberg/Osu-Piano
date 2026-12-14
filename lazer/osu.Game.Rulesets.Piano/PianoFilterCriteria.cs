using System.Collections.Generic;
using osu.Framework.Bindables;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Filter;
using osu.Game.Rulesets.Mods;
using osu.Game.Screens.Select;
using osu.Game.Screens.Select.Filter;

namespace osu.Game.Rulesets.Piano;

internal sealed class PianoFilterCriteria : IRulesetFilterCriteria
{
    private FilterCriteria.OptionalTextFilter origin;

    public bool Matches(BeatmapInfo beatmapInfo, FilterCriteria criteria)
        => !origin.HasFilter || origin.Matches(beatmapInfo.Ruleset.ShortName == "piano" ? "native" : beatmapInfo.Ruleset.ShortName);

    public bool TryParseCustomKeywordCriteria(string key, Operator op, string value)
        => key == "origin" && FilterQueryParser.TryUpdateCriteriaText(ref origin, op, value);

    public bool FilterMayChangeFromMods(FilterCriteria criteria, ValueChangedEvent<IReadOnlyList<Mod>> mods) =>
        criteria.StarDifficulty.HasFilter || criteria.UserStarDifficulty.HasFilter;
}
