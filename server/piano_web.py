"""Public standings and bounded Linux host monitoring for the Piano service."""
import hashlib
import hmac
import os
import shutil
import sqlite3
import sys
import time
from base64 import b64decode
from contextlib import closing
from pathlib import Path
from threading import Event, Thread

from piano_pp import CHART_POSITION, GRADE_SQL, key_factor

GROUPS = [(21, 35), (36, 50), (51, 65), (66, 88)]
WINDOWS = {"1h": 3600, "24h": 86400, "7d": 604800}


def standings(db, query):
    page_size = 50
    group = query.get("keys", [""])[0]
    country = query.get("country", [""])[0]
    page = int(query.get("page", ["1"])[0])
    if not 1 <= page <= 1000000 or country and not (len(country) == 2 and country.isascii() and country.isalpha()):
        raise ValueError
    username = query.get("username", [""])[0].strip()
    if len(username) > 128:
        raise ValueError
    db.create_function("casefold", 1, str.casefold, deterministic=True)
    where, args = [], []
    if group:
        bounds = {f"{lo}-{hi}": (key_factor(lo), key_factor(hi)) for lo, hi in GROUPS}
        if group not in bounds:
            raise ValueError
        # Both factors are persisted by the PP calculator, including on migrated scores.
        where.append("CASE WHEN c.identity IS NULL THEN s.convert_factor ELSE c.native_factor END BETWEEN ? AND ?")
        args.extend(bounds[group])
    if country:
        where.append("p.country=?")
        args.append(country.upper())
    filters = " WHERE " + " AND ".join(where) if where else ""
    # The web client uses the compact four-column response. The game also displays
    # accuracy across plays and the best grade earned on each distinct chart.
    scope = query.get("scope", ["performance"])[0]
    if scope not in ("performance", "score", "country"):
        raise ValueError
    extended = "scope" in query
    detailed = extended or query.get("details") == ["1"]
    play_stats = f",s.accuracy,{GRADE_SQL} AS grade" if detailed else ""
    chart_stats = ",count(*) AS plays,sum(accuracy) AS acc,max(grade) AS grade" if detailed else ""
    player_stats = (",sum(acc)/sum(plays) AS accuracy,sum(plays) AS plays,"
                    "sum(grade=5) AS ss,sum(grade=4) AS s,sum(grade=3) AS a") if detailed else ""
    columns = ",accuracy,plays,ss,s,a" if detailed else ""
    if extended:
        play_stats += """,s.total,(c.native_ranked OR c.ranked) AS ranked,
                         CASE WHEN alias IS NULL THEN p.user_id END AS user_id"""
        chart_stats += ",sum(total) AS total,max(CASE WHEN ranked THEN total ELSE 0 END) AS ranked_score,user_id"
        player_stats += ",sum(total) AS total,sum(ranked_score) AS ranked_score,max(user_id) AS user_id"
        columns += ",total,ranked_score,user_id"
    totals = f"""WITH attempts AS (
        SELECT s.player,alias,p.country,coalesce(c.identity,s.map) AS chart,s.pp,{CHART_POSITION} AS position{play_stats}
        FROM scores s LEFT JOIN chart_pp c USING(map) LEFT JOIN players p ON p.name=s.player LEFT JOIN aliases ON owner=s.player
        {filters}), best AS (
        SELECT coalesce(alias,s.player) COLLATE NOCASE AS name, (SELECT color FROM name_colors WHERE player=s.player) AS name_color,
               country,chart,sum(CASE WHEN position=1 THEN pp ELSE 0 END) AS best_pp{chart_stats}
        FROM attempts s GROUP BY s.player COLLATE NOCASE,chart),
        totals AS (SELECT name,name_color,country,sum(best_pp) AS pp{player_stats} FROM best GROUP BY name COLLATE NOCASE)"""
    if scope == "country":
        select = """SELECT country,count(*),sum(plays),sum(ranked_score),sum(pp) FROM totals
                    WHERE country != '' GROUP BY country ORDER BY sum(pp) DESC,country"""
    else:
        metric = "ranked_score" if scope == "score" else "pp"
        select = f""", ranked AS (SELECT rank() OVER (ORDER BY {metric} DESC) AS position,* FROM totals)
                     SELECT position,name,country,pp{columns},name_color FROM ranked WHERE ? = '' OR instr(casefold(name), ?) > 0
                     ORDER BY {metric} DESC,name COLLATE NOCASE"""
        args.extend((username, username.casefold()))
    rows = db.execute(totals + select + " LIMIT ? OFFSET ?", (*args, page_size + 1, (page - 1) * page_size)).fetchall()
    countries = [r[0] for r in db.execute("SELECT DISTINCT country FROM players WHERE country!='' ORDER BY country")]
    more = len(rows) > page_size
    rows = rows[:page_size]
    colors = {}
    if scope != "country":
        colors = {row[1]: row[-1] for row in rows if row[-1]}
        rows = [row[:-1] for row in rows]
    return dict(rows=rows, nameColors=colors, more=more, countries=countries, **({"scope": scope} if extended else {}))


