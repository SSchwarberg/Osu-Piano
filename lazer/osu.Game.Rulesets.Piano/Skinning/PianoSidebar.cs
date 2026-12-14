using System;
using System.Diagnostics;
using System.IO;
using osu.Framework.Logging;

namespace osu.Game.Rulesets.Piano.Skinning;

// The HUD and scrolling stage have different clocks. Sample the same real-time transition
// so their edges stay together during pauses, rate changes and rapid toggle reversals.
internal sealed class PianoSidebar
{
    internal static readonly PianoSidebar Left = new(true);
    internal static readonly PianoSidebar Right = new(false);
    internal const float TabWidth = 24;
    internal const float Width = 320f * 768 / 1080;
    internal static float HorizontalScale(float width) => Math.Clamp(width / (768f * 16 / 9), 0.01f, 1f);

    private readonly bool left;
    private float from;
    private long started;
    internal bool Collapsed { get; private set; }

    private PianoSidebar(bool left)
    {
        this.left = left;
        Collapsed = left ? PianoProfiles.Current.LeftSidebarCollapsed : PianoProfiles.Current.RightSidebarCollapsed;
        from = Collapsed ? 1 : 0;
    }

    internal float Hidden
    {
        get
        {
            float target = Collapsed ? 1 : 0;
            float t = Math.Min(1, (float)(Stopwatch.GetElapsedTime(started).TotalMilliseconds / 220));
            return target + (from - target) * (1 - t) * (1 - t);
        }
    }

    internal void Toggle()
    {
        from = Hidden;
        started = Stopwatch.GetTimestamp();
        Collapsed = !Collapsed;
        try
        {
            var library = PianoProfiles.Current;
            PianoProfiles.Save(left ? library with { LeftSidebarCollapsed = Collapsed } : library with { RightSidebarCollapsed = Collapsed });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Logger.Error(error, "Could not save piano sidebar visibility.");
        }
    }
}
