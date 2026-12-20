"""Local osu!piano score service. Run with python3 server/piano_server.py."""
import argparse
import base64
import hashlib
import json
import math
import os
import re
import tempfile
import shutil
import sqlite3
import sys
import time
import zlib
from contextlib import closing
from datetime import datetime
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from uuid import UUID
from urllib.parse import parse_qs, urlsplit, unquote, quote, urlencode

from zipfile import ZipFile
from io import BytesIO
import piano_song_packs as song_packs
import piano_packages as packages
import piano_releases as releases
import piano_moderation as moderation
from piano_web import Monitor, WINDOWS, authorised, change_admin_password, category, standings
from piano_live import LiveSessions
from piano_pp import (BEST_SCORE_ORDER, CHART_POSITION, CONVERSION_MULTIPLIER, GRADED_PLAYS, TRAINING_FACTOR, TRAINING_MODS,
                      award_medals, award_ranked_chart_medals, describe_chart, key_factor, mania_mod_multiplier)

# Existing deployments can supply a local report provider.
if os.environ.get("PIANO_BACKUP_REPORT"):
    BACKUP_REPORT = Path(os.environ["PIANO_BACKUP_REPORT"])
elif Path(__file__).with_name("piano_backup_history.py").is_file():
    from piano_backup_history import REPORT as BACKUP_REPORT
else:
    BACKUP_REPORT = None

LIMIT = 16 * 1024 * 1024
PUBLIC_PAGES = {"/", "/rankings", "/maps", "/releases"}
DISCORD_INVITE = "https://discord.gg/hNGXpz7BwQ"
MAP = r"[0-9a-fA-F]{64}"
SCORE_MODS = TRAINING_MODS | {"HPP", "HMG", "PC", "NF", "HT", "DT", "EZ", "HR", "PF", "FI", "HD", "NR", "SD"}


def require(condition):
    if not condition:
        raise ValueError("Invalid score or replay")


def number(value, low, high, kind=(int, float)):
    require(type(value) in kind and low <= value <= high)
    return value


def validate(score):
    require(isinstance(score, dict))
    UUID(score["id"])
    require(re.fullmatch(MAP, score["map"]))
    require(isinstance(score["player"], str) and 0 < len(score["player"].strip()) <= 128)
    datetime.fromisoformat(score["date"].replace("Z", "+00:00"))
    total = number(score["total"], 0, 2**63 - 1, (int,))
    number(score["combo"], 0, 2**31 - 1, (int,))
    number(score["accuracy"], 0, 1)
    require(type(score.get("spaceRepeats", False)) is bool)
    stars = number(score["stars"], 0, 10000)
    mods = json.loads(score["modsJson"] or "[]")
    require(isinstance(mods, list) and all(isinstance(m, dict) and m.get("acronym") in SCORE_MODS for m in mods))
    acronyms = {m["acronym"] for m in mods}
    require(len(acronyms) == len(mods) and all(isinstance(m.get("settings", {}), dict) for m in mods))
    require(not {"APL", "APR"} <= acronyms)
    training = acronyms & TRAINING_MODS
    if training:
        # New clients already apply all multipliers. Bound the total independently,
        # preserving any further reductions (e.g. No Fail). Without the baseline
        # treat the submitted total as pre-training and apply the penalty here.
        raw = number(score.get("unmodifiedTotal", score["total"]), 0, 1_000_000, (int,))
        total = min(total, round(raw * TRAINING_FACTOR ** len(training)))
    elif "PC" in acronyms:
        raw = number(score.get("unmodifiedTotal", total), 0, 1_000_000, (int,))
        require(total <= raw)
    else:
        require("unmodifiedTotal" not in score)
    counts = score["hits"]
    require(isinstance(counts, list) and len(counts) == 6)
    for count in counts:
        number(count, 0, 2**31 - 1, (int,))
    hits = sum(counts)
    require(hits > 0)
    if "keyCount" in score:
        number(score["keyCount"], 1, 88, (int,))
        number(score["elapsedMs"], 0, 86400000)
        require(not {"pitches", "frames", "spaceRepeats", "middleKeyOnRight", "preferWhiteKeys"} & score.keys())
        if "replayKey" in score:
            require(re.fullmatch(r"[a-f0-9]{32}", score["replayKey"]))
    else:
        require("replayKey" not in score)
        validate_replay(score)
    accuracy = sum(c * w for c, w in zip(counts, (320, 300, 200, 100, 50, 0))) / (320 * hits)
    # Same star curve, judgement weights and length bonus as ManiaPerformanceCalculator.
    pp = 8 * max(stars - .15, .05)**2.2 * max(0, 5 * accuracy - 4) * (1 + .1 * min(1, hits / 1500))
    return pp * mania_mod_multiplier(mods), total


def validate_replay(score):
    pitches = score["pitches"]
    require(isinstance(pitches, list) and 1 <= len(pitches) <= 88)
    for pitch in pitches:
        number(pitch, 21, 108, (int,))
    require(len(set(pitches)) == len(pitches))
    frames = score["frames"]
    require(isinstance(frames, list) and frames)
    previous = -math.inf
    for frame in frames:
        time = number(frame["time"], -86400000, 86400000)
        require(time >= previous)
        previous = time
        lanes = frame["lanes"]
        require(isinstance(lanes, list) and len(lanes) <= len(pitches))
        for lane in lanes:
            number(lane, 0, len(pitches) - 1, (int,))


def in_top_50(db, score):
    return bool(db.execute(f"SELECT 1 FROM ({moderation.leaderboard_ids()}) WHERE id=?",
                           (score["map"].lower(), score["id"])).fetchone())


def elapsed_ms(score):
    frames = score["frames"]
    return max(0, frames[-1]["time"] - max(0, frames[0]["time"]))


def play_time_ms(score):
    elapsed = score["elapsedMs"] if "keyCount" in score else elapsed_ms(score)
    for mod in json.loads(score["modsJson"] or "[]"):
        default = {"DT": 1.5, "HT": .75}.get(mod["acronym"])
        if default is not None:
            settings = mod.get("settings")
            rate = settings.get("speed_change", default) if isinstance(settings, dict) else default
            if type(rate) not in (float, int) or not .5 <= rate <= 2:
                rate = default
            elapsed /= rate
            break
    return round(elapsed)


def summary(score):
    fields = {key: score[key] for key in ("date", "combo", "hits", "modsJson")}
    if any(mod["acronym"] in TRAINING_MODS for mod in json.loads(score["modsJson"] or "[]")):
        fields["training"] = True
    return json.dumps(fields)


def account_owner(db, user_id, name):
    if db.execute("SELECT 1 FROM score_accounts WHERE name=? AND user_id<>?", (name, user_id)).fetchone():
        return None
    if db.execute("SELECT 1 FROM aliases WHERE alias=?", (name,)).fetchone():
        return None
    row = db.execute("SELECT name FROM score_accounts WHERE user_id=?", (user_id,)).fetchone()
    return row[0] if row else name


def store_player(db, player):
    name = player["player"]
    require(isinstance(name, str) and 0 < len(name.strip()) <= 128)
    country = player.get("country") or ""
    require(country == "" or re.fullmatch("[A-Z]{2}", country))
    user_id = number(player.get("userId", 0), 0, 2**31 - 1, (int,))
    team_id = number(player.get("teamId", 0), 0, 2**31 - 1, (int,))
    db.execute("INSERT INTO score_accounts(user_id,name) VALUES (?,?) ON CONFLICT(user_id) DO NOTHING",
               (user_id, name))
    db.execute("""INSERT INTO players(name, country, user_id, team_id) VALUES (?, ?, ?, ?)
                  ON CONFLICT(name) DO UPDATE SET country=coalesce(nullif(excluded.country,''),players.country),
                  user_id=excluded.user_id,
                  team_id=CASE WHEN ? THEN excluded.team_id ELSE players.team_id END""",
               (name, country, user_id, team_id, "teamId" in player))


PROFILE_RANKS = f"""WITH plays AS (
        SELECT s.player COLLATE NOCASE AS name, s.pp, {CHART_POSITION} AS position
        FROM scores s LEFT JOIN chart_pp c USING(map)),
        totals AS (SELECT name, sum(pp) AS pp FROM plays WHERE position=1 GROUP BY name COLLATE NOCASE),
        ranks AS (SELECT name, pp, country, rank() OVER (ORDER BY pp DESC) AS global_rank,
                  rank() OVER (PARTITION BY country ORDER BY pp DESC) AS country_rank
                  FROM totals LEFT JOIN players USING(name))"""


def snapshot_ranks(db):
    if db.execute("SELECT 1 FROM rank_history WHERE day=date('now') LIMIT 1").fetchone():
        return
    db.execute(PROFILE_RANKS + """ INSERT INTO rank_history(day,player,rank)
               SELECT date('now'),name,global_rank FROM ranks""")
    db.execute("DELETE FROM rank_history WHERE day < date('now','-89 days')")


def profile(db, player):
    row = db.execute(PROFILE_RANKS + """
        SELECT global_rank, CASE WHEN country != '' THEN country_rank END, pp FROM ranks
        WHERE name = ? COLLATE NOCASE""", (player,)).fetchone()
    return dict(zip(("globalRank", "countryRank", "pp"), row or (None, None, 0)))


def player_medals(db, player):
    return dict(db.execute("SELECT medal,earned FROM player_medals WHERE player=? ORDER BY earned,medal", (player,)))


