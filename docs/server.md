# Run a local Piano server

[Project home](../README.md) · [Online play and scoring](online.md) · [Build and test](../CONTRIBUTING.md)

The Python service hosts the Piano website, song catalog, scores, replays and live sessions. You can play with the default service without running your own.

## Start the server

From the repository root, use Python 3.11 or newer.

```sh
python3 server/piano_server.py
```

Open [the local website](http://127.0.0.1:42780/) or check [the health endpoint](http://127.0.0.1:42780/v1/health). The health endpoint should return `true`. Leave this terminal open while playing. Press **Ctrl+C** to stop the service. Scores and replays persist in SQLite across restarts.

| Option | Default |
| --- | --- |
| `--host` | `127.0.0.1` |
| `--port` | `42780` |
| `--database` | `~/.local/share/Osu-Piano/scores.sqlite3` |
| `--song-packs` | A `song-packs` directory beside the database |

The service accepts client-reported account IDs, scores, stars and live player identities. Use the loopback defaults for local testing. The admin password protects the dashboard only.

## Connect a client

Set `OSU_PIANO_SERVER_URL` in the environment that launches osu!(lazer). Include the `/v1/` suffix. For example, after [setting up the custom client](../CONTRIBUTING.md#run-the-custom-desktop-client), run this in a second terminal from the repository root.

```sh
OSU_PIANO_SERVER_URL=http://127.0.0.1:42780/v1/ dotnet run --project lazer/osu.Desktop/osu.Desktop.csproj -c Debug
```

Restart the client without the override to return to the default service. Pending scores are separate for each server and account.

The [rankings page](http://127.0.0.1:42780/rankings) lists 50 players per page. Combine country and key-count filters and share the resulting URL. Within a selection, each ranked chart contributes the PP of the player's highest score without a training penalty. Accuracy breaks score ties, followed by PP. The [native map catalog](http://127.0.0.1:42780/maps) supports title, artist, rank status and star filters.

## Privacy and upgrades

Forward `/discord` to the Python service through your reverse proxy (for example, `location = /discord { proxy_pass http://127.0.0.1:42780; }` in Nginx). The site, README and ruleset use this path. To rotate the invitation, update `DISCORD_INVITE` in `server/piano_server.py` and restart the service. Check the redirect with `curl -i https://osu-piano.org/discord` before publishing a client update.

The updated server advertises training uploads with `trainingScores: true` and full scoring for Hand Position Preview (including legacy Hand Movement Guide scores) with `rankedGuides: true` when the client requests `?details=1&training=1`. Until then, the client retains eligible training summaries in the normal seven-day retry queue. Training summaries include the final score and the score before mods. The server caps the final score at 25% of the unmodified score per penalty mod (SM, RW, APL or APR) and sets base PP to zero for those plays. Update the server before distributing v1.0.7 so it accepts Rewind (RW) scores. Earlier clients use a different identifier for this mod.

Deploy the server before distributing v1.0.4 clients. Keep the existing string response for older submission policy requests. With `?details=1`, the policy also indicates whether a chart is missing. New clients send a summary first. Only a summary offering a replay and reaching the top 50 can trigger a second upload. The server checks placement again on receipt.

Serve [the privacy notice](../server/privacy.html) at `/privacy` through your reverse proxy. Adapt the operator, hosting, backup, contact and retention details for your own deployment. The in-game privacy links describe the official service.

The application counts API requests by minute and retains limited details for errors only. The first upgrade clears old request details from the separate monitoring database. Aggregates and server metrics expire after seven days. It does not clear proxy, operating system or provider logs. Review all HTTP and HTTPS server blocks, including redirects and nested locations. Disable ordinary access logs for this site or restrict them to non-identifying error metrics. Keep IP addresses, request strings, headers and identifiers out of diagnostics. Review error log retention and backup rotation separately.

## Open the dashboard

To enable admin access for the first time, set the `PIANO_ADMIN_PASSWORD` environment variable and start the server. Sign in at [the local dashboard](http://127.0.0.1:42780/admin) as `admin`. Access stays disabled until you configure a password.

Change the password in **Admin access**. The change takes effect immediately and survives restarts. Once set, the salted password hash in the database takes precedence over the initial environment value.

The **Backups** tab can read a local JSON report from the file named by `PIANO_BACKUP_REPORT`. Include `checked`, `lastUpload` and a `runs` array with `start`, `duration`, `snapshot` and `result` per entry. Use Unix timestamps and durations in seconds. Without a report, the rest of the dashboard still works.

## Publish native maps and packs

1. Open **Native maps**. Drop one native `.osu` difficulty (up to 16 MiB) or `.osz` song pack (up to 1 GiB) onto the page, or select **Browse**.
2. Choose **Unranked** to allow scores without PP, or **Ranked** to award PP for all included difficulties. Click **Upload**.
3. In the client, open **Songs → Refresh song list**. The browser requests `/v1/song-packs` and lists each pack once.

The dashboard sends uploads to `/admin/package` and falls back to `/admin/data` if that route returns HTTP 404. You can also place native `.osz` files in the song pack directory. Transfer large files with a `.part` suffix and rename them to `.osz` when complete. The catalog reads titles, difficulties and key counts from the charts on the next refresh.

### Download verification

Deploy the updated server before distributing a client that requires checksums. The song catalog includes `sha256` for the complete OSZ file, separately from each chart revision. Existing downloads in SQLite receive checksums on first startup. The client rejects a missing or mismatched digest, so serve the catalog and files over HTTPS on public servers. The digest checks consistency with the catalog and depends on a trusted server.

Place native Piano charts at the archive root. The download importer checks paths, file types and sizes before extraction. It allows up to 10,000 entries, 1 GiB in total after extraction and 16 MiB per chart. See [the package policy](../server/piano_packages.py) for media and source formats. Local file imports are separate.

### Media and difficulty ratings

Use the media icon to attach the original OSZ when an uploaded difficulty needs an external recording. Such charts show **Media pending** until matching media is available. The server can generate previews for previously ranked MusicXML imports with WAV accompaniment.

The public catalog shows a no-mod star rating when one is available. The server can ask a downloading client to calculate missing ratings after import. If the client doesn't report back, another client can take over after 30 minutes. Charts without a rating display **Unrated**.

### Manage revisions

The SHA-256 hash identifies one exact chart revision. Use the same database as the running server for every command below. If you changed the default, add `--database /path/to/scores.sqlite3`.

```sh
python3 server/piano_server.py --list-native
```

The list includes hashes, rank status and metadata. Replace `SHA256` below with the chosen revision. Run only the command for the action you want.

| Action | Command |
| --- | --- |
| Rank a revision | `python3 server/piano_server.py --rank-native SHA256` |
| Rank a reviewed chart before its first score | `python3 server/piano_server.py --rank-native "chart.osu"` |
| Remove ranked status | `python3 server/piano_server.py --unrank-native SHA256` |
| Attach media for matching ranked revisions | `python3 server/piano_server.py --attach-osz "pack.osz"` |

The server checks each difficulty's hash when attaching media. Ranking changes affect existing PP immediately and preserve score history. Removing ranked status withdraws the ranked download for that revision.

In **Native maps**, expand a set to manage individual difficulties.

- **Replace** ranks the new file and removes ranked status from the old revision. The original OSZ is unchanged.
- **Rank** and **Unrank** change PP eligibility. **Activate** and **Deactivate** change visibility in the catalog and song browser.
- **Delete** removes the catalog entry and download and revokes ranking for that revision. Other difficulties in the pack can remain available.
- Under **Entire beatmapset**, the star and eye controls apply to all difficulties. The trash control removes the whole set from the catalog.

The set row shows mixed states when difficulties differ. **Downloads** counts completed transfers per difficulty. **Scoring players** adds the player counts across difficulties, so one player with scores on three difficulties counts three times.

## Moderate scores and accounts

### Score library

The overview counts stored scores, known users and saved replays. Only the personal bests of the top 50 players per revision are eligible for replay storage. Upgrading discards other replays and preserves all score summaries. If a lower score moves up after a deletion, the server can restore a discarded replay only when it receives the identical score again.

### Score-only uploads

Review scores for revisions outside the native catalog. **Exclude from review** sets an entry aside. **Blacklist** stops further submissions for that revision. Both actions are reversible using the status filter. **Delete scores** removes scores and replays for the revision and recalculates medals without lifting an existing block.

### Players & scores

Find an account and choose **Manage**. The score table shows the highest score per difficulty, preferring ranked copies of the same chart. Click a heading to sort all results and click again to reverse the order.

- **Purge** removes a score and replay. **Purge all scores** removes all plays for that account. The server recalculates medals and rejects resubmission of deleted score IDs. New plays can still be submitted.
- **Save changes** applies a public alias and optional name color to rankings and replay responses. Clear the alias to restore the account name. Administrators retain the account mapping. Existing backups follow their own retention policies.
- **Block uploads** applies to the reported account ID even after a name change. **Unblock uploads** restores submissions.

### Player data requests

Check Discord direct messages and message requests first. Also monitor private osu! messages for players who cannot use Discord. Keep requests private.

Before sharing, correcting or deleting data, verify ownership through the original osu! account. For example, for a Discord request, ask the player to confirm the action in a private message from that osu! account and check the sender’s numeric ID against the record. A Discord name, profile link, client-submitted ID or public alias alone does not establish ownership. Never ask for passwords or login codes.

Ask the player to disable sharing on all installations before erasure. In **Players & scores**, select **Erase data…**, enter the verified account ID and check the final confirmation. This action removes the player profile and account mapping, scores, replays, medals, rank history, votes, live sessions, alias, color, reports and upload block from the running service. Shared charts remain available. Review chart metadata separately if the request concerns an author credit.

Confirm completion privately. Restrict backup access, rotate snapshots and reapply completed erasures before reopening a restored database. Keep only the minimal restricted restoration record needed until the last affected backup expires. Ordinary score purges leave the player profile intact.

### Status warnings

For converted maps, the server records the first definite source status reported for a revision. Unknown or locally modified sources provide no status. A conflicting report creates a warning showing the revision, account, time and both statuses.

**Accept change** updates the revision and recalculates PP. **Keep status** closes that account's report. A warning does not automatically block uploads. **Disputed revisions** includes reports already reviewed.
