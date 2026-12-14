using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Online.API;
using osuTK;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoDifficultyVote : FillFlowContainer
{
    private sealed record VoteState(bool Eligible, int Vote);

    private readonly IAPIProvider api;
    private readonly string route;
    private readonly IconButton up = new() { Size = new Vector2(40, 30), Icon = FontAwesome.Regular.ThumbsUp, TooltipText = "Upvote" };
    private readonly IconButton down = new() { Size = new Vector2(40, 30), Icon = FontAwesome.Regular.ThumbsDown, TooltipText = "Downvote" };
    private int account;
    private int uploadRevision = -1;
    private int generation;
    private bool saving;
    private bool retry;

    public PianoDifficultyVote(IAPIProvider api, string revision)
    {
        this.api = api;
        route = $"maps/{revision}/vote";
        AutoSizeAxes = Axes.Both;
        Direction = FillDirection.Horizontal;
        Spacing = new Vector2(4);
        Children = [up, down];
        up.Action = () => _ = send(retry ? null : 1);
        down.Action = () => _ = send(-1);
        up.Hide();
        down.Hide();
    }

    private int currentAccount => !PianoProfiles.Current.OfflineMode && api.IsLoggedIn ? api.LocalUser.Value.Id : 0;

    // A result screen may open before the score upload finishes.
    public void Refresh(int revision)
    {
        int user = currentAccount;
        if (user == account && (saving || revision == uploadRevision)) return;
        account = user;
        uploadRevision = revision;
        generation++;
        saving = false;
        up.Hide();
        down.Hide();
        if (account > 1) _ = send(null);
    }

    private async Task send(int? vote)
    {
        if (saving || currentAccount != account) return;
        using var request = PianoOnline.AccountRequest(api, account, route);
        if (request == null) return;
        if (vote.HasValue) request.Content = JsonContent.Create(new { vote });
        else request.Method = HttpMethod.Get;

        int sequence = ++generation;
        saving = true;
        up.Enabled.Value = down.Enabled.Value = false;
        VoteState? state = null;
        bool failed = false;
        try
        {
            using var response = await PianoOnline.Client.SendAsync(request).ConfigureAwait(false);
            if (response.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Forbidden))
            {
                response.EnsureSuccessStatusCode();
                state = await response.Content.ReadFromJsonAsync<VoteState>().ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            failed = true;
        }

        Schedule(() =>
        {
            if (sequence != generation) return;
            saving = false;
            if (account != currentAccount || (!failed && state?.Eligible != true))
            {
                up.Hide();
                down.Hide();
                return;
            }
            retry = failed;
            up.Icon = failed ? FontAwesome.Solid.Redo : state?.Vote == 1 ? FontAwesome.Solid.ThumbsUp : FontAwesome.Regular.ThumbsUp;
            down.Icon = state?.Vote == -1 ? FontAwesome.Solid.ThumbsDown : FontAwesome.Regular.ThumbsDown;
            up.TooltipText = failed ? "Retry votes" : state?.Vote == 1 ? "Upvoted" : "Upvote";
            down.TooltipText = state?.Vote == -1 ? "Downvoted" : "Downvote";
            up.Enabled.Value = failed || state?.Vote != 1;
            down.Enabled.Value = !failed && state?.Vote != -1;
            up.Show();
            if (failed) down.Hide();
            else down.Show();
        });
    }

    protected override void Dispose(bool isDisposing)
    {
        generation++;
        base.Dispose(isDisposing);
    }
}
