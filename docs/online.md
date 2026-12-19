# Online play

[Project home](../README.md) · [Player rankings](https://osu-piano.org/rankings) · [Run a local server](server.md)

osu!piano uses your signed-in osu!(lazer) account for its own scoreboards, profiles and live sessions. The default Piano service is `https://osu-piano.org/v1/`. The Piano server trusts the account ID and results the client reports. A modified client can report another ID.

## Score uploads

Online sharing is off by default. Open **Settings → Gameplay → osu!piano → Online & updates**, select **Enable online features** and confirm to publish eligible scores and join the rankings. The choice applies to the signed-in account on this device and this server. Signing into a different account does not transfer permission. Song downloads and manual update checks work separately.

If enabled, the server receives your osu! ID, name, country, team and eligible score summaries. Your profile and scores are public. The client checks the chart hash and only attaches a missing chart when requested. A chart contains notes, timing and metadata. Audio and images stay on your machine. The server verifies the SHA-256 hash and stores one compressed copy per revision (up to 16 MiB).

Switch off online features to stop future uploads. Previous results remain visible until removed. Use **Manage my data** for [private deletion requests](https://osu-piano.org/privacy#manage-data). [Read the privacy policy](https://osu-piano.org/privacy).

| What you played | Submission policy |
| --- | --- |
| A published native Piano difficulty | Accepts scores even if unranked. Only ranked difficulties award performance points. |
| A private, unknown or deactivated native chart | Stays local. |
| An osu!standard or osu!mania conversion | Requires a submitted Ranked or Loved source. For a new revision, the server needs the chart and its status. |
| Hand Position Preview | Normal score and PP rules apply. |
| Auto-Play Left, Auto-Play Right, Stop Motion or Adaptive Learning | Eligible scores appear on the same boards. Each training mod multiplies the score by 0.25. These plays earn 0 PP. |
| Full Autoplay, a chart with every note automated or a replay | No score upload. |

Pending summaries are stored under `Osu-Piano/pending-summaries` in your local application data directory. When replay sharing is enabled the local queue also holds replay data. Piano retries when you pass another song or load a leaderboard and discards entries older than seven days on retry. Turning online features off retires the queue. Enabling them again starts a new one.

After submitting a score on a public native chart, you can **Upvote** or **Downvote** the difficulty from the results screen. Each account has one vote per revision. Reopen the results to change it.

## Leaderboards and replays

In song select, open **Ranking → Scope** and choose **Global**, **Country**, **Friends** or **Team**. The board shows up to 50 players per chart. Each player appears once with their highest score matching the selected filters, including **Selected Mods**. If two of your scores tie, higher accuracy wins, followed by higher PP.

- **Friends** includes your scores and your osu! friends' scores. The server uses the friend IDs for that query only.
- **Team** uses the most recent team membership reported by signed-in clients.
- Select an entry with a saved replay to watch it. A converted map plays back with the original player's recorded pitches.

Turn on **Share leaderboard replays** to let Piano send recorded pitches, layout options and timed in-game inputs if the server requests a replay for a global top 50 score. Sharing is off by default. Eligible replays are public and are discarded when the score leaves the top 50. Other attempts remain in your play history and count toward play statistics. Filtered boards can include scores without replays.

## Performance points

![The in-game rankings show country, accuracy, play count, performance and grades](../server/feature-rankings.webp)

Open a player's profile and select the keyboard icon to see global and country ranks, performance points (PP), ranked score, mean accuracy, play count, total score, best combo and hit statistics. Select another mode icon to return to its stats.

Your highest score without a training penalty on each ranked chart contributes its PP to your overall ranking. A higher training score can win the chart leaderboard while preserving your previous PP. A higher regular score can replace a play worth more PP, reducing your total. Equal PP totals share a rank. Native charts with identical notes and difficulty settings share a PP contribution even after renaming. Their score lists remain separate. Ranked score uses the highest score per ranked chart.

The client calculates stars for the layout and mods you played. The server adjusts the base PP as follows.

| Factor | Effect |
| --- | --- |
| Fewer than 21 keys | No PP |
| 21–88 keys | 80% at 21 keys, increasing linearly to 100% at 88 |
| Ranked native chart | Uses the chart's column count, including wheel lanes |
| Eligible conversion | Uses the active profile's key count and awards 75% of the weighted value |
| Easy / No Fail | Multiply by 0.5 / 0.75 respectively |
| Hard Rock, No Release, custom Easy retries or custom Double Time / Half Time speed | No PP |

At the standard Double Time and Half Time speeds, the tempo change contributes through the star rating. Ranking or unranking a revision recalculates PP for its existing scores.

## Watch a live performance

1. Both players need an up-to-date Piano ruleset. Install the same beatmap revision and audio as the person you're watching.
2. Open the player's card and select **Spectate player**.
3. Choose **Watch 25K osu!Piano live**. The number reflects the player's key count. If the map is missing, the button tells you what to install.

Playback runs about five seconds behind the player. The player must separately enable **Allow live spectating** before a manual solo play. The client starts a session when the player is **Online** and osu! reports a spectator. The server briefly buffers input and game state in memory. Clients exchange replay data every 1.5 seconds and streaming ends when the last spectator leaves.