def profile_stats(db, player):
    totals = db.execute("""
        SELECT count(*), coalesce(sum(total),0), avg(accuracy),
               coalesce(max(json_extract(summary,'$.combo')),0),
               coalesce(sum((SELECT sum(value) FROM json_each(summary,'$.hits') WHERE key < 5)),0), coalesce(sum(play_ms),0)
        FROM scores WHERE player=? COLLATE NOCASE""", (player,)).fetchone()
    ranked_score, = db.execute("""
        SELECT coalesce(sum(best),0) FROM (
            SELECT max(total) AS best FROM scores JOIN chart_pp USING(map)
            WHERE player=? COLLATE NOCASE AND (native_ranked=1 OR ranked=1)
            GROUP BY coalesce(identity,map))""", (player,)).fetchone()
    # Match ManiaScoreProcessor, which Piano uses for grading. Keep replay blobs out of profile queries.
    grades = ("D", "C", "B", "A", "S", "SS")
    counts = dict.fromkeys(grades, 0)
    for grade, count in db.execute(f"""WITH plays AS ({GRADED_PLAYS}), best AS (
        SELECT max(grade) AS grade FROM plays GROUP BY chart) SELECT grade,count(*) FROM best GROUP BY grade""", (player,)):
        counts[grades[grade]] = count

    def score_list(selection, ordering):
        rows = db.execute(f"""WITH plays AS ({GRADED_PLAYS}), selected AS (
            SELECT * FROM ({selection}) ORDER BY {ordering} LIMIT 5)
            SELECT title,difficulty,artist,selected.map,total,accuracy,pp,grade,date,mods
            FROM selected LEFT JOIN chart_labels USING(map) ORDER BY {ordering}""", (player,))
        return [dict(title=title or f"Chart {map_hash[:8]}", difficulty=difficulty or "", total=total,
                     accuracy=accuracy, pp=pp, grade=grades[grade], date=date, artist=artist or "",
                     mods=[mod["acronym"] for mod in json.loads(mods or "[]")])
                for title, difficulty, artist, map_hash, total, accuracy, pp, grade, date, mods in rows]

    recent = score_list("SELECT * FROM plays", "julianday(date) DESC,id")
    best = score_list(f"""SELECT * FROM (
        SELECT *, row_number() OVER (PARTITION BY chart ORDER BY coalesce(ranked,0) DESC, training, {BEST_SCORE_ORDER}) AS choice
        FROM plays) WHERE choice=1 AND pp>0""", "pp DESC,total DESC,id")
    monthly = db.execute("""SELECT strftime('%Y-%m-01',json_extract(summary,'$.date')) AS month,count(*)
                            FROM scores WHERE player=? COLLATE NOCASE GROUP BY month ORDER BY month""", (player,))
    months = {month: count for month, count in monthly if month}
    ranks = profile(db, player)
    history = [0] * 90
    for age, rank in db.execute("""SELECT cast(julianday(date('now'))-julianday(day) AS INTEGER),rank
                                  FROM rank_history WHERE player=? AND day BETWEEN date('now','-89 days') AND date('now')""", (player,)):
        history[89-age] = rank
    history[-1] = ranks["globalRank"] or 0
    return dict(ranks, medals=player_medals(db, player), rankHistory=history, monthlyPlays=months, playCount=totals[0], totalScore=totals[1], accuracy=totals[2],
                maxCombo=totals[3], totalHits=totals[4], totalPlaySeconds=totals[5] // 1000, rankedScore=ranked_score,
                gradeCounts=counts, recentScores=recent, bestPerformances=best)


def label_chart(db, map_hash, chart):
    fields = {}
    section = ""
    for line in chart.decode("utf-8-sig", errors="replace").splitlines():
        line = line.strip()
        if line.startswith("["):
            section = line
        elif section == "[Metadata]":
            key, _, value = line.partition(":")
            if key in ("Title", "Version", "Artist"):
                fields[key] = value.strip()[:160]
    db.execute("INSERT OR REPLACE INTO chart_labels(map,title,difficulty,artist) VALUES (?,?,?,?)",
               (map_hash, fields.get("Title"), fields.get("Version"), fields.get("Artist")))


def register_chart(db, map_hash, chart):
    label_chart(db, map_hash, chart)
    identity, keys, checksum = describe_chart(chart)
    db.execute("INSERT INTO chart_pp(map,identity,native_factor,checksum) VALUES(?,?,?,?) ON CONFLICT(map) DO NOTHING",
               (map_hash, identity, key_factor(keys), checksum))


def set_native_rank(db, chart_ref, ranked):
    """Owner-only command. Approve the exact chart bytes reviewed by the operator."""
    db.execute("BEGIN IMMEDIATE")
    if re.fullmatch(MAP, chart_ref):
        map_hash = chart_ref.lower()
    else:
        with Path(chart_ref).open("rb") as file:
            chart = file.read(LIMIT + 1)
        if len(chart) > LIMIT or describe_chart(chart)[0] is None:
            raise ValueError("Expected a native Piano chart file of at most 16 MiB.")
        map_hash = hashlib.sha256(chart).hexdigest()
        if not db.execute("SELECT 1 FROM charts WHERE map=?", (map_hash,)).fetchone():
            register_chart(db, map_hash, chart)
            db.execute("INSERT INTO charts(map,content) VALUES(?,?)", (map_hash, zlib.compress(chart)))

    return apply_native_rank(db, map_hash, ranked)


def store_uploaded_chart(db, chart, ranked=True, with_media=False):
    if len(chart) > LIMIT or describe_chart(chart)[0] is None:
        raise ValueError("Select a native Piano difficulty file (maximum 16 MiB per chart).")
    revision = hashlib.sha256(chart).hexdigest()
    if not db.execute("SELECT 1 FROM charts WHERE map=?", (revision,)).fetchone():
        register_chart(db, revision, chart)
        db.execute("INSERT INTO charts VALUES (?,?)", (revision, zlib.compress(chart)))
    if ranked is not None:
        db.execute("DELETE FROM map_visibility WHERE map=? AND state='deleted'", (revision,))
    if not with_media:
        db.execute("INSERT OR IGNORE INTO published_charts VALUES (?)", (revision,))
    if ranked:
        apply_native_rank(db, revision, True, reconstruct=not with_media)
    elif ranked is False:
        apply_native_rank(db, revision, False)
    return revision


def index_existing_packs(database, directory):
    # Earlier publish-only uploads saved the OSZ without registering its charts.
    with closing(sqlite3.connect(database)) as db:
        for revision, path, size in song_packs.files(directory):
            pack = song_packs.describe(path, revision, size)
            if not pack or all(db.execute("""SELECT 1 FROM ranked_downloads WHERE map=?
                    UNION ALL SELECT 1 FROM map_visibility WHERE map=? AND state='deleted'""", (chart,chart)).fetchone()
                               for chart in pack["revisions"]):
                continue
            try:
                packages.validate_pack(path)
                with db, ZipFile(path) as archive:
                    for entry in archive.infolist():
                        if entry.filename.lower().endswith(".osu"):
                            store_uploaded_chart(db, archive.read(entry), ranked=None, with_media=True)
                    packages.install_package(db, path, include_unranked=True)
            except (ValueError, KeyError, OSError, RuntimeError, EOFError, zlib.error) as error:
                print(f"Could not index {path.name}: {error}", flush=True)


def apply_native_rank(db, map_hash, ranked, reconstruct=True):
    row = db.execute("SELECT native_factor FROM chart_pp WHERE map=? AND identity IS NOT NULL", (map_hash,)).fetchone()
    if row is None:
        raise ValueError("Unknown native chart. Supply the exact chart file or a hash from --list-native.")
    db.execute("UPDATE chart_pp SET native_ranked=? WHERE map=?", (ranked, map_hash))
    db.execute("UPDATE scores SET pp=base_pp * ? WHERE map=?", (row[0] if ranked else 0, map_hash))
    moderation.prune(db, map_hash)
    if ranked:
        if reconstruct:
            packages.ensure_download(db, map_hash)
        award_ranked_chart_medals(db, map_hash)
    return map_hash


def change_catalogue_maps(db, directory, action, data):
    if action == "set-map-rank" and type(data["ranked"]) is not bool:
        raise ValueError("Choose ranked or unranked.")
    members = song_packs.chart_revisions(directory)
    if "set" in data:
        key = data["set"]
        if re.fullmatch(MAP, key) and key not in members:
            revisions = [key]
        else:
            pack = next((song_packs.describe(path, revision, size) for revision, path, size in song_packs.files(directory)
                         if key == f"song-packs/{revision}.osz"), None)
            if not pack:
                raise ValueError("This beatmapset changed. Refresh the catalogue.")
            revisions = pack["revisions"]
    else:
        revisions = [data["map"]]
    rows = db.execute("SELECT c.map " + moderation.CATALOGUE + " AND c.map IN (SELECT value FROM json_each(?))",
                      (json.dumps(sorted(members)), json.dumps(revisions))).fetchall()
    if not rows or ("set" in data and {r for r, in rows} != set(data["revisions"])):
        raise ValueError("The selection changed. Refresh the catalogue.")
    for revision, in rows:
        if action == "set-map-rank":
            apply_native_rank(db, revision, data["ranked"])
        elif action == "show-map":
            db.execute("DELETE FROM map_visibility WHERE map=?", (revision,))
            db.execute("INSERT OR IGNORE INTO published_charts VALUES (?)", (revision,))
        else:
            state = "hidden" if action == "hide-map" else "deleted"
            db.execute("INSERT OR REPLACE INTO map_visibility VALUES (?,?)", (revision, state))
            if state == "deleted":
                apply_native_rank(db, revision, False)
                db.execute("DELETE FROM ranked_downloads WHERE map=?", (revision,))
                db.execute("DELETE FROM published_charts WHERE map=?", (revision,))
                db.execute("DELETE FROM native_votes WHERE map=?", (revision,))
                db.execute("DELETE FROM map_download_counts WHERE map=?", (revision,))


