# Online play

[Project home](../README.md) · [Player rankings](https://osu-piano.org/rankings) · [Run a local server](server.md)

osu!piano uses your signed-in osu!(lazer) account for its own scoreboards, profiles and live sessions. The default Piano service is `https://osu-piano.org/v1/`. The Piano server trusts the account ID and results the client reports. A modified client can report another ID.

## Score uploads

To keep your scores local, open **Settings → Gameplay → osu!piano → Online & updates** and enable **Offline mode (disable score uploads)**. This setting controls score submission. Browsing songs, checking for updates and live spectating are separate network features.

When you're signed in and pass an eligible chart, the ruleset submits your player identity, result, mods, keyboard layout, replay and difficulty data. The chart contains notes, timing and metadata. Audio and images stay on your machine. The server verifies the chart's SHA-256 hash and stores one compressed copy per revision. If the file is missing or larger than 16 MiB, submission is possible only when the server can accept the score without the chart.

| What you played | Submission policy |
| --- | --- |
| A published native Piano difficulty | Accepts scores even if unranked. Only ranked difficulties award performance points. |
| A private, unknown or deactivated native chart | Stays local. |
| An osu!standard or osu!mania conversion | Requires a submitted Ranked or Loved source. For a new revision, the server needs the chart and its status. |
| Autoplay, Stop Motion or a replay | No score upload. |

If the server is unreachable, the ruleset queues eligible scores in `Osu-Piano/pending-scores` under your local application data directory. It retries when you pass another song or load a leaderboard. Each queue belongs to one server and account. Plays made while signed out are never queued. Older entries without an account association stay local.

After submitting a score on a public native chart, you can **Upvote** or **Downvote** the difficulty from the results screen. Each account has one vote per revision. Reopen the results to change it.

## Leaderboards and replays

In song select, open **Ranking → Scope** and choose **Global**, **Country**, **Friends** or **Team**. Use **Selected Mods** to filter before the server selects the top 50. Higher score wins, with accuracy breaking ties.

- **Friends** includes your scores and your osu! friends' scores. The server uses the friend IDs for that query only.
- **Team** uses the most recent team membership reported by signed-in clients.
- Select an entry with a saved replay to watch it. A converted map plays back with the original player's recorded pitches.

The server keeps replays for the global top 50 per revision. Lower scores still count toward profiles and rankings, so a filtered list can contain scores without replays.

## Performance points

![The in-game rankings show country, accuracy, play count, performance and grades](../server/feature-rankings.webp)

Open a player's profile and select the keyboard icon to see global and country ranks, performance points (PP), ranked score, mean accuracy, play count, total score, best combo and hit statistics. Select another mode icon to return to its stats.

The Piano server adds up each player's best PP result per chart. Equal totals share a rank. Native charts with identical notes and difficulty settings share a PP contribution even after renaming. Their score lists remain separate. Ranked score uses the highest score per ranked chart.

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

Playback runs about five seconds behind the player. During a manual solo play, the client starts a session when the player is **Online** and osu! reports a spectator. The server briefly buffers input and game state in memory. Clients exchange replay data every 1.5 seconds and streaming ends when the last spectator leaves.
