"""Transactional moderation and per-beatmap replay retention."""
import hashlib
import json
import re
import zlib

from piano_pp import BEST_SCORE_ORDER, CHART_POSITION, CONVERSION_MULTIPLIER, award_medals, award_ranked_chart_medals

USERS = "SELECT name FROM players UNION SELECT player COLLATE NOCASE FROM scores UNION SELECT name FROM score_accounts"


def fingerprint(score):
    return hashlib.sha256(json.dumps(score, sort_keys=True, separators=(",", ":")).encode()).digest()


def leaderboard_ids(filters=()):
    # Filter before picking personal bests, then apply the global limit to distinct players.
    where = " AND ".join(("map=?", *filters))
    joins = "" if not filters else """
        LEFT JOIN players ON players.name=scores.player LEFT JOIN aliases ON owner=scores.player"""
    return f"""SELECT id FROM (
        SELECT id,total,accuracy,row_number() OVER (
            PARTITION BY scores.player COLLATE NOCASE ORDER BY {BEST_SCORE_ORDER}) AS position
        FROM scores {joins} WHERE {where})
        WHERE position=1 ORDER BY total DESC,accuracy DESC,id LIMIT 50"""


def prune(db, beatmap):
    # At most 51 retained entries per map during normal uploads. Never load
    # all legacy replay blobs into memory during migration.
    while True:
        victims = db.execute(f"""SELECT id,fingerprint FROM scores WHERE map=? AND length(replay)>0 AND id NOT IN
            ({leaderboard_ids()})
            LIMIT 100""", (beatmap, beatmap)).fetchall()
        if not victims:
            break
        for score_id, signature in victims:
            if signature is None:
                blob, = db.execute("SELECT replay FROM scores WHERE id=?", (score_id,)).fetchone()
                signature = fingerprint(json.loads(zlib.decompress(blob)))
            db.execute("UPDATE scores SET replay=x'',fingerprint=? WHERE id=?", (signature, score_id))


def initialise_moderation(db):
    db.execute("""CREATE TABLE IF NOT EXISTS score_accounts (
        user_id INTEGER PRIMARY KEY, name TEXT UNIQUE COLLATE NOCASE NOT NULL)""")
    if db.execute("SELECT 1 FROM sqlite_master WHERE type='table' AND name='upload_accounts'").fetchone():
        db.execute("INSERT OR IGNORE INTO score_accounts SELECT user_id,name FROM upload_accounts")
        db.execute("DROP TABLE upload_accounts")
    db.execute("DROP TABLE IF EXISTS oauth_states")
    db.execute("""INSERT OR IGNORE INTO score_accounts SELECT user_id,name FROM players
                  WHERE user_id>1 ORDER BY user_id,name""")
    if "status_source" not in {row[1] for row in db.execute("PRAGMA table_info(chart_pp)")}:
        db.execute("ALTER TABLE chart_pp ADD COLUMN status_source TEXT")
        # The previous worker persisted a status or retry deadline in next_check.
        db.execute("""UPDATE chart_pp SET status_source='Previous server status'
                      WHERE checksum IS NOT NULL AND (ranked=1 OR next_check>0)""")
    db.execute("""CREATE TABLE IF NOT EXISTS rank_warnings (
        id INTEGER PRIMARY KEY, map TEXT NOT NULL, reporter INTEGER NOT NULL, reported INTEGER NOT NULL,
        reports INTEGER NOT NULL DEFAULT 1, last_seen TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
        resolved INTEGER NOT NULL DEFAULT 0)""")
    db.execute("""CREATE UNIQUE INDEX IF NOT EXISTS open_rank_warning ON rank_warnings(map,reporter)
                  WHERE resolved=0""")
    db.execute("CREATE INDEX IF NOT EXISTS reporter_history ON rank_warnings(reporter,map)")
    db.execute("CREATE TABLE IF NOT EXISTS upload_blocks(user_id INTEGER PRIMARY KEY)")
    db.execute("""CREATE TABLE IF NOT EXISTS name_colors (
        player TEXT PRIMARY KEY COLLATE NOCASE, color TEXT NOT NULL)""")
    db.execute("""CREATE TABLE IF NOT EXISTS aliases (
        owner TEXT PRIMARY KEY COLLATE NOCASE, alias TEXT NOT NULL UNIQUE COLLATE NOCASE)""")
    db.execute("""CREATE TABLE IF NOT EXISTS score_only_review (
        map TEXT PRIMARY KEY, state TEXT NOT NULL CHECK(state IN ('excluded','blacklisted')))""")
    db.execute("CREATE TABLE IF NOT EXISTS purged_scores (id TEXT PRIMARY KEY)")
    db.execute("CREATE INDEX IF NOT EXISTS retained_replays ON scores(map) WHERE length(replay)>0")
    legacy = "fingerprint" not in {row[1] for row in db.execute("PRAGMA table_info(scores)")}
    if legacy:
        db.execute("ALTER TABLE scores ADD COLUMN fingerprint BLOB")
    version = db.execute("PRAGMA user_version").fetchone()[0]
    if legacy or version < 5:
        for beatmap, in db.execute("SELECT DISTINCT map FROM scores WHERE length(replay)>0").fetchall():
            prune(db, beatmap)
        if version < 5:
            db.execute("DROP INDEX IF EXISTS ranking")  # Superseded by chart_bests.
            db.execute("PRAGMA user_version=5")


