using System;
using System.IO;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Logging;
using osu.Framework.Platform;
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
    private void load(Storage storage)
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
        path = storage.GetFullPath(Path.Combine("rulesets", PianoUpdater.Filename));
        beta = new BindableBool(PianoProfiles.Current.BetaUpdates);
        beta.BindValueChanged(change =>
        {
            try { PianoProfiles.Save(PianoProfiles.Current with { BetaUpdates = change.NewValue }); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Logger.Error(error, "Could not save Piano update channel.");
                beta.Value = PianoProfiles.Current.BetaUpdates;
            }
            candidate = null;
            resetAction();
        });

        update.Action = () => _ = act();
        resetAction();
        Children = [
            option("Offline mode (disable score uploads)", offline),
            option("Include Piano beta releases", beta),
            new GridContainer
            {
                RelativeSizeAxes = Axes.X, Height = 32,
                Content = new Drawable[][]
                {
                    [
                        new Container { RelativeSizeAxes = Axes.Both, Padding = new MarginPadding { Right = 3 }, Child = update },
                        new Container
                        {
                            RelativeSizeAxes = Axes.Both, Padding = new MarginPadding { Left = 3 },
                            Child = new RoundedButton
                            {
                                RelativeSizeAxes = Axes.Both, Text = "View releases",
                                BackgroundColour = new Color4(60, 55, 70, 255),
                                Action = () => game.OpenUrlExternally(new Uri(PianoOnline.Client.BaseAddress!, "../releases").AbsoluteUri)
                            }
                        }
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

    private readonly RoundedButton update = new()
    {
        RelativeSizeAxes = Axes.Both, BackgroundColour = new Color4(79, 65, 99, 255)
    };
    private BindableBool beta = null!;
    private string path = "";
    private string? candidate;
    private bool busy;

    private void resetAction(string? message = null)
    {
        bool ready = PianoUpdater.Ready != null;
        bool installed = PianoUpdater.IsInstalledAt(path);
        update.Enabled.Value = !ready && !busy && installed;
        update.Text = ready ? "Update ready" : candidate != null ? "Download update" : "Check for updates";
        update.TooltipText = ready ? "Restart osu! to use the update" : candidate != null
            ? $"Download {candidate} and replace the Piano DLL" : "Check for a Piano update";
        versionStatus.Text = message ?? (ready ? $"{PianoUpdater.Ready} is ready. Restart osu! to use it."
            : installed ? $"Piano {PianoUpdater.Installed} · {(beta.Value ? "Beta" : "Stable")} channel"
            : "In-game updates require the standalone Piano DLL in your osu! rulesets folder.");
    }

    private async Task act()
    {
        if (busy) return;
        busy = true;
        bool includeBeta = beta.Value;
        beta.Disabled = true;
        update.Enabled.Value = false;
        string? next = null;
        string? message = null;
        try
        {
            if (candidate == null)
            {
                versionStatus.Text = "Checking Piano releases…";
                next = await PianoUpdater.Check(includeBeta).ConfigureAwait(false);
                message = next == null ? $"Piano {PianoUpdater.Installed} · No newer release on this channel."
                    : $"{next} available. Select Download update to replace the Piano DLL for your next restart.";
            }
            else
            {
                versionStatus.Text = $"Downloading and verifying {candidate}…";
                await PianoUpdater.Install(path, candidate, includeBeta).ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            message = $"Piano update: {e.Message}";
        }
        Schedule(() =>
        {
            candidate = next;
            busy = false;
            beta.Disabled = false;
            resetAction(message);
        });
    }
}