def password_matches(db, candidate):
    row = db.execute("SELECT salt, digest FROM admin_credential WHERE id=1").fetchone()
    if row:
        salt, digest = row
        return hmac.compare_digest(hashlib.pbkdf2_hmac("sha256", candidate, salt, 600000), digest)
    initial = os.environ.get("PIANO_ADMIN_PASSWORD")
    return bool(initial) and hmac.compare_digest(initial.encode(), candidate)


def authorised(db, header):
    scheme, _, token = header.partition(" ")
    if scheme.lower() != "basic":
        return False
    try:
        user, separator, password = b64decode(token, validate=True).partition(b":")
    except ValueError:
        return False
    return user == b"admin" and bool(separator) and password_matches(db, password)


def change_admin_password(db, current, new):
    if not isinstance(current, str) or not password_matches(db, current.encode()):
        raise ValueError("The current password is incorrect.")
    if not isinstance(new, str) or not 12 <= len(new) <= 256 or any(ord(c) < 32 or ord(c) == 127 for c in new):
        raise ValueError("Use 12 to 256 characters without control characters.")
    salt = os.urandom(16)
    digest = hashlib.pbkdf2_hmac("sha256", new.encode(), salt, 600000)
    db.execute("INSERT OR REPLACE INTO admin_credential(id,salt,digest) VALUES (1,?,?)", (salt, digest))


def category(path, method, presence=False):
    parts = path.partition("?")[0].split("/")
    if len(parts) >= 3 and parts[1] == "v1":
        if parts[2] == "live":
            if method == "GET" and parts[3:4] == ["users"]:
                return "Spectator session lookups"
            if method == "GET":
                return "Spectator frame reads"
            if method == "POST":
                return "Player presence updates" if presence else "Player replay uploads"
        return {"health": "Health checks", "scores": "Score-Upload", "players": "Spielerprofile", "maps": "Map-Ranglisten",
                "song-packs": "Song packs", "releases": "Ruleset releases", "native-maps": "Native maps", "ranked-maps": "Ranked downloads", "rankings": "Rangliste", "replays": "Replays", "live": "Live-Zuschauen"}.get(parts[2], "Sonstige")
    return "Sonstige"


def host_values(database):
    times = list(map(int, Path("/proc/stat").read_text().splitlines()[0].split()[1:9]))
    memory = {k: int(v.split()[0]) * 1024 for k, v in
              (line.split(":") for line in Path("/proc/meminfo").read_text().splitlines())}
    disk = shutil.disk_usage(database.parent)
    db_size = database.stat().st_size
    try:
        db_size += Path(str(database) + "-wal").stat().st_size
    except FileNotFoundError:
        pass
    return (sum(times), times[3] + times[4]), (memory["MemTotal"] - memory["MemAvailable"],
            memory["MemTotal"], disk.free, disk.total, db_size)


def proxy_events(since):
    # This file has a fixed, field-only Nginx format (no URLs, IPs or credentials).
    path = os.environ.get("PIANO_PROXY_LOG")
    if not path:
        return None
    try:
        with open(path, "rb") as stream:
            stream.seek(0, 2)
            offset = max(0, stream.tell() - 32768)
            stream.seek(offset)
            if offset:
                stream.readline()
            lines = stream.read(32768).splitlines()
    except OSError:
        return None
    events = []
    for line in reversed(lines):
        try:
            timestamp, area, status, duration = line.decode("ascii").split()
            timestamp = int(float(timestamp))
            if timestamp >= since and area in {"API", "Admin", "Website"}:
                events.append((timestamp, area, int(status), round(float(duration) * 1000)))
        except (ValueError, OverflowError):
            continue
        if len(events) == 200:
            break
    return events


