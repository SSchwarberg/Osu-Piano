using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Graphics.Textures;
using osu.Game.Audio;
using osu.Game.Skinning;

namespace osu.Game.Rulesets.Piano.Skinning;

// lazer queries saved user layouts before ruleset defaults. Provide the empty
// global layer at that same priority; the piano-specific layer owns the HUD.
internal sealed class PianoGlobalHudLayout : Skin
{
    public PianoGlobalHudLayout()
        : base(new SkinInfo("osu!piano"), null)
    {
        var global = new SkinLayoutInfo();
        global.Update(null, []);
        LayoutInfos.Add(GlobalSkinnableContainers.MainHUDComponents, global);
    }

    public override ISample? GetSample(ISampleInfo sampleInfo) => null;
    public override Texture? GetTexture(string name, WrapMode wrapModeS, WrapMode wrapModeT) => null;
    public override IBindable<TValue>? GetConfig<TLookup, TValue>(TLookup lookup) where TValue : default => null;
}