def update_ranked_revision(db, map_hash, ranked):
    previously_ranked, = db.execute("SELECT ranked FROM chart_pp WHERE map=?", (map_hash,)).fetchone()
    db.execute("UPDATE chart_pp SET ranked=? WHERE map=?", (ranked, map_hash))
    db.execute("UPDATE scores SET pp=base_pp * convert_factor * ? WHERE map=?", (CONVERSION_MULTIPLIER if ranked else 0, map_hash))

    # Changing PP can change the winner of a score and accuracy tie.
    if ranked != previously_ranked:
        prune(db, map_hash)
    if ranked and not previously_ranked:
        award_ranked_chart_medals(db, map_hash)


def record_rank_report(db, revision, reporter, reported):
    if reported is None:
        return
    row = db.execute("""SELECT ranked,status_source FROM chart_pp
                        WHERE map=? AND checksum IS NOT NULL""", (revision,)).fetchone()
    if row is None:
        return
    ranked, source = row
    if source is None:
        db.execute("UPDATE chart_pp SET status_source='Community report' WHERE map=?", (revision,))
        if ranked != reported:
            update_ranked_revision(db, revision, reported)
    elif ranked != reported:
        db.execute("""INSERT INTO rank_warnings(map,reporter,reported) VALUES(?,?,?)
                      ON CONFLICT(map,reporter) WHERE resolved=0 DO UPDATE SET
                      reports=reports+1,last_seen=CURRENT_TIMESTAMP""", (revision, reporter, reported))


def review_warning(db, warning_id, accept):
    row = db.execute("SELECT map,reported FROM rank_warnings WHERE id=? AND resolved=0", (warning_id,)).fetchone()
    if not row:
        raise ValueError("This warning has already been reviewed.")
    revision, reported = row
    if accept:
        update_ranked_revision(db, revision, reported)
        db.execute("UPDATE chart_pp SET status_source='Admin review' WHERE map=?", (revision,))
        db.execute("UPDATE rank_warnings SET resolved=1 WHERE map=? AND resolved=0", (revision,))
    else:
        db.execute("UPDATE rank_warnings SET resolved=1 WHERE id=?", (warning_id,))



def counts(db):
    scores, = db.execute("SELECT count(*) FROM scores").fetchone()
    replays, = db.execute("SELECT count(*) FROM scores WHERE length(replay)>0").fetchone()
    users, = db.execute(f"SELECT count(*) FROM ({USERS})").fetchone()
    return dict(scores=scores, users=users, replays=replays)


# Both catalogues use the same publication evidence. Receiving a chart with a score is insufficient.
CATALOGUE = """FROM chart_pp c LEFT JOIN chart_labels l USING(map)
    LEFT JOIN ranked_downloads d USING(map) LEFT JOIN map_visibility v USING(map)
    WHERE c.identity IS NOT NULL AND coalesce(v.state,'public') != 'deleted'
    AND (c.native_ranked OR d.origin != 'Song pack' OR c.map IN (SELECT value FROM json_each(?))
         OR c.map IN (SELECT map FROM published_charts) OR v.state='hidden')"""


