using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Textures;
using osu.Framework.IO.Stores;
using osu.Game.Overlays;
using osu.Game.Users;

namespace osu.Game.Rulesets.Piano;

internal sealed record PianoMedal(string Id, string Name, string Description)
{
    public static readonly PianoMedal[] All =
    [
        new("first-notes", "First Notes", "Finish your first osu!Piano difficulty."),
        new("first-a", "A Major", "Earn your first A grade in osu!Piano."),
        new("first-s", "S Class", "Earn your first S grade in osu!Piano."),
        new("encore", "Finish 10 osu!piano songs.", "Complete 10 different beatmap difficulties."),
        new("songs-50", "Finish 50 osu!piano songs.", "Complete 50 different beatmap difficulties."),
        new("songs-100", "Finish 100 osu!piano songs.", "Complete 100 different beatmap difficulties."),
        new("songs-250", "Finish 250 osu!piano songs.", "Complete 250 different beatmap difficulties."),
        new("songs-500", "Finish 500 osu!piano songs.", "Complete 500 different beatmap difficulties."),
        new("songs-1000", "Finish 1000 osu!piano songs.", "Complete 1000 different beatmap difficulties."),
        new("on-the-board", "On the Board", "Earn at least 1 pp on a single osu!Piano play."),
        new("perfect-pitch", "Perfect Pitch", "Earn SS on a ranked osu!Piano difficulty.")
    ];

    public Medal ToMedal() => new() { InternalName = "piano-" + Id, Name = Name, Description = Description };
}

// DrawableMedal asks for Medal.ImageUrl. Resolve exactly our medal image keys from the DLL.
internal sealed class PianoMedalResources : IResourceStore<byte[]>
{
    private readonly IResourceStore<byte[]> resources = new PianoRuleset().CreateResourceStore();
    private readonly Dictionary<string, string> paths = PianoMedal.All.ToDictionary(m => m.ToMedal().ImageUrl, m => $"Medals/{m.Id}.png");
    public byte[] Get(string name) => paths.TryGetValue(name, out var path) ? resources.Get(path) : null!;
    public Task<byte[]> GetAsync(string name, CancellationToken cancellationToken = default) => Task.FromResult(Get(name));
    public Stream? GetStream(string name) => paths.TryGetValue(name, out var path) ? resources.GetStream(path) : null;
    public IEnumerable<string> GetAvailableResources() => paths.Keys;
    public void Dispose() => resources.Dispose();
}

internal partial class PianoMedalAnimation(PianoMedal medal, LargeTextureStore textures, Action displayed)
    : MedalAnimation(medal.ToMedal())
{
    protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
    {
        var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));
        dependencies.CacheAs(textures);
        return dependencies;
    }

    protected override void LoadComplete()
    {
        base.LoadComplete();
        displayed();
    }

    // Use the host's queue so its input handling, gameplay timing, effects and sample are shared.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "queuedMedals")]
    private static extern ref Queue<MedalAnimation> queue(MedalOverlay overlay);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "showNextMedal")]
    private static extern void showNext(MedalOverlay overlay);

    public void Enqueue(MedalOverlay overlay)
    {
        queue(overlay).Enqueue(this);
        showNext(overlay);
    }
}