def submission_policy(db, revision, directory, loved=False):
    if db.execute("SELECT 1 FROM score_only_review WHERE map=? AND state='blacklisted'", (revision,)).fetchone():
        return "blocked"
    row = db.execute("""SELECT identity,checksum,ranked,status_source FROM chart_pp WHERE map=?""", (revision,)).fetchone()
    if not row:
        return "unseen"
    identity, checksum, ranked, source = row
    if identity:
        args = (json.dumps(sorted(song_packs.chart_revisions(directory))), revision)
        published = db.execute("SELECT 1 " + moderation.CATALOGUE + " AND v.state IS NULL AND c.map=?", args).fetchone()
        return "native" if published else "blocked"
    if checksum:
        # Older clients reported Loved as unranked. Preserve explicit moderation decisions.
        if loved and not ranked and source and source != "Admin review":
            return "loved"
        return "ranked" if ranked else "unranked" if source else "unseen"
    return "blocked"


def list_native(db):
    for map_hash, ranked, blob in db.execute("""SELECT map,native_ranked,content FROM chart_pp JOIN charts USING(map)
                                                WHERE identity IS NOT NULL ORDER BY map"""):
        fields = {}
        section = ""
        for line in zlib.decompress(blob).decode("utf-8-sig").splitlines():
            line = line.strip()
            if line.startswith("["):
                section = line
            elif section == "[Metadata]":
                key, _, value = line.partition(":")
                if key in ("Artist", "Title", "Version"):
                    fields[key] = value.strip()
        print(map_hash, "Ranked" if ranked else "Unranked", json.dumps(fields))


def initialise(path):
    with closing(sqlite3.connect(path)) as db, db:
        db.execute("PRAGMA journal_mode=WAL")
        db.execute("""CREATE TABLE IF NOT EXISTS scores (
            id TEXT PRIMARY KEY, map TEXT NOT NULL, player TEXT NOT NULL, total INTEGER NOT NULL,
            accuracy REAL NOT NULL, pp REAL NOT NULL, replay BLOB NOT NULL)""")
        db.execute("""CREATE TABLE IF NOT EXISTS players (
                   name TEXT PRIMARY KEY COLLATE NOCASE, country TEXT NOT NULL, user_id INTEGER NOT NULL)""")
        db.execute("CREATE TABLE IF NOT EXISTS charts (map TEXT PRIMARY KEY, content BLOB NOT NULL)")
        db.execute("BEGIN IMMEDIATE")
        db.execute(f"CREATE INDEX IF NOT EXISTS chart_bests ON scores(map,player COLLATE NOCASE,{BEST_SCORE_ORDER})")
        db.execute("CREATE INDEX IF NOT EXISTS profile_scores ON scores(player COLLATE NOCASE,map,pp)")
        db.execute("CREATE TABLE IF NOT EXISTS chart_labels (map TEXT PRIMARY KEY, title TEXT, difficulty TEXT)")
        if "artist" not in {row[1] for row in db.execute("PRAGMA table_info(chart_labels)")}:
            db.execute("ALTER TABLE chart_labels ADD COLUMN artist TEXT")
            for map_hash, blob in db.execute("SELECT map,content FROM charts"):
                label_chart(db, map_hash, zlib.decompress(blob))
        if "team_id" not in {row[1] for row in db.execute("PRAGMA table_info(players)")}:
            db.execute("ALTER TABLE players ADD COLUMN team_id INTEGER NOT NULL DEFAULT 0")
        if "play_ms" not in {row[1] for row in db.execute("PRAGMA table_info(scores)")}:
            db.execute("ALTER TABLE scores ADD COLUMN play_ms INTEGER NOT NULL DEFAULT 0")
            for score_id, blob in db.execute("SELECT id,replay FROM scores"):
                db.execute("UPDATE scores SET play_ms=? WHERE id=?", (play_time_ms(json.loads(zlib.decompress(blob))), score_id))
        if "summary" not in {row[1] for row in db.execute("PRAGMA table_info(scores)")}:
            db.execute("ALTER TABLE scores ADD COLUMN summary TEXT")
            for score_id, blob in db.execute("SELECT id, replay FROM scores"):
                db.execute("UPDATE scores SET summary=? WHERE id=?",
                           (summary(json.loads(zlib.decompress(blob))), score_id))

        if "base_pp" not in {row[1] for row in db.execute("PRAGMA table_info(scores)")}:
            db.execute("ALTER TABLE scores ADD COLUMN base_pp REAL NOT NULL DEFAULT 0")
            db.execute("ALTER TABLE scores ADD COLUMN convert_factor REAL NOT NULL DEFAULT 0")
            db.execute("UPDATE scores SET base_pp=pp, pp=0")
            db.execute("""CREATE TABLE chart_pp (map TEXT PRIMARY KEY, identity TEXT, native_factor REAL NOT NULL,
                          checksum TEXT, ranked INTEGER NOT NULL DEFAULT 0, next_check REAL NOT NULL DEFAULT 0)""")
            for map_hash, blob in db.execute("SELECT map,content FROM charts"):
                register_chart(db, map_hash, zlib.decompress(blob))

        if "native_ranked" not in {row[1] for row in db.execute("PRAGMA table_info(chart_pp)")}:
            db.execute("ALTER TABLE chart_pp ADD COLUMN native_ranked INTEGER NOT NULL DEFAULT 0")
            db.execute("UPDATE scores SET pp=0 WHERE map IN (SELECT map FROM chart_pp WHERE identity IS NOT NULL)")

        db.execute("CREATE TABLE IF NOT EXISTS ranked_downloads (map TEXT PRIMARY KEY, osz BLOB NOT NULL, origin TEXT NOT NULL, osz_sha256 TEXT)")
        if "osz_sha256" not in {row[1] for row in db.execute("PRAGMA table_info(ranked_downloads)")}:
            db.execute("ALTER TABLE ranked_downloads ADD COLUMN osz_sha256 TEXT")
        # Map IDs hash individual charts, not the downloadable archive and its media.
        db.create_function("osz_digest", 1, lambda data: hashlib.sha256(data).hexdigest())
        db.execute("UPDATE ranked_downloads SET osz_sha256=osz_digest(osz) WHERE osz_sha256 IS NULL")
        for revision, in db.execute("""SELECT map FROM chart_pp WHERE native_ranked=1
                                      AND map NOT IN (SELECT map FROM ranked_downloads)""").fetchall():
            packages.ensure_download(db, revision)

        db.execute("CREATE TABLE IF NOT EXISTS map_visibility (map TEXT PRIMARY KEY, state TEXT NOT NULL CHECK(state IN ('hidden','deleted')))")
        db.execute("CREATE TABLE IF NOT EXISTS map_download_counts (map TEXT PRIMARY KEY, n INTEGER NOT NULL)")
        db.execute("""CREATE TABLE IF NOT EXISTS native_votes (map TEXT NOT NULL, user_id INTEGER NOT NULL,
                      vote INTEGER NOT NULL CHECK(vote IN (-1,1)), PRIMARY KEY(map,user_id)) WITHOUT ROWID""")
        db.execute("CREATE TABLE IF NOT EXISTS published_charts (map TEXT PRIMARY KEY)")
        if "stars" not in {row[1] for row in db.execute("PRAGMA table_info(chart_pp)")}:
            db.execute("ALTER TABLE chart_pp ADD COLUMN stars REAL")
            for revision, blob in db.execute("""SELECT c.map,(SELECT replay FROM scores s WHERE s.map=c.map
                    AND length(replay)>0 AND json_array_length(coalesce(nullif(json_extract(summary,'$.modsJson'),''),'[]'))=0
                    ORDER BY s.rowid DESC LIMIT 1) FROM chart_pp c WHERE c.identity IS NOT NULL"""):
                if blob:
                    db.execute("UPDATE chart_pp SET stars=? WHERE map=?",
                               (json.loads(zlib.decompress(blob)).get("stars"), revision))
        if "stars_requested_until" not in {row[1] for row in db.execute("PRAGMA table_info(chart_pp)")}:
            db.execute("ALTER TABLE chart_pp ADD COLUMN stars_requested_until INTEGER NOT NULL DEFAULT 0")
        reweight_scores = db.execute("PRAGMA user_version").fetchone()[0] < 3
        if reweight_scores:
            for map_hash, blob in db.execute("""SELECT map,content FROM charts JOIN chart_pp USING(map)
                                                WHERE identity IS NOT NULL"""):
                _, columns, _ = describe_chart(zlib.decompress(blob))
                db.execute("UPDATE chart_pp SET native_factor=? WHERE map=?", (key_factor(columns), map_hash))
            for score_id, blob in db.execute("SELECT id,replay FROM scores"):
                pitches = json.loads(zlib.decompress(blob))["pitches"]
                db.execute("UPDATE scores SET convert_factor=? WHERE id=?", (key_factor(len(pitches)), score_id))
            db.execute("""UPDATE scores SET pp=base_pp * COALESCE((
                          SELECT native_factor * native_ranked + ? * ranked * scores.convert_factor
                          FROM chart_pp WHERE map=scores.map), 0)""", (CONVERSION_MULTIPLIER,))
        db.execute("""CREATE TABLE IF NOT EXISTS rank_history (
                   day TEXT, player TEXT COLLATE NOCASE, rank INTEGER NOT NULL, PRIMARY KEY(day,player)) WITHOUT ROWID""")
        new_medal_table = not db.execute("SELECT 1 FROM sqlite_master WHERE name='player_medals'").fetchone()
        if new_medal_table:
            db.execute("""CREATE TABLE player_medals (player TEXT COLLATE NOCASE, medal TEXT, earned TEXT NOT NULL,
                          PRIMARY KEY(player,medal)) WITHOUT ROWID""")
        if new_medal_table or reweight_scores:
            for player, in db.execute("SELECT DISTINCT player COLLATE NOCASE FROM scores"):
                award_medals(db, player)
        if db.execute("PRAGMA user_version").fetchone()[0] < 4:
            for score_id, mods_json in db.execute("SELECT id,json_extract(summary,'$.modsJson') FROM scores"):
                mods = json.loads(mods_json or "[]")
                # Existing base and awarded PP already include the original No Fail reduction.
                old = 0.75 if any(m["acronym"] == "NF" for m in mods) else 1.0
                factor = mania_mod_multiplier(mods) / old
                if factor != 1:
                    db.execute("UPDATE scores SET base_pp=base_pp*?, pp=pp*? WHERE id=?", (factor, factor, score_id))
            db.execute("PRAGMA user_version=4")
        db.execute("""CREATE TABLE IF NOT EXISTS admin_credential (
            id INTEGER PRIMARY KEY CHECK(id=1), salt BLOB NOT NULL, digest BLOB NOT NULL)""")
        moderation.initialise_moderation(db)
        snapshot_ranks(db)


