using System;
using System.IO;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Logging;
using osu.Game.Graphics;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.UserInterface;
using osu.Game.Graphics.UserInterfaceV2;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoOnlineSettings : FillFlowContainer
{
    private readonly OsuTextFlowContainer versionStatus = new(t => t.Font = OsuFont.GetFont(size: 15))
    {
        RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Colour = new Color4(210, 204, 216, 255)
    };

    [Resolved]
    private OsuGame game { get; set; } = null!;

    [BackgroundDependencyLoader]
    private void load()
    {
        RelativeSizeAxes = Axes.X;
        AutoSizeAxes = Axes.Y;
        Direction = FillDirection.Vertical;
        Spacing = new Vector2(0, 6);
        var offline = new BindableBool(PianoProfiles.Current.OfflineMode);
        offline.BindValueChanged(change =>
        {
            try { PianoProfiles.Save(PianoProfiles.Current with { OfflineMode = change.NewValue }); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Logger.Error(error, "Could not save offline mode.");
                if (offline.Value != PianoProfiles.Current.OfflineMode) offline.Value = PianoProfiles.Current.OfflineMode;
            }
        });
        check.Action = () => _ = checkForUpdates();
        release.Action = () => game.OpenUrlExternally(releaseUrl);
        versionStatus.Text = $"Installed version: {PianoUpdater.Installed}";
        Children = [
            option("Offline mode (disable score uploads)", offline),
            new GridContainer
            {
                RelativeSizeAxes = Axes.X, Height = 32,
                Content = new Drawable[][]
                {
                    [
                        new Container { RelativeSizeAxes = Axes.Both, Padding = new MarginPadding { Right = 3 }, Child = check },
                        new Container { RelativeSizeAxes = Axes.Both, Padding = new MarginPadding { Left = 3 }, Child = release }
                    ]
                }
            },
            versionStatus
        ];
    }

    private static Container option(string text, BindableBool value) => new()
    {
        RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Masking = true, CornerRadius = 5,
        Children = [
            new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(40, 37, 48, 255) },
            new OsuCheckbox
            {
                LabelText = text, Current = value,
                Padding = new MarginPadding { Horizontal = 12, Vertical = 8 }
            }
        ]
    };

    private readonly RoundedButton check = new()
    {
        RelativeSizeAxes = Axes.Both, Size = Vector2.One, Text = "Check for updates",
        BackgroundColour = new Color4(79, 65, 99, 255)
    };
    private readonly RoundedButton release = new()
    {
        RelativeSizeAxes = Axes.Both, Size = Vector2.One, Text = "View release",
        BackgroundColour = new Color4(60, 55, 70, 255), TooltipText = "Open the latest stable release on GitHub"
    };
    private string releaseUrl = $"{PianoUpdater.Releases}/latest";

    private async Task checkForUpdates()
    {
        if (!check.Enabled.Value) return;
        check.Enabled.Value = false;
        versionStatus.Text = "Checking for updates…";
        PianoUpdater.Release? latest = null;
        string message;
        try
        {
            latest = await PianoUpdater.Check().ConfigureAwait(false);
            message = latest switch
            {
                null => "No stable release found.",
                { IsNewer: true } => $"{latest.Tag} available. Select View release to open GitHub.",
                _ => "No newer stable release."
            };
        }
        catch (Exception error)
        {
            Logger.Error(error, "Could not check for Piano updates.");
            message = "Could not check for updates. Try again or visit GitHub.";
        }

        Schedule(() =>
        {
            releaseUrl = latest?.Url ?? $"{PianoUpdater.Releases}/latest";
            release.TooltipText = latest == null ? "Open the latest stable release on GitHub" : $"Open {latest.Tag} on GitHub";
            versionStatus.Text = $"Piano {PianoUpdater.Installed} · {message}";
            check.Enabled.Value = true;
        });
    }
}