SCORE_ONLY = """FROM (SELECT map FROM scores UNION SELECT map FROM score_only_review) u
    LEFT JOIN chart_labels l USING(map) LEFT JOIN score_only_review r USING(map)
    WHERE u.map NOT IN (SELECT map FROM map_visibility) AND u.map NOT IN (SELECT c.map """ + CATALOGUE + """)"""


def review_score_upload(db, action, revision, pack_revisions):
    row = db.execute("SELECT r.state " + SCORE_ONLY + " AND u.map=?",
                     (json.dumps(sorted(pack_revisions)), revision)).fetchone()
    if not row:
        # A previously blacklisted upload can later be published. Keep its block reversible.
        if action == "restore-upload" and db.execute("DELETE FROM score_only_review WHERE map=?", (revision,)).rowcount:
            return
        raise ValueError("This revision is no longer a score-only upload.")
    if action == "restore-upload":
        db.execute("DELETE FROM score_only_review WHERE map=?", (revision,))
    elif action in ("exclude-upload", "blacklist-upload"):
        state = "excluded" if action == "exclude-upload" else "blacklisted"
        db.execute("INSERT OR REPLACE INTO score_only_review VALUES (?,?)", (revision,state))
    elif action == "delete-upload":
        owners = db.execute("SELECT DISTINCT player FROM scores WHERE map=?", (revision,)).fetchall()
        db.execute("INSERT OR IGNORE INTO purged_scores SELECT id FROM scores WHERE map=?", (revision,))
        db.execute("DELETE FROM scores WHERE map=?", (revision,))
        db.execute("DELETE FROM charts WHERE map=?", (revision,))
        if row[0] != "blacklisted":
            db.execute("DELETE FROM score_only_review WHERE map=?", (revision,))
        for owner, in owners:
            db.execute("DELETE FROM player_medals WHERE player=?", (owner,))
            award_medals(db, owner)
            db.execute("DELETE FROM rank_history WHERE player=? AND NOT EXISTS (SELECT 1 FROM scores WHERE player=? COLLATE NOCASE)", (owner,owner))