# Identify the running backend even when two checkouts share the same release tag.
SERVER_VERSION = "1.0.0+" + hashlib.sha256(b"".join(
    p.read_bytes() for p in sorted(Path(__file__).parent.glob("piano_*.py")))).hexdigest()[:12]


BUNDLED_CLIENT_VERSION = Path(__file__).with_name("client-version.txt").read_text().strip()


def request_versions(clients):
    expected = os.environ.get("PIANO_EXPECTED_CLIENT")
    if not expected:
        try:
            latest = releases.catalogue()["latest"]
            expected = latest["version"] if latest else BUNDLED_CLIENT_VERSION
        except OSError:
            expected = BUNDLED_CLIENT_VERSION

    def version_key(version):
        tag = version.partition("+")[0]
        if releases.TAG.fullmatch(tag):
            return releases.release_order(dict(tag=tag, prerelease=False))

    target = version_key(expected or "")
    statuses = {}
    for client in clients:
        actual = version_key(client)
        if not target or not actual:
            status = "Unverified"
        elif actual < target:
            status = "Outdated"
        elif actual > target:
            status = "Newer"
        elif "+" not in expected:
            status = "Version matches"
        elif "+" not in client:
            status = "Build unreported"
        elif client.partition("+")[2].lower() == expected.partition("+")[2].lower():
            status = "Current"
        else:
            status = "Different build"
        statuses[client] = status
    return dict(expected=expected, statuses=statuses)


def diagnostic_route(path):
    parts = path.partition("?")[0].strip("/").split("/")
    if len(parts) < 2 or parts[1] not in {"scores", "players", "maps", "replays", "live", "ranked-maps",
                                         "rankings", "native-maps", "song-packs", "health", "releases"}:
        return "/v1/(unknown route)"
    # Route shapes retain the operation without storing player names, IDs or query parameters.
    static = {"players": {"stats", "medals", "rank"}, "maps": {"scores", "friends", "team", "submission-policy", "vote"},
              "ranked-maps": {"revisions"}, "native-maps": {"missing-stars"}, "releases": {"latest"}, "live": {"users"}}
    tail = [part if part in static.get(parts[1], ()) and not (parts[1] == "players" and i == 0)
            else "{id}" for i, part in enumerate(parts[2:5])]
    return "/" + "/".join(parts[:2] + tail)


class PianoHTTPServer(ThreadingHTTPServer):
    def service_actions(self):
        super().service_actions()
        with self.live.lock:
            self.live.purge()

    def handle_error(self, request, client_address):
        # The default socketserver traceback includes the peer and may contain request data.
        error = sys.exc_info()[0]
        if error not in (BrokenPipeError, ConnectionResetError):
            print("Piano request failed:", error.__name__, file=sys.stderr)