class Monitor:
    def __init__(self, database):
        self.database = database
        self.path = database.with_name(database.name + ".monitor")
        self.stop = Event()
        self.previous_cpu = None
        with closing(sqlite3.connect(self.path)) as db:
            db.executescript("""PRAGMA journal_mode=WAL;
                CREATE TABLE IF NOT EXISTS samples(t INTEGER PRIMARY KEY,cpu REAL,ram INTEGER,
                    capacity INTEGER,free INTEGER,disk INTEGER,db_size INTEGER);
                CREATE TABLE IF NOT EXISTS traffic(t INTEGER,kind TEXT,n INTEGER,errors INTEGER,
                    bytes INTEGER,ms REAL,PRIMARY KEY(t,kind)) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS requests(id INTEGER PRIMARY KEY AUTOINCREMENT,t INTEGER,kind TEXT,status INTEGER,
                    ms REAL,method TEXT,route TEXT,reason TEXT,client TEXT,server TEXT);
                CREATE INDEX IF NOT EXISTS request_time ON requests(t);
                CREATE INDEX IF NOT EXISTS request_errors ON requests(kind,id) WHERE status>=400;""")
            db.execute("CREATE TABLE IF NOT EXISTS legacy_traffic AS SELECT t,kind,n,errors FROM traffic")
            # Retire legacy details containing free-form text. Preserve the aggregate traffic data.
            if db.execute("PRAGMA user_version").fetchone()[0] < 1:
                db.execute("DELETE FROM requests")
                db.execute("PRAGMA user_version=1")
        self.thread = Thread(target=self.run, daemon=True)
        self.thread.start()

    def record(self, kind, status, size, ms, method, route, reason, client, server):
        now = int(time.time())
        with closing(sqlite3.connect(self.path)) as db, db:
            if status >= 400:
                db.execute("""INSERT INTO requests(t,kind,status,ms,method,route,reason,client,server)
                              VALUES(?,?,?,?,?,?,?,?,?)""", (now, kind, status, ms, method, route, reason, client, server))
            db.execute("""INSERT INTO traffic VALUES(?,?,?,?,?,?) ON CONFLICT(t,kind) DO UPDATE SET
                          n=n+1, errors=errors+excluded.errors, bytes=bytes+excluded.bytes, ms=ms+excluded.ms""",
                       (now - now % 60, kind, 1, int(status >= 400), size, ms))

    def purge_traffic(self):
        with closing(sqlite3.connect(self.path)) as db, db:
            db.execute("DELETE FROM traffic")
            db.execute("DELETE FROM requests")
            db.execute("DELETE FROM legacy_traffic")

    def requests(self, window, kind, errors, before):
        if window not in WINDOWS or before < 0 or before > 2**63-1:
            raise ValueError("Invalid log range.")
        clauses = ["t>=?"]
        args = [int(time.time()) - WINDOWS[window]]
        if kind:
            clauses.append("kind=?")
            args.append(kind)
        legacy_where = " AND ".join(clauses)
        legacy_args = args.copy()
        if errors:
            clauses.append("status>=400")
        if before:
            clauses.append("id<?")
            args.append(before)
        with closing(sqlite3.connect(self.path)) as db:
            rows = db.execute("""SELECT id,t,kind,status,ms,method,route,reason,client,server FROM requests WHERE """
                              + " AND ".join(clauses) + " ORDER BY id DESC LIMIT 16", args).fetchall()
            count = "errors" if errors else "n"
            legacy = db.execute(f"SELECT coalesce(sum({count}),0) FROM legacy_traffic WHERE " + legacy_where,
                                legacy_args).fetchone()[0]
        return dict(rows=rows[:15], more=len(rows)>15, legacy=legacy)

    def sample(self):
        cpu, values = host_values(self.database)
        percent = None
        if self.previous_cpu:
            total = cpu[0] - self.previous_cpu[0]
            if total > 0:
                percent = 100 * (1 - (cpu[1] - self.previous_cpu[1]) / total)
        self.previous_cpu = cpu
        now = int(time.time())
        with closing(sqlite3.connect(self.path)) as db, db:
            db.execute("INSERT OR REPLACE INTO samples VALUES(?,?,?,?,?,?,?)", (now, percent, *values))
            for table in ("samples", "traffic", "requests", "legacy_traffic"):
                db.execute(f"DELETE FROM {table} WHERE t < ?", (now - WINDOWS["7d"],))

    def run(self):
        while not self.stop.is_set():
            try:
                self.sample()
            except (OSError, KeyError, sqlite3.Error) as error:
                print(f"Monitoring: {error}", file=sys.stderr, flush=True)
            self.stop.wait(30)

    def report(self, window):
        seconds = WINDOWS[window]
        since = int(time.time()) - seconds
        with closing(sqlite3.connect(self.path)) as db:
            latest = db.execute("SELECT * FROM samples ORDER BY t DESC LIMIT 1").fetchone()
            history = db.execute("""SELECT min(t),avg(cpu),avg(100.0*ram/capacity) FROM samples
                                    WHERE t>=? GROUP BY t/? ORDER BY min(t)""", (since, max(30, seconds // 240))).fetchall()
            traffic = db.execute("""SELECT kind,sum(n),sum(errors),sum(bytes),sum(ms)/sum(n)
                                    FROM traffic WHERE t>=? GROUP BY kind ORDER BY sum(n) DESC""", (since,)).fetchall()
        return dict(latest=latest, history=history, traffic=traffic, proxy=proxy_events(since))