def library(db, view, search, page, term="", scope="", sort="", pack_revisions=()):
    if page < 1 or page > 1000000 or max(len(search), len(term)) > 128:
        raise ValueError("Invalid page or search.")
    db.create_function("fold", 1, lambda value: (value or "").casefold(), deterministic=True)
    if view == "users":
        orders = {"": "name COLLATE NOCASE", "name-desc": "name COLLATE NOCASE DESC",
                  "scores": "plays DESC", "disputes": "disputed DESC"}
        scopes = {"": "1", "blocked": "blocked", "allowed": "NOT blocked AND user_id IS NOT NULL",
                  "disputed": "disputed>0", "with-scores": "plays>0"}
        if sort not in orders or scope not in scopes:
            raise ValueError("Invalid player filter or sort.")
        sql = f"""WITH owners AS (SELECT u.name,alias,
            (SELECT count(*) FROM scores WHERE player=u.name COLLATE NOCASE) AS plays,
            a.user_id,b.user_id IS NOT NULL AS blocked,
            (SELECT count(DISTINCT map) FROM rank_warnings WHERE reporter=a.user_id) AS disputed,
            (SELECT color FROM name_colors WHERE player=u.name) AS name_color
            FROM ({USERS}) u LEFT JOIN aliases ON owner=u.name COLLATE NOCASE
            LEFT JOIN score_accounts a ON a.name=u.name LEFT JOIN upload_blocks b USING(user_id))
            SELECT * FROM owners WHERE (instr(fold(name),fold(?)) OR instr(fold(alias),fold(?))
            OR cast(user_id AS TEXT)=?) AND {scopes[scope]}
            ORDER BY {orders[sort]},name COLLATE NOCASE"""
        args = (search, search, search.lstrip("#"))
    elif view == "scores":
        columns = {"title": ("title COLLATE NOCASE", "difficulty COLLATE NOCASE"), "total": ("total",),
                   "accuracy": ("accuracy",), "pp": ("pp",), "played": ("julianday(played)",), "replay": ("has_replay",)}
        orders = {f"{key}-{direction}": ", ".join(f"{column} {direction}" for column in fields)
                  for key, fields in columns.items() for direction in ("asc", "desc")}
        # Continue accepting sort values used by earlier admin dashboards.
        sort = {"": "played-desc", "oldest": "played-asc", "total": "total-desc",
                "accuracy": "accuracy-desc", "pp": "pp-desc"}.get(sort, sort)
        scopes = {"": "1", "replay": "has_replay", "no-replay": "NOT has_replay", "ranked": "ranked"}
        if sort not in orders or scope not in scopes:
            raise ValueError("Invalid score filter or sort.")
        sql = f"""WITH plays AS (SELECT id,coalesce(nullif(title,''),s.map) AS title,difficulty,total,
            json_extract(summary,'$.date') AS played,length(replay)>0 AS has_replay,accuracy,pp,artist,s.map,
            coalesce(native_ranked OR ranked,0) AS ranked,
            {CHART_POSITION} AS position
            FROM scores s LEFT JOIN chart_labels USING(map)
            LEFT JOIN chart_pp c USING(map) WHERE player=? COLLATE NOCASE)
            SELECT id,title,difficulty,total,played,has_replay,accuracy,pp FROM plays
            WHERE position=1 AND (instr(fold(title),fold(?)) OR instr(fold(difficulty),fold(?)) OR instr(fold(artist),fold(?))
            OR instr(fold(id),fold(?)) OR instr(fold(map),fold(?))) AND {scopes[scope]}
            ORDER BY {orders[sort]},id"""
        args = (search, term, term, term, term, term)
    elif view == "warnings":
        sql = """SELECT w.id,w.map,l.title,l.difficulty,c.ranked,c.status_source,w.reported,
            w.reporter,a.name,w.reports,w.last_seen FROM rank_warnings w JOIN chart_pp c USING(map)
            LEFT JOIN chart_labels l USING(map) LEFT JOIN score_accounts a ON a.user_id=w.reporter
            WHERE w.resolved=0 ORDER BY w.last_seen DESC,w.id DESC"""
        args = ()
    elif view == "uploads":
        if scope not in ("", "excluded", "blacklisted"):
            raise ValueError("Unknown review filter.")
        sql = """SELECT u.map,l.title,l.difficulty,l.artist,coalesce(r.state,''),
            (SELECT count(*) FROM scores s WHERE s.map=u.map) """ + SCORE_ONLY + """
            AND coalesce(r.state,'')=? AND instr(fold(coalesce(l.title,'')||' '||coalesce(l.artist,'')||' '||coalesce(l.difficulty,'')),fold(?)) ORDER BY l.title COLLATE NOCASE,l.difficulty,u.map"""
        if scope:
            sql = """SELECT r.map,l.title,l.difficulty,l.artist,r.state,
                (SELECT count(*) FROM scores s WHERE s.map=r.map)
                FROM score_only_review r LEFT JOIN chart_labels l USING(map)
                WHERE r.state=? AND instr(fold(coalesce(l.title,'')||' '||coalesce(l.artist,'')||' '||coalesce(l.difficulty,'')),fold(?)) ORDER BY l.title COLLATE NOCASE,l.difficulty,r.map"""
            args = (scope,search)
        else:
            args = (json.dumps(sorted(pack_revisions)),scope,search)
    elif view == "maps":
        if scope not in ("", "ranked", "unranked"):
            raise ValueError("Invalid map status.")
        sql = """SELECT c.map,title,difficulty,artist,native_ranked,coalesce(v.state,'public'),
            coalesce((SELECT n FROM map_download_counts WHERE map=c.map),0) """ + CATALOGUE + """
            AND (?='' OR native_ranked=?) ORDER BY title COLLATE NOCASE,difficulty,c.map"""
        args = (json.dumps(sorted(pack_revisions)), scope, scope == "ranked")
    else:
        raise ValueError("Unknown view.")
    size = 10 if view in ("maps","uploads") else 25
    result = db.execute(sql + " LIMIT ? OFFSET ?", (*args, size+1, size*(page-1))).fetchall()
    return dict(rows=result[:size], more=len(result)>size)


def set_name_color(db, owner, color):
    if color is None:
        db.execute("DELETE FROM name_colors WHERE player=?", (owner,))
    elif isinstance(color, str) and re.fullmatch(r"#[0-9a-fA-F]{6}", color):
        db.execute("""INSERT INTO name_colors(player,color) VALUES (?,?)
                      ON CONFLICT(player) DO UPDATE SET color=excluded.color""", (owner, color.lower()))
    else:
        raise ValueError("Choose a six-digit hex name color.")