class Handler(BaseHTTPRequestHandler):
    def log_message(self, format, *args):
        # BaseHTTPRequestHandler prefixes messages with the peer IP and can log raw request lines.
        pass

    def handle_one_request(self):
        self.started = time.monotonic()
        self.received = 0
        self.live_presence = False
        super().handle_one_request()

    def log_request(self, code="-", size="-"):
        # Paths may contain spectator tokens or player names.
        kind = category(getattr(self, "path", ""), getattr(self, "command", ""), self.live_presence)
        if (hasattr(self.server, "monitor") and isinstance(code, int) and getattr(self, "path", "").startswith("/v1/")
                and self.path not in ("/v1/site-icon.png", "/v1/favicon.svg")):
            client = getattr(self, "headers", {}).get("X-Piano-Client-Version", "")
            if code < 400 or not re.fullmatch(r"[0-9]{1,5}(?:\.[0-9]{1,5}){1,3}(?:\+[a-f0-9]{1,12})?", client):
                client = None
            reason = (self.responses.get(code, ("HTTP error",))[0] if code >= 400 else "")
            try:
                self.server.monitor.record(kind, code, self.received, (time.monotonic() - self.started) * 1000,
                                           self.command if self.command in ("GET", "POST", "HEAD") else "OTHER",
                                           diagnostic_route(self.path), reason, client, SERVER_VERSION)
            except sqlite3.Error:
                print("Traffic monitor unavailable", file=sys.stderr)

    def end_headers(self):
        if getattr(self, "path", "").startswith("/v1/"):
            self.send_header("X-Piano-Server-Version", SERVER_VERSION)
        super().end_headers()

    def admin_login(self):
        with closing(sqlite3.connect(self.server.database)) as db:
            if authorised(db, self.headers.get("Authorization", "")):
                return True
        self.send_response(401)
        self.send_header("WWW-Authenticate", 'Basic realm="Piano Admin", charset="UTF-8"')
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        return False

    def admin_action(self):
        if not self.admin_login():
            return
        if self.headers.get("X-Piano-Admin") != "1" or self.headers.get_content_type() != "application/json":
            return self.reply(403, "Expected a dashboard request.")
        try:
            size = int(self.headers.get("Content-Length", 0))
            if not 0 < size <= 4 * ((LIMIT + 2) // 3) + 2048:
                return self.reply(413, "Invalid request size.")
            data = json.loads(self.rfile.read(size))
            action = data["action"]
            if action == "purge-traffic":
                self.server.monitor.purge_traffic()
                return self.reply(200, {})
            with closing(sqlite3.connect(self.server.database)) as db, db:
                db.execute("BEGIN IMMEDIATE")
                if action == "change-password":
                    change_admin_password(db, data.get("current"), data.get("new"))
                elif action in ("rank-map", "replace-map", "unrank-map"):
                    if action != "rank-map":
                        old = data["map"]
                        if not db.execute("SELECT 1 FROM chart_pp WHERE map=? AND native_ranked=1", (old,)).fetchone():
                            raise ValueError("This revision is no longer ranked.")
                        apply_native_rank(db, old, False)
                    if action != "unrank-map":
                        chart = base64.b64decode(data["chart"], validate=True)
                        store_uploaded_chart(db, chart)
                elif action in ("restore-upload", "exclude-upload", "blacklist-upload", "delete-upload"):
                    moderation.review_score_upload(db, action, data["map"], song_packs.chart_revisions(self.server.song_packs))
                    if action == "delete-upload":
                        db.execute("DELETE FROM rank_history WHERE day=date('now')")
                        snapshot_ranks(db)
                elif action in ("hide-map", "show-map", "delete-map", "set-map-rank"):
                    change_catalogue_maps(db, self.server.song_packs, action, data)
                elif action == "attach-package":
                    packages.install_package(db, BytesIO(base64.b64decode(data["archive"], validate=True)), data["map"])
                elif action in ("accept-report", "dismiss-report"):
                    moderation.review_warning(db, data["warning"], action == "accept-report")
                else:
                    moderation.moderate(db, action, data["owner"], data.get("value"))
                    if action == "erase-player":
                        db.execute("DELETE FROM rank_history WHERE day=date('now')")
                        snapshot_ranks(db)
                        if hasattr(self.server, "live"):
                            self.server.live.forget(data["value"])
                    if action == "alias" and "nameColor" in data:
                        moderation.set_name_color(db, data["owner"], data["nameColor"])
            return self.reply(200, {})
        except sqlite3.IntegrityError:
            return self.reply(409, "That alias or revision already exists.")
        except (ValueError, TypeError, KeyError, sqlite3.ProgrammingError) as error:
            return self.reply(400, str(error))

    def website(self, url):
        if url.path in ("/admin", "/admin/data") and not self.admin_login():
            return
        if url.path == "/admin/data":
            query = parse_qs(url.query)
            if query.get("view") == ["requests"]:
                try:
                    page = self.server.monitor.requests(query.get("window", ["1h"])[0],
                        query.get("kind", [""])[0], query.get("errors") == ["1"], int(query.get("before", ["0"])[0]))
                    clients = {row[8] for row in page["rows"] if row[8]}
                    return self.reply(200, dict(page, **request_versions(clients), serverVersion=SERVER_VERSION))
                except ValueError:
                    return self.reply(400, "Invalid request log filter.")
            if "view" in query:
                try:
                    with closing(sqlite3.connect(self.server.database)) as db:
                        if query["view"] == ["maps"] and query.get("group") == ["sets"]:
                            return self.reply(200, song_packs.catalogue_sets(db, self.server.song_packs, query, admin=True))
                        result = moderation.library(db, query["view"][0], query.get("search", [""])[0],
                                                    int(query.get("page", ["1"])[0]), query.get("term", [""])[0],
                                                    query.get("scope", [""])[0], query.get("sort", [""])[0],
                                                    song_packs.chart_revisions(self.server.song_packs) if query["view"][0] in ("maps","uploads") else ())
                        if query["view"][0] == "maps":
                            result["players"] = song_packs.player_counts(db, self.server.song_packs, result["rows"])
                    return self.reply(200, result)
                except ValueError as error:
                    return self.reply(400, str(error))
            window = parse_qs(url.query).get("window", ["1h"])[0]
            if window not in WINDOWS:
                return self.reply(400, "Unknown window")
            with closing(sqlite3.connect(self.server.database)) as db:
                db.execute("BEGIN")
                inventory = moderation.counts(db)
            try:
                backups = json.loads(BACKUP_REPORT.read_text()) if BACKUP_REPORT else None
            except (OSError, ValueError):
                backups = None
            return self.reply(200, dict(self.server.monitor.report(window), inventory=inventory, backups=backups))
        if url.path == "/v1/rankings":
            try:
                with closing(sqlite3.connect(self.server.database)) as db:
                    return self.reply(200, standings(db, parse_qs(url.query)))
            except ValueError:
                return self.reply(400, "Invalid rankings filter")
        if url.path in ("/", "/rankings"):
            query = parse_qs(url.query, keep_blank_values=True)
            tab = query.pop("tab", [None])[0]
            legacy = {"overview": "/", "maps": "/maps", "releases": "/releases", "rankings": "/rankings"}
            if tab in legacy:
                self.send_response(301)
                self.send_header("Location", legacy[tab] + ("?" + urlencode(query, doseq=True) if query else ""))
                self.end_headers()
                return
        filename = "rankings.html" if url.path in PUBLIC_PAGES else {"/privacy": "privacy.html", "/admin": "admin.html",
                    "/v1/favicon.svg": "favicon.svg", "/playfield.webp": "playfield.webp", "/piano.css": "piano.css", "/piano.js": "piano.js"}[url.path]
        if url.path == "/admin" and "asset" in parse_qs(url.query):
            asset = parse_qs(url.query)["asset"]
            if asset not in (["piano.css"], ["piano.js"]):
                return self.reply(404, "Unknown dashboard asset.")
            filename = asset[0]
        mime = {"html": "text/html", "css": "text/css", "js": "text/javascript", "webp": "image/webp", "svg": "image/svg+xml"}
        body = Path(__file__).with_name(filename).read_bytes()
        self.send_response(200)
        self.send_header("Content-Type", mime[filename.split(".")[-1]] + ("" if filename.endswith(".webp") else "; charset=utf-8"))
        self.send_header("Cache-Control", "no-store" if url.path == "/admin" else "no-cache")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def request_download_stars(self, revisions):
        if self.headers.get("X-Piano-Can-Report-Stars") != "1":
            return
        # Reserve missing revisions atomically, including those shared by overlapping packs.
        # If the import or upload fails, a later download can take over.
        with closing(sqlite3.connect(self.server.database)) as db, db:
            claimed = db.execute("""UPDATE chart_pp SET stars_requested_until=unixepoch()+1800
                WHERE map IN (SELECT value FROM json_each(?)) AND identity IS NOT NULL
                AND stars IS NULL AND stars_requested_until<=unixepoch()
                RETURNING map""", (json.dumps(revisions),)).fetchall()
        if claimed:
            # One bit per sorted, distinct revision keeps even large packs within HTTP header limits.
            wanted = {revision for revision, in claimed}
            ordered = sorted(set(revisions))
            flags = bytearray((len(ordered) + 7) // 8)
            for i, revision in enumerate(ordered):
                if revision in wanted:
                    flags[i // 8] |= 1 << (i % 8)
            self.send_header("X-Piano-Report-Stars", base64.b64encode(flags).decode("ascii"))

    def count_downloads(self, revisions):
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.executemany("""INSERT INTO map_download_counts VALUES (?,1)
                ON CONFLICT(map) DO UPDATE SET n=n+1""", ((revision,) for revision in set(revisions)))

    def reply(self, status, data):
        body = json.dumps(data, ensure_ascii=True, allow_nan=False).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        if self.path.startswith("/admin/") or urlsplit(self.path).path.endswith(("/submission-policy","/vote")):
            self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def upload_package(self):
        if not self.admin_login():
            return
        if self.headers.get("X-Piano-Admin") != "1" or self.headers.get_content_type() != "application/octet-stream":
            return self.reply(403, "Expected a dashboard package upload.")
        try:
            size = int(self.headers.get("Content-Length", 0))
            if not 0 < size <= 1024**3:
                return self.reply(413, "Choose a file up to 1 GiB.")
            selected = self.headers.get("X-Piano-Revision")
            if selected and not re.fullmatch(MAP, selected):
                return self.reply(400, "Invalid chart revision.")
            name = unquote(self.headers.get("X-Piano-Filename", ""))
            action = self.headers.get("X-Piano-Action", "attach" if selected else "publish")
            suffix = Path(name).suffix.lower()
            if packages.asset_name(name) != name or "/" in name or len(name) > 180:
                return self.reply(400, "Invalid filename.")
            if action not in ("rank", "replace", "attach", "publish") or bool(selected) != (action in ("attach", "replace")):
                return self.reply(400, "Invalid upload action.")
            if suffix == ".osu" and action in ("rank", "replace", "publish"):
                if size > LIMIT:
                    return self.reply(413, "A single difficulty file may be up to 16 MiB.")
                chart = self.rfile.read(size)
                if len(chart) != size:
                    return self.reply(400, "Incomplete chart upload.")
                with closing(sqlite3.connect(self.server.database)) as db, db:
                    db.execute("BEGIN IMMEDIATE")
                    if selected:
                        if not db.execute("SELECT 1 FROM chart_pp WHERE map=? AND native_ranked=1", (selected,)).fetchone():
                            raise ValueError("This revision is no longer ranked.")
                        apply_native_rank(db, selected, False)
                    revision = store_uploaded_chart(db, chart, ranked=action != "publish")
                    if action == "publish":
                        packages.ensure_download(db, revision)
                    available = db.execute("SELECT 1 FROM ranked_downloads WHERE map=?", (revision,)).fetchone()
                state = "ranked" if action != "publish" else "unranked"
                return self.reply(200, {"message": f"Song saved as {state}. " + ("Available in the song browser." if available else
                    "Attach its original OSZ to make it downloadable.")})
            if suffix != ".osz" or action == "replace":
                return self.reply(400, "Choose a native .osu chart or an .osz package." if action == "rank" else "Unexpected file type.")
            folder = self.server.song_packs
            folder.mkdir(parents=True, exist_ok=True)
            with tempfile.NamedTemporaryFile(dir=folder, suffix=".part", delete=False) as output:
                path = Path(output.name)
            try:
                with path.open("wb") as output:
                    remaining = size
                    while remaining:
                        block = self.rfile.read(min(remaining, 256 * 1024))
                        if not block:
                            return self.reply(400, "Incomplete package upload.")
                        output.write(block)
                        remaining -= len(block)
                if action in ("rank", "publish"):
                    packages.validate_pack(path)
                    with closing(sqlite3.connect(self.server.database)) as db, db:
                        db.execute("BEGIN IMMEDIATE")
                        ranked = action == "rank" if "X-Piano-Action" in self.headers else None
                        with ZipFile(path) as archive:
                            for entry in archive.infolist():
                                if entry.filename.lower().endswith(".osu"):
                                    store_uploaded_chart(db, archive.read(entry), ranked=ranked, with_media=True)
                        count = packages.install_package(db, path, include_unranked=True)
                        os.replace(path, folder / name)
                    if "X-Piano-Action" not in self.headers:
                        return self.reply(200, {})
                    return self.reply(200, {"message": f"Published {count} difficulties to the song browser."})
                with closing(sqlite3.connect(self.server.database)) as db, db:
                    packages.install_package(db, path, selected)
                return self.reply(200, {})
            finally:
                path.unlink(missing_ok=True)
        except (ValueError, KeyError, OSError, RuntimeError, EOFError, zlib.error) as error:
            return self.reply(400, str(error))

    def difficulty_vote(self, db, revision, user_id, value=None):
        if submission_policy(db, revision, self.server.song_packs) != "native":
            return self.reply(404, "This native difficulty is unavailable.")
        eligible = bool(db.execute("""SELECT 1 FROM score_accounts a JOIN scores s ON s.player=a.name COLLATE NOCASE
                                     WHERE a.user_id=? AND s.map=? LIMIT 1""", (user_id,revision)).fetchone())
        if value is not None:
            if not eligible:
                return self.reply(403, "Submit a score on this difficulty before voting.")
            db.execute("""INSERT INTO native_votes VALUES (?,?,?) ON CONFLICT(map,user_id)
                          DO UPDATE SET vote=excluded.vote""", (revision,user_id,value))
            db.commit()
        current = db.execute("SELECT vote FROM native_votes WHERE map=? AND user_id=?", (revision,user_id)).fetchone()
        return self.reply(200, dict(eligible=eligible, vote=current[0] if current else 0))

    def fill_missing_stars(self):
        if self.headers.get_content_type() != "application/json":
            return self.reply(415, "Expected application/json")
        try:
            size = int(self.headers.get("Content-Length", 0))
            if not 0 < size <= 16384:
                return self.reply(413, "Invalid rating batch size")
            ratings = json.loads(self.rfile.read(size))
            if not isinstance(ratings, dict) or not 1 <= len(ratings) <= 128:
                raise ValueError()
            for revision, stars in ratings.items():
                if not re.fullmatch(MAP, revision):
                    raise ValueError()
                number(stars, 0, 10000)
        except (ValueError, TypeError, RecursionError):
            return self.reply(400, "Invalid chart revisions or star ratings")
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("""UPDATE chart_pp SET stars=(SELECT value FROM json_each(?) WHERE key=chart_pp.map)
                WHERE stars IS NULL AND map IN (SELECT c.map """ + moderation.CATALOGUE + """
                AND v.state IS NULL AND c.map IN (SELECT key FROM json_each(?)))""",
                (json.dumps(ratings), json.dumps(sorted(song_packs.chart_revisions(self.server.song_packs))), json.dumps(ratings)))
        return self.reply(200, {})

    def do_POST(self):
        if self.path == "/admin/package" or (self.path == "/admin/data" and self.headers.get_content_type() == "application/octet-stream"):
            return self.upload_package()
        if self.path == "/admin/data":
            return self.admin_action()
        live = re.fullmatch(r"/v1/live/([a-f0-9]{32})", self.path)
        vote = re.fullmatch(f"/v1/maps/({MAP})/vote", self.path)
        if self.path == "/v1/native-maps/missing-stars":
            return self.fill_missing_stars()
        if not live and not vote and self.path not in ("/v1/scores", "/v1/players"):
            return self.reply(404, "Unknown endpoint")
        if self.headers.get_content_type() != "application/json":
            return self.reply(415, "Expected application/json")
        if not live:
            claimed_id = self.headers.get("X-Piano-User-Id", "")
            if not re.fullmatch(r"[1-9][0-9]{0,9}", claimed_id) or not 1 < int(claimed_id) < 2**31:
                return self.reply(401, "Sign in to lazer.")
            user_id = int(claimed_id)
            if self.path == "/v1/scores":
                with closing(sqlite3.connect(self.server.database)) as db:
                    if db.execute("SELECT 1 FROM upload_blocks WHERE user_id=?", (user_id,)).fetchone():
                        return self.reply(403, "Score submissions are blocked for this account.")
        try:
            size = int(self.headers.get("Content-Length", 0))
            max_size = LIMIT + 4 * ((LIMIT + 2) // 3) if self.path == "/v1/scores" else LIMIT
            if vote:
                max_size = 256
            if live:
                max_size = 128 * 1024
            if not 0 < size <= max_size:
                return self.reply(413, "Invalid payload size")
            body = self.rfile.read(size)
            self.received = len(body)
            score = json.loads(body)
            if vote:
                value = score["vote"]
                if type(value) is not int or value not in (-1,1):
                    return self.reply(400, "Choose an upvote or a downvote.")
                with closing(sqlite3.connect(self.server.database)) as db, db:
                    db.execute("BEGIN IMMEDIATE")
                    return self.difficulty_vote(db, vote[1].lower(), user_id, value)
            if live:
                self.live_presence = isinstance(score, dict) and score.get("frames") == []
                token = self.headers.get("Authorization", "").removeprefix("Bearer ")
                return self.reply(*self.server.live.publish(live[1], token, score))
            name = score["player"]
            require(isinstance(name, str) and name.strip() and len(name) <= 128)
            country = self.headers.get("X-Piano-Country", "")
            require(not country or re.fullmatch("[A-Z]{2}", country))
            if "userId" in score and (type(score["userId"]) is not int or score["userId"] != user_id):
                return self.reply(403, "Mismatched account ID.")
            if self.path == "/v1/players":
                with closing(sqlite3.connect(self.server.database)) as db, db:
                    db.execute("BEGIN IMMEDIATE")
                    owner = account_owner(db, user_id, name)
                    if owner is None:
                        return self.reply(409, "Name is reserved.")
                    score.update(player=owner, userId=user_id)
                    store_player(db, score)
                return self.reply(200, {})
            attachment = score.pop("replay", None)
            compact = "keyCount" in score
            base_pp, validated_total = validate(score)
            if attachment is not None:
                require(compact and "replayKey" in score and isinstance(attachment, dict))
                flags = {"middleKeyOnRight", "preferWhiteKeys", "spaceRepeats"}
                require(attachment.keys() <= flags | {"pitches", "frames"})
                require(all(type(attachment[k]) is bool for k in flags & attachment.keys()))
                validate_replay(attachment)
                require(all(frame.keys() == {"time", "lanes"} for frame in attachment["frames"]))
                require(len(attachment["pitches"]) == score["keyCount"])
                require(abs(elapsed_ms(attachment) - score["elapsedMs"]) < .001)
            reported = score.get("sourceRanked")
            require(reported is None or type(reported) is bool)
            loved = score.get("sourceLoved", False)
            require(type(loved) is bool)
            online_id = score.get("sourceOnlineId")
            require(online_id is None or type(online_id) is int)
            if loved:
                require(online_id is not None and online_id > 0 and score.get("native") is not True)
                reported = True
            encoded = score.pop("chart", None)
            chart = None
            if encoded is not None:
                require(isinstance(encoded, str) and len(encoded) <= 4 * ((LIMIT + 2) // 3))
                chart = base64.b64decode(encoded, validate=True)
                require(0 < len(chart) <= LIMIT and hashlib.sha256(chart).hexdigest() == score["map"].lower())
            if size - (len(encoded) if encoded else 0) > LIMIT:
                return self.reply(413, "Score exceeds size limit")
        except (ValueError, IndexError, TypeError, KeyError, AttributeError, OverflowError, RecursionError):
            return self.reply(400, "Invalid score or replay")
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("BEGIN IMMEDIATE")
            if db.execute("SELECT 1 FROM upload_blocks WHERE user_id=?", (user_id,)).fetchone():
                return self.reply(403, "Score submissions are blocked for this account.")
            if db.execute("SELECT 1 FROM purged_scores WHERE id=?", (score["id"],)).fetchone():
                return self.reply(409, "Score was purged.")
            owner = account_owner(db, user_id, name)
            if owner is None:
                return self.reply(409, "Name is reserved.")
            score["player"] = owner
            # Bind the optional second POST to the exact summary and its private random nonce.
            # Only the fingerprint persists. Never include the nonce in public replay data.
            signature = moderation.fingerprint([user_id, score]) if compact else None
            score["total"] = validated_total
            existing = db.execute("SELECT replay,fingerprint FROM scores WHERE id=?", (score["id"],)).fetchone()
            if compact and existing:
                if existing[1] != signature:
                    return self.reply(409, "Score ID already in use")
                eligible = not existing[0] and "replayKey" in score and in_top_50(db, score)
                if attachment and eligible:
                    public = {k: score[k] for k in ("id","map","player","total","accuracy","combo","date","modsJson","hits","stars")}
                    if "unmodifiedTotal" in score and any(m["acronym"] == "PC" for m in json.loads(score["modsJson"])):
                        public["unmodifiedTotal"] = score["unmodifiedTotal"]
                    public.update(attachment)
                    blob = zlib.compress(json.dumps(public, separators=(",", ":")).encode())
                    db.execute("UPDATE scores SET replay=? WHERE id=?", (blob, score["id"]))
                pp = db.execute("SELECT pp FROM scores WHERE id=?", (score["id"],)).fetchone()[0]
                return self.reply(200, dict(pp=pp, needsReplay=eligible and not attachment))
            if attachment is not None:
                return self.reply(409, "Submit a score summary first.")
            if existing and (json.loads(zlib.decompress(existing[0])) != score if existing[0]
                             else existing[1] != moderation.fingerprint(score)):
                return self.reply(409, "Score ID already in use")
            revision = score["map"].lower()
            policy = submission_policy(db, revision, self.server.song_packs, loved)
            if policy != "native" and "sourceOnlineId" in score and (online_id is None or online_id <= 0):
                return self.reply(403, "Unsubmitted conversions do not accept scores.")
            if policy == "loved":
                moderation.update_ranked_revision(db, revision, True)
                db.execute("UPDATE chart_pp SET status_source='Loved · Community report' WHERE map=?", (revision,))
                policy = "ranked"
            if policy not in ("native","ranked"):
                convertible = (describe_chart(chart)[2] is not None if chart is not None else
                               db.execute("SELECT 1 FROM chart_pp JOIN charts USING(map) WHERE map=? AND checksum IS NOT NULL",
                                          (revision,)).fetchone())
                if policy != "unseen" or reported is not True or not convertible:
                    if policy == "unranked" and reported is True:
                        moderation.record_rank_report(db, revision, user_id, reported)
                    return self.reply(403, "Score submissions are disabled for this revision.")
            if policy == "ranked" and reported is False:
                moderation.record_rank_report(db, revision, user_id, reported)
                return self.reply(403, "Unranked conversions do not accept scores.")
            store_player(db, dict(player=owner, country=country, userId=user_id))
            map_hash = score["map"].lower()
            new_chart = chart is not None and not db.execute("SELECT 1 FROM charts WHERE map=?", (map_hash,)).fetchone()
            if new_chart:
                db.execute("INSERT INTO charts(map, content) VALUES (?, ?)", (map_hash, zlib.compress(chart)))
                register_chart(db, map_hash, chart)
            if (not existing or new_chart) and not json.loads(score["modsJson"] or "[]"):
                db.execute("UPDATE chart_pp SET stars=? WHERE map=? AND identity IS NOT NULL", (score["stars"], map_hash))
            if not existing or new_chart:
                moderation.record_rank_report(db, map_hash, user_id, reported)
            factors = db.execute("SELECT native_factor * native_ranked,ranked FROM chart_pp WHERE map=?", (map_hash,)).fetchone()
            native, ranked = factors or (0, 0)
            convert_factor = key_factor(score["keyCount"] if compact else len(score["pitches"]))
            replay_blob = b"" if compact else zlib.compress(json.dumps(score, separators=(",", ":")).encode())
            pp = base_pp * (native + CONVERSION_MULTIPLIER * ranked * convert_factor)
            if existing:
                if not existing[0] and in_top_50(db, score):
                    db.execute("UPDATE scores SET replay=? WHERE id=?", (replay_blob, score["id"]))
                pp = db.execute("SELECT pp FROM scores WHERE id=?", (score["id"],)).fetchone()[0]
            else:
                db.execute("""INSERT INTO scores(id,map,player,total,accuracy,pp,replay,summary,base_pp,convert_factor,play_ms,fingerprint)
                              VALUES (?,?,?,?,?,?,?,?,?,?,?,?)""",
                           (score["id"], map_hash, score["player"], score["total"], score["accuracy"], pp,
                            replay_blob, summary(score), base_pp, convert_factor, play_time_ms(score), signature))
                moderation.prune(db, map_hash)
                award_medals(db, score["player"], score["id"])
                snapshot_ranks(db)
            result = {"pp": pp}
            if compact:
                result["needsReplay"] = "replayKey" in score and in_top_50(db, score)
        self.reply(200, result)

    def gameplay_preview(self, filename):
        with Path(__file__).with_name(filename).open("rb") as video:
            size = os.fstat(video.fileno()).st_size
            start, end = 0, size - 1
            requested = self.headers.get("Range", "")
            match = re.fullmatch(r"bytes=([0-9]{0,18})-([0-9]{0,18})", requested)
            partial = bool(match and any(match.groups()))
            if partial:
                first, last = match.groups()
                if first:
                    start = int(first)
                    if last:
                        end = min(int(last), end)
                else:
                    start = max(0, size - int(last))
                if start > end:
                    self.send_response(416)
                    self.send_header("Content-Range", f"bytes */{size}")
                    self.send_header("Content-Length", "0")
                    self.end_headers()
                    return
            self.send_response(206 if partial else 200)
            self.send_header("Content-Type", "video/mp4")
            self.send_header("Accept-Ranges", "bytes")
            if partial:
                self.send_header("Content-Range", f"bytes {start}-{end}/{size}")
            remaining = end - start + 1
            self.send_header("Content-Length", str(remaining))
            self.end_headers()
            video.seek(start)
            try:
                while remaining:
                    chunk = video.read(min(remaining, 256 * 1024))
                    if not chunk:
                        break
                    self.wfile.write(chunk)
                    remaining -= len(chunk)
            except (BrokenPipeError, ConnectionResetError):
                pass

    def do_GET(self):
        url = urlsplit(self.path)
        if url.path == "/discord":
            self.send_response(302)
            self.send_header("Location", DISCORD_INVITE)
            self.send_header("Cache-Control", "no-store")
            self.send_header("Referrer-Policy", "no-referrer")
            self.send_header("Content-Length", "0")
            self.end_headers()
            return
        if match := re.fullmatch(f"/v1/maps/({MAP})/vote", url.path):
            user = self.headers.get("X-Piano-User-Id", "")
            if not re.fullmatch(r"[1-9][0-9]{0,9}",user) or not 1 < int(user) < 2**31:
                return self.reply(401, "Sign in to lazer.")
            with closing(sqlite3.connect(self.server.database)) as db:
                return self.difficulty_vote(db, match[1].lower(), int(user))
        if match := re.fullmatch(r"/v1/maps/([0-9a-f]{64})/submission-policy", url.path):
            with closing(sqlite3.connect(self.server.database)) as db:
                query = parse_qs(url.query)
                policy = submission_policy(db, match[1], self.server.song_packs, query.get("source") == ["loved"])
                if query.get("details") == ["1"]:
                    missing = policy in ("unseen", "loved", "ranked", "native") and not db.execute(
                        "SELECT 1 FROM charts WHERE map=?", (match[1],)).fetchone()
                    details = dict(policy=policy, needsChart=missing)
                    if query.get("training") == ["1"]:
                        details["trainingScores"] = True
                        details["rankedGuides"] = True
                        details["pedalChallenge"] = True
                    return self.reply(200, details)
                return self.reply(200, policy)
        if url.path in ("/v1/osu-piano-intro.mp4", "/v1/turkish-march.mp4"):
            return self.gameplay_preview(Path(url.path).name)
        if url.path in ("/v1/site-icon.png", "/v1/country-flags.webp", "/v1/piano-hall.webp", "/v1/piano-preview.webp",
                        "/v1/feature-song-select.webp", "/v1/feature-rankings.webp", "/v1/turkish-march.webp",
                        "/v1/layout-midi.webp", "/v1/layout-circles.webp", "/v1/layout-rectangles.webp"):
            filename = "piano-icon.png" if url.path.endswith(".png") else Path(url.path).name
            body = Path(__file__).with_name(filename).read_bytes()
            self.send_response(200)
            self.send_header("Content-Type", "image/png" if filename.endswith(".png") else "image/webp")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)
            return
        if url.path in ("/v1/releases", "/v1/releases/latest"):
            try:
                channel = parse_qs(url.query).get("channel", ["stable"])[0]
                if channel not in ("stable", "beta"):
                    return self.reply(400, "Unknown release channel.")
                catalog = releases.catalogue()
                return self.reply(200, catalog if url.path == "/v1/releases" else
                                  {"latest": catalog["beta" if channel == "beta" else "latest"]})
            except OSError as error:
                return self.reply(503, str(error))
        if url.path == "/v1/song-packs":
            library = parse_qs(url.query).get("library") == ["1"]
            rows = [pack for revision, path, size in song_packs.files(self.server.song_packs)
                    if (pack := song_packs.describe(path, revision, size))]
            with closing(sqlite3.connect(self.server.database)) as db:
                blocked = {row[0] for row in db.execute("SELECT map FROM map_visibility")}
                members = {revision for pack in rows for revision in pack["revisions"]}
                rows = [pack for pack in rows if blocked.isdisjoint(pack["revisions"])]
                covered = {revision for pack in rows for revision in pack["revisions"]}
                rows = [{key: value for key, value in pack.items() if key != "revisions" and (library or key != "charts")} for pack in rows]
                for revision, title, difficulty, size, digest in db.execute(
                        "SELECT c.map,l.title,l.difficulty,length(d.osz),d.osz_sha256 " + moderation.CATALOGUE +
                        " AND v.state IS NULL AND d.map IS NOT NULL ORDER BY l.title,l.difficulty", (json.dumps(sorted(members)),)):
                    if revision in covered:
                        continue
                    entry = dict(title=title or "Piano chart", songs=[difficulty or title or "Piano chart"],
                                 keys=[], size=size, sha256=digest, download=f"song-packs/{revision}.osz")
                    if library:
                        blob, = db.execute("SELECT content FROM charts WHERE map=?", (revision,)).fetchone()
                        chart = song_packs.chart_details(zlib.decompress(blob))
                        entry.update(keys=[chart["keys"]], charts=[chart])
                    rows.append(entry)
            return self.reply(200, rows)
        if match := re.fullmatch(r"/v1/song-packs/([0-9a-f]{64})\.osz", url.path):
            for revision, path, size in song_packs.files(self.server.song_packs):
                if revision != match[1]:
                    continue
                pack = song_packs.describe(path, revision, size)
                if not pack:
                    continue
                with closing(sqlite3.connect(self.server.database)) as db:
                    if db.execute("SELECT 1 FROM map_visibility WHERE map IN (SELECT value FROM json_each(?)) LIMIT 1",
                                  (json.dumps(pack["revisions"]),)).fetchone():
                        break
                try:
                    stream = path.open("rb")
                except FileNotFoundError:
                    break
                with stream:
                    if song_packs.revision_id(path, os.fstat(stream.fileno())) != revision:
                        break
                    self.send_response(200)
                    self.send_header("Content-Type", "application/octet-stream")
                    self.send_header("Content-Length", str(size))
                    self.request_download_stars(pack["revisions"])
                    self.send_header("Cache-Control", "no-store")
                    self.end_headers()
                    try:
                        shutil.copyfileobj(stream, self.wfile, 256 * 1024)
                    except (BrokenPipeError, ConnectionResetError):
                        return
                    self.count_downloads(pack["revisions"])
                return

        if url.path == "/v1/native-maps/missing-stars":
            with closing(sqlite3.connect(self.server.database)) as db:
                rows = db.execute("SELECT c.map " + moderation.CATALOGUE + " AND v.state IS NULL AND c.stars IS NULL",
                                  (json.dumps(sorted(song_packs.chart_revisions(self.server.song_packs))),))
                return self.reply(200, [revision for revision, in rows])
        if url.path == "/v1/native-maps":
            query = parse_qs(url.query)
            try:
                if query.get("group") == ["sets"]:
                    with closing(sqlite3.connect(self.server.database)) as db:
                        return self.reply(200, song_packs.catalogue_sets(db, self.server.song_packs, query))
                page = int(query.get("page", ["1"])[0])
                search = query.get("search", [""])[0]
                scope = query.get("status", [""])[0]
                low = float(query["min"][0]) if "min" in query else None
                high = float(query["max"][0]) if "max" in query else None
                if (not 1 <= page <= 1000000 or len(search) > 128 or scope not in ("", "ranked", "unranked")
                        or any(not 0 <= n <= 10000 for n in (low, high) if n is not None)
                        or low is not None and high is not None and low > high):
                    raise ValueError()
                with closing(sqlite3.connect(self.server.database)) as db:
                    highest, = db.execute("SELECT max(stars) FROM chart_pp WHERE identity IS NOT NULL").fetchone()
                    rows = db.execute("""SELECT c.map,l.title,l.artist,l.difficulty,d.origin,c.native_ranked,round(c.stars,2)
                        """ + moderation.CATALOGUE + """ AND v.state IS NULL
                        AND (?='' OR c.native_ranked=?) AND (? IS NULL OR round(c.stars,2)>=?) AND (? IS NULL OR round(c.stars,2)<=?)
                        AND instr(lower(coalesce(l.title,'')||' '||coalesce(l.artist,'')||' '||
                            CASE WHEN instr(l.difficulty,' · ') THEN substr(l.difficulty,instr(l.difficulty,' · ')+3) ELSE '' END),lower(?))
                        ORDER BY l.title COLLATE NOCASE,l.difficulty,c.map LIMIT 26 OFFSET ?""",
                        (json.dumps(sorted(song_packs.chart_revisions(self.server.song_packs))),
                         scope, scope == "ranked", low, low, high, high, search, (page-1)*25)).fetchall()
                    players = song_packs.player_counts(db, self.server.song_packs, rows[:25])
                    votes = {revision: [up, down] for revision, up, down in db.execute(
                        """SELECT map,sum(vote=1),sum(vote=-1) FROM native_votes
                           WHERE map IN (SELECT value FROM json_each(?)) GROUP BY map""",
                        (json.dumps([r[0] for r in rows[:25]]),))}
                return self.reply(200, dict(rows=rows[:25], more=len(rows)>25, highestStars=highest, players=players, votes=votes))
            except ValueError:
                return self.reply(400, "Invalid map filters.")
        if url.path == "/v1/ranked-maps/revisions":
            with closing(sqlite3.connect(self.server.database)) as db:
                rows = db.execute("""SELECT map FROM chart_pp WHERE identity IS NOT NULL AND native_ranked=1
                    AND map NOT IN (SELECT map FROM map_visibility) ORDER BY map""")
                return self.reply(200, [revision for revision, in rows])
        if url.path == "/v1/ranked-maps":
            query = parse_qs(url.query)
            try:
                page = int(query.get("page", ["1"])[0])
                search = query.get("search", [""])[0]
                if not 1 <= page <= 1000000 or len(search) > 128:
                    raise ValueError()
                with closing(sqlite3.connect(self.server.database)) as db:
                    rows = db.execute("""SELECT c.map,l.title,l.artist,l.difficulty,d.origin
                        FROM chart_pp c LEFT JOIN chart_labels l USING(map) LEFT JOIN ranked_downloads d USING(map)
                        WHERE c.native_ranked=1 AND c.map NOT IN (SELECT map FROM map_visibility) AND instr(lower(coalesce(title,'')||' '||coalesce(artist,'')||' '||coalesce(difficulty,'')),lower(?))
                        ORDER BY title COLLATE NOCASE,difficulty COLLATE NOCASE,c.map LIMIT 26 OFFSET ?""", (search,(page-1)*25)).fetchall()
                return self.reply(200, dict(rows=rows[:25],more=len(rows)>25))
            except ValueError:
                return self.reply(400, "Invalid page or search.")
        download = re.fullmatch(r"/v1/(ranked-maps|song-packs)/([0-9a-f]{64})\.osz", url.path)
        if download:
            with closing(sqlite3.connect(self.server.database)) as db:
                package = db.execute("""SELECT osz,title,difficulty FROM ranked_downloads JOIN chart_pp USING(map) LEFT JOIN chart_labels USING(map)
                                        WHERE map=? AND map NOT IN (SELECT map FROM map_visibility) AND (native_ranked=1 OR (?='song-packs' AND (origin != 'Song pack'
                                            OR map IN (SELECT map FROM published_charts) OR ?)))""",
                                     (download[2], download[1], download[1] == "song-packs" and
                                      download[2] in song_packs.chart_revisions(self.server.song_packs))).fetchone()
            if not package:
                return self.reply(404, "Package unavailable. Refresh the song list.")
            self.send_response(200)
            self.send_header("Content-Type", "application/octet-stream")
            name = " - ".join(filter(None, package[1:])) or download[2][:12]
            name = re.sub(r'[^\w .()-]', "_", name)[:130] + ".osz"
            self.send_header("Content-Disposition", f"""attachment; filename="osu-piano-{download[2][:12]}.osz"; filename*=UTF-8''{quote(name)}""")
            self.send_header("Cache-Control", "no-store")
            self.request_download_stars([download[2]])
            self.send_header("Content-Length", str(len(package[0])))
            self.end_headers()
            try:
                self.wfile.write(package[0])
            except (BrokenPipeError, ConnectionResetError):
                return
            self.count_downloads([download[2]])
            return
        if url.path == "/v1/health":
            return self.reply(200, True)
        if url.path in PUBLIC_PAGES or url.path in ("/privacy", "/admin", "/admin/data", "/v1/favicon.svg", "/playfield.webp", "/piano.css", "/piano.js", "/v1/rankings"):
            return self.website(url)
        if match := re.fullmatch(r"/v1/live/users/([0-9]{1,10})", self.path):
            return self.reply(200, self.server.live.lookup(int(match[1])))
        if match := re.fullmatch(r"/v1/live/([a-f0-9]{32})(?:\?after=([0-9]{1,10}))?", self.path):
            return self.reply(*self.server.live.read(match[1], int(match[2]) if match[2] else None))
        with closing(sqlite3.connect(self.server.database)) as db:
            url = urlsplit(self.path)
            if match := re.fullmatch(r"/v1/players/([^/]+)/stats", url.path):
                db.execute("BEGIN")
                return self.reply(200, profile_stats(db, moderation.public_owner(db, unquote(match[1]))))
            if match := re.fullmatch(r"/v1/players/([^/]+)/medals", url.path):
                return self.reply(200, player_medals(db, moderation.public_owner(db, unquote(match[1]))))
            if match := re.fullmatch(r"/v1/players/([^/]+)/rank", url.path):
                return self.reply(200, profile(db, moderation.public_owner(db, unquote(match[1]))))
            if match := re.fullmatch(f"/v1/maps/({MAP})/scores(?:/(friends|team))?", url.path):
                db.row_factory = sqlite3.Row
                filters = []
                args = [match[1].lower()]
                query = parse_qs(url.query, keep_blank_values=True)
                if match[2] == "friends":
                    # IDs are scoped to this request and kept out of HTTP request-line logs.
                    roster = self.headers.get("X-Piano-Player-Ids", "")
                    if roster and not re.fullmatch(r"[1-9][0-9]{0,9}(?:,[1-9][0-9]{0,9})*", roster):
                        return self.reply(400, "Invalid friend list")
                    filters.append("aliases.owner IS NULL")
                    filters.append("user_id IN (SELECT value FROM json_each(?))")
                    args.append(json.dumps([int(item) for item in roster.split(",") if item]))
                elif match[2] == "team":
                    team = query.get("teamId", [""])[0]
                    if not re.fullmatch(r"[1-9][0-9]{0,9}", team):
                        return self.reply(400, "Expected a team ID")
                    filters.append("aliases.owner IS NULL")
                    filters.append("team_id=?")
                    args.append(int(team))
                if "country" in query:
                    filters.append("country=? AND country != ''")
                    args.append(query["country"][0])
                if "mods" in query:
                    filters.append("""(SELECT coalesce(group_concat(acronym, ','), '') FROM
                                   (SELECT json_extract(value,'$.acronym') AS acronym FROM
                                    json_each(coalesce(nullif(json_extract(summary,'$.modsJson'),''),'[]'))
                                    ORDER BY acronym)) = ?""")
                    args.append(query["mods"][0])
                winners = moderation.leaderboard_ids(filters)
                rows = db.execute(f"""SELECT id, coalesce(alias,player) AS player, total, accuracy, pp, summary, country,
                                  CASE WHEN alias IS NULL THEN user_id END AS userId, length(replay)>0 AS hasReplay,
                                  (SELECT color FROM name_colors WHERE name_colors.player=scores.player) AS nameColor
                                  FROM scores LEFT JOIN players ON players.name=scores.player LEFT JOIN aliases ON owner=scores.player
                                  WHERE id IN ({winners}) ORDER BY total DESC, accuracy DESC, id""", args)
                entries = []
                for row in rows:
                    entry = dict(row)
                    entry["hasReplay"] = bool(entry["hasReplay"])
                    entry.update(json.loads(entry.pop("summary")))
                    entries.append(entry)
                return self.reply(200, entries)
            if match := re.fullmatch(r"/v1/replays/([0-9a-fA-F-]{36})", self.path):
                row = db.execute("SELECT replay,alias FROM scores LEFT JOIN aliases ON owner=player WHERE id=? AND length(replay)>0", (match[1],)).fetchone()
                if row:
                    replay = json.loads(zlib.decompress(row[0]))
                    if row[1]:
                        fields = ("id","map","total","accuracy","combo","date","modsJson","pitches","hits","frames",
                                  "stars","middleKeyOnRight","preferWhiteKeys","spaceRepeats","unmodifiedTotal")
                        replay = {key: replay[key] for key in fields if key in replay}
                        replay["player"] = row[1]
                    return self.reply(200, replay)
        self.reply(404, "Not found")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--database", type=Path)
    parser.add_argument("--song-packs", type=Path, help="Published OSZ directory (default: song-packs beside database)")
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=42780)
    admin = parser.add_mutually_exclusive_group()
    admin.add_argument("--list-native", action="store_true", help="List stored native difficulties, hashes and rank status")
    admin.add_argument("--rank-native", metavar="FILE_OR_SHA256", help="Award PP for this native revision")
    admin.add_argument("--unrank-native", metavar="FILE_OR_SHA256", help="Remove PP for this native revision")
    admin.add_argument("--attach-osz", type=Path, help="Publish original media for matching ranked revisions in an OSZ")
    args = parser.parse_args()
    if args.database is None:
        args.database = Path.home() / ".local/share/Osu-Piano/scores.sqlite3"
    args.database.parent.mkdir(parents=True, exist_ok=True)
    initialise(args.database)
    if args.attach_osz:
        with closing(sqlite3.connect(args.database)) as db, db:
            print("Published revisions:", packages.install_package(db, args.attach_osz))
        raise SystemExit(0)
    if args.list_native or args.rank_native or args.unrank_native:
        try:
            with closing(sqlite3.connect(args.database)) as db, db:
                if args.list_native:
                    list_native(db)
                else:
                    ranked = args.rank_native is not None
                    revision = set_native_rank(db, args.rank_native or args.unrank_native, ranked)
            if not args.list_native:
                print("Ranked" if ranked else "Unranked", revision)
        except (ValueError, OSError, sqlite3.Error) as error:
            parser.exit(1, f"{error}\n")
        raise SystemExit(0)
    with PianoHTTPServer((args.host, args.port), Handler) as server:
        server.monitor = Monitor(args.database)
        server.live = LiveSessions()
        server.song_packs = args.song_packs or args.database.parent / "song-packs"
        index_existing_packs(args.database, server.song_packs)
        server.database = args.database
        print(f"osu!piano at http://{args.host}:{args.port} · {args.database}", flush=True)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass
        finally:
            server.monitor.stop.set()
            server.monitor.thread.join()
