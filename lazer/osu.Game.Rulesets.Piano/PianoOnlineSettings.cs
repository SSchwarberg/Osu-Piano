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
using osu.Game.Online.API;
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

    private const string privacyUrl = "https://osu-piano.org/privacy";
    private readonly BindableBool online = new();
    private readonly BindableBool live = new();
    private readonly BindableBool replays = new();
    private readonly OsuTextFlowContainer notice = new(t => t.Font = OsuFont.GetFont(size: 15))
    {
        RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y
    };
    private readonly RoundedButton confirm = actionButton("Enable online features");
    private readonly RoundedButton cancel = actionButton("Cancel");
    private readonly RoundedButton privacy = actionButton("Privacy policy");
    private readonly RoundedButton manage = actionButton("Manage my data");
    private readonly RoundedButton discord = actionButton("Join the osu!piano Discord");
    private bool syncing;
    private int confirming;

    private static RoundedButton actionButton(string text) => new()
    {
        RelativeSizeAxes = Axes.X, Height = 32, Text = text, BackgroundColour = new Color4(65, 57, 82, 255)
    };

    [Resolved] private IAPIProvider api { get; set; } = null!;

    private void refresh()
    {
        syncing = true;
        var grant = PianoPrivacy.Current;
        confirming = 0;
        confirm.Hide();
        cancel.Hide();
        online.Disabled = live.Disabled = replays.Disabled = false;
        online.Value = grant != null;
        live.Value = grant?.Live == true;
        replays.Value = grant?.Replays == true;
        online.Disabled = !api.IsLoggedIn || api.LocalUser.Value.Id <= 1;
        live.Disabled = replays.Disabled = grant == null;
        notice.Text = online.Disabled ? "Sign in to osu! to enable sharing. Local play, song downloads and manual update checks remain available."
            : grant == null ? "Your scores stay on this device. Enable online features to join public rankings."
            : $"Public scores, including training plays, enabled for {api.LocalUser.Value.Username}. Live spectating streams your play to viewers. Shared top 50 replays are public. Turning sharing off stops future uploads.";
        syncing = false;
    }

    private void save(PianoSharing? grant)
    {
        try
        {
            PianoPrivacy.Save(grant);
            refresh();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Logger.Error(error, "Could not save Piano sharing preferences.");
            refresh();
            notice.Text = "Could not save your choice. Check file permissions and retry before restarting.";
        }
    }

    [BackgroundDependencyLoader]
    private void load()
    {
        RelativeSizeAxes = Axes.X;
        AutoSizeAxes = Axes.Y;
        Direction = FillDirection.Vertical;
        Spacing = new Vector2(0, 6);
        PianoPrivacy.Account = api;
        online.BindValueChanged(change =>
        {
            if (syncing) return;
            if (!change.NewValue)
            {
                if (PianoPrivacy.Current != null) save(null);
                else refresh();
                return;
            }
            // Keep the switch off until the separate confirmation succeeds.
            syncing = true;
            online.Value = false;
            syncing = false;
            confirming = api.LocalUser.Value.Id;
            notice.Text = $"Enable public rankings for {api.LocalUser.Value.Username} on {PianoOnline.Client.BaseAddress!.Host}? Piano sends your osu! ID, name, country, team, eligible scores (including training plays) and missing charts. Profiles and scores are public. Live play and replay sharing stay off until you enable them.";
            confirm.Show();
            cancel.Show();
        });
        confirm.Action = () =>
        {
            if (confirming > 1 && api.IsLoggedIn && confirming == api.LocalUser.Value.Id)
                save(new PianoSharing(confirming, PianoPrivacy.Server, Guid.NewGuid()));
            else refresh();
        };
        cancel.Action = refresh;
        live.BindValueChanged(change =>
        {
            if (!syncing && PianoPrivacy.Current is { } grant) save(grant with { Live = change.NewValue });
        });
        replays.BindValueChanged(change =>
        {
            if (!syncing && PianoPrivacy.Current is { } grant)
                save(grant with { ReplaySession = change.NewValue ? Guid.NewGuid() : Guid.Empty });
        });
        privacy.Action = () => game.OpenUrlExternally(privacyUrl);
        manage.Action = () => game.OpenUrlExternally(privacyUrl + "#manage-data");
        discord.Action = () => game.OpenUrlExternally("https://osu-piano.org/discord");
        check.Action = () => _ = checkForUpdates();
        release.Action = () => game.OpenUrlExternally(releaseUrl);
        versionStatus.Text = $"Installed version: {PianoUpdater.Installed}";
        Children = [
            option("Enable online features", online),
            notice, confirm, cancel,
            option("Allow live spectating", live),
            option("Share leaderboard replays", replays),
            privacy, manage,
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
            versionStatus, discord
        ];
        api.LocalUser.BindValueChanged(_ => Schedule(refresh));
        api.State.BindValueChanged(_ => Schedule(refresh));
        refresh();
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