def public_owner(db, name):
    row = db.execute("SELECT owner FROM aliases WHERE alias=?", (name,)).fetchone()
    if row:
        return row[0]
    return None if db.execute("SELECT 1 FROM aliases WHERE owner=?", (name,)).fetchone() else name


def erase_player(db, owner, user_id):
    """Run inside the admin transaction after independently verifying the request."""
    if type(user_id) is not int or user_id <= 1 or not db.execute(
            "SELECT 1 FROM score_accounts WHERE user_id=? AND name=?", (user_id, owner)).fetchone():
        raise ValueError("Check the verified account ID and player name.")
    if db.execute("SELECT 1 FROM players WHERE name=? AND user_id<>?", (owner, user_id)).fetchone():
        raise ValueError("Account mapping is inconsistent. Review before erasing.")
    db.execute("DELETE FROM scores WHERE player=? COLLATE NOCASE", (owner,))
    db.execute("DELETE FROM player_medals WHERE player=?", (owner,))
    db.execute("DELETE FROM rank_history WHERE player=?", (owner,))
    db.execute("DELETE FROM aliases WHERE owner=?", (owner,))
    db.execute("DELETE FROM name_colors WHERE player=?", (owner,))
    db.execute("DELETE FROM native_votes WHERE user_id=?", (user_id,))
    db.execute("DELETE FROM rank_warnings WHERE reporter=?", (user_id,))
    db.execute("UPDATE chart_pp SET status_source='Community report' WHERE status_source IN (?,?)",
               (f"osu! #{user_id}", f"Loved · osu! #{user_id}"))
    db.execute("DELETE FROM upload_blocks WHERE user_id=?", (user_id,))
    db.execute("DELETE FROM players WHERE name=?", (owner,))
    db.execute("DELETE FROM score_accounts WHERE user_id=?", (user_id,))


def moderate(db, action, owner, value):
    if not isinstance(owner, str) or not db.execute(f"SELECT 1 FROM ({USERS}) WHERE name=? COLLATE NOCASE", (owner,)).fetchone():
        raise ValueError("Unknown player.")
    if action == "erase-player":
        return erase_player(db, owner, value)
    if action in ("block-uploads", "unblock-uploads"):
        if type(value) is not int or not db.execute("SELECT 1 FROM score_accounts WHERE user_id=? AND name=?",
                                                     (value, owner)).fetchone():
            raise ValueError("Select an osu! account ID.")
        if action == "block-uploads":
            db.execute("INSERT OR IGNORE INTO upload_blocks VALUES (?)", (value,))
        else:
            db.execute("DELETE FROM upload_blocks WHERE user_id=?", (value,))
        return
    if action == "alias":
        if not isinstance(value, str):
            raise ValueError("Expected a public alias.")
        value = value.strip()
        if len(value) > 128 or not value.isprintable():
            raise ValueError("Enter up to 128 printable characters.")
        if not value or db.execute("SELECT ? = ? COLLATE NOCASE", (owner, value)).fetchone()[0]:
            db.execute("DELETE FROM aliases WHERE owner=?", (owner,))
            return
        if db.execute(f"SELECT 1 FROM ({USERS}) WHERE name=? COLLATE NOCASE", (value,)).fetchone():
            raise ValueError("This name already belongs to a player.")
        db.execute("""INSERT INTO aliases VALUES (?,?) ON CONFLICT(owner) DO UPDATE SET alias=excluded.alias""", (owner,value))
        return
    if action not in ("purge-score", "purge-user"):
        raise ValueError("Unknown moderation action.")
    where = "player=? COLLATE NOCASE"
    args = [owner]
    if action == "purge-score":
        where += " AND id=?"
        args.append(value)
    db.execute(f"INSERT OR IGNORE INTO purged_scores SELECT id FROM scores WHERE {where}", args)
    if not db.execute("DELETE FROM scores WHERE " + where, args).rowcount and action == "purge-score":
        raise ValueError("The selected score no longer exists.")
    db.execute("DELETE FROM player_medals WHERE player=?", (owner,))
    award_medals(db, owner)
    if not db.execute("SELECT 1 FROM scores WHERE player=? COLLATE NOCASE", (owner,)).fetchone():
        db.execute("DELETE FROM rank_history WHERE player=?", (owner,))
