using System;
using osu.Game.Rulesets.Mods;

namespace osu.Game.Rulesets.Piano;

public abstract class PianoModTraining : Mod
{
    internal const double ScoreFactor = 0.25;
#if PIANO_STANDALONE
    internal const ModType Category = ModType.Fun;
#else
    internal const ModType Category = ModType.Training;
#endif
    public override ModType Type => Category;
    public override bool Ranked => false;
    public override bool ValidForMultiplayer => false;
    public override bool ValidForMultiplayerAsFreeMod => false;
    public override Type[] IncompatibleMods => [typeof(ModAutoplay)];
}
