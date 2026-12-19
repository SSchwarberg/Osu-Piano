"""Chart identity and eligibility for Piano leaderboard PP."""
import hashlib
import json
import math


CONVERSION_MULTIPLIER = 0.75
TRAINING_MODS = frozenset(("SM", "APL", "APR", "RW"))
TRAINING_FACTOR = 0.25
TRAINING_PLAY = "coalesce(json_extract(s.summary,'$.training'),0)"

# One winning play per player. PP only breaks a tie in both score and accuracy.
BEST_SCORE_ORDER = "total DESC, accuracy DESC, pp DESC, id"
# Training scores compete on the map board but never replace a normal play for PP.
# Renamed native charts share a PP slot. An unranked copy cannot displace a ranked play.
CHART_POSITION = f"""row_number() OVER (
    PARTITION BY s.player COLLATE NOCASE, coalesce(c.identity,s.map)
    ORDER BY coalesce(c.native_ranked OR c.ranked,0) DESC, {TRAINING_PLAY}, {BEST_SCORE_ORDER})"""


def mania_mod_multiplier(mods):
    multiplier = 1.0
    for mod in mods:
        acronym = mod["acronym"]
        settings = mod.get("settings", {})
        if not isinstance(settings, dict):
            return 0.0
        if acronym in TRAINING_MODS or acronym in ("HR", "NR"):
            return 0.0
        if acronym in ("DT", "HT"):
            default = 1.5 if acronym == "DT" else 0.75
            if settings.get("speed_change", default) != default:
                return 0.0
        elif acronym == "EZ":
            if settings.get("retries", 2) != 2:
                return 0.0
            multiplier *= 0.5
        elif acronym == "NF":
            multiplier *= 0.75
    return multiplier


def key_factor(keys):
    if keys < 21:
        return 0.0
    return 0.80 + 0.20 * (min(keys, 88) - 21) / (88 - 21)


def describe_chart(content):
    """Return (profile grouping key, native chart columns, conversion lookup checksum)."""
    try:
        lines = content.decode("utf-8-sig").splitlines()
        header = next(line.strip() for line in lines if line.strip())
        standalone = header.startswith("osu!piano v1 columns=")
        if not standalone and not header.startswith("osu file format v"):
            return None, 0, None
        fields = {}
        objects = []
        section = ""
        for line in lines:
            line = line.strip()
            if line.startswith("["):
                section = line
            elif not line or line.startswith("//"):
                continue
            elif section == "[HitObjects]":
                objects.append(line)
            elif section in ("[General]", "[Difficulty]", "[Metadata]"):
                name, sep, value = line.partition(":")
                if sep:
                    fields[section, name.strip()] = value.strip()
        mode = fields.get(("[General]", "Mode"), "0")
        if not standalone and mode != "piano":
            if mode in ("0", "3", "osu", "mania"):
                return None, 0, hashlib.md5(content, usedforsecurity=False).hexdigest()
            return None, 0, None

        columns = int(header.split("=")[1]) if standalone else int(float(fields["[Difficulty]", "CircleSize"]))
        if not 1 <= columns <= 88:
            return None, 0, None
        notes = []
        for line in objects:
            x, _, start, kind, _, *extra = line.split(",")
            lane = max(0, min(columns - 1, int(x) * columns // 512))
            start = float(start)
            end = float(extra[0].split(":")[0]) if int(kind) & 128 else start
            if not math.isfinite(start) or not math.isfinite(end) or end < start:
                return None, 0, None
            notes.append((start, lane, end))
        od, hp = (float(fields.get(("[Difficulty]", key), 5)) for key in ("OverallDifficulty", "HPDrainRate"))
        canonical = json.dumps([od, hp, sorted(notes)], allow_nan=False, separators=(",", ":"))
        identity = hashlib.sha256(canonical.encode()).hexdigest()
        return identity, columns, None
    except (ValueError, KeyError, IndexError, OverflowError, StopIteration):
        return None, 0, None


GRADE_SQL = """CASE WHEN accuracy=1 OR (accuracy>=0.95 AND NOT EXISTS (
                            SELECT 1 FROM json_each(summary,'$.hits') WHERE key>=2 AND value>0)) THEN 5
                            WHEN accuracy>=0.95 THEN 4 WHEN accuracy>=0.9 THEN 3 WHEN accuracy>=0.8 THEN 2
                            WHEN accuracy>=0.7 THEN 1 ELSE 0 END"""

GRADED_PLAYS = f"""SELECT s.id, s.map, coalesce(c.identity,s.map) AS chart, (c.native_ranked=1 OR c.ranked=1) AS ranked, s.pp, s.total, s.accuracy,
                       json_extract(summary,'$.date') AS date, json_extract(summary,'$.modsJson') AS mods,
                       {TRAINING_PLAY} AS training, {GRADE_SQL} AS grade
                FROM scores s LEFT JOIN chart_pp c USING(map) WHERE player=? COLLATE NOCASE"""


# Keep Encore's ID so existing unlock dates and client notification receipts survive the rename.
SONG_MEDALS = {10: "encore", **{n: f"songs-{n}" for n in (50, 100, 250, 500, 1000)}}
ALL_MEDALS = {"first-notes", "first-a", "first-s", "perfect-pitch", "on-the-board", *SONG_MEDALS.values()}


def award_medals(db, player, score_id=None):
    earned = {row[0] for row in db.execute("SELECT medal FROM player_medals WHERE player=?", (player,))}
    if ALL_MEDALS <= earned:
        return
    # Only migrations and chart approvals need to replay a player's saved summaries.
    plays = GRADED_PLAYS
    args = (player,)
    if score_id is not None:
        plays += " AND s.id=?"
        args = (player, score_id)
    charts = set()
    for chart, grade, ranked, pp, date in db.execute(f"""SELECT chart,grade,ranked,pp,date FROM ({plays})
                                                       ORDER BY julianday(date),id""", args):
        medals = ["first-notes"]
        if score_id is None:
            if len(charts) < max(SONG_MEDALS):
                charts.add(chart)
                if milestone := SONG_MEDALS.get(len(charts)):
                    medals.append(milestone)
        else:
            next_count = next((n for n, medal in SONG_MEDALS.items() if medal not in earned), None)
            if next_count is not None:
                reached = db.execute("""SELECT DISTINCT coalesce(c.identity,s.map)
                    FROM scores s LEFT JOIN chart_pp c USING(map) WHERE player=? COLLATE NOCASE
                    LIMIT 1 OFFSET ?""", (player, next_count - 1)).fetchone()
                if reached:
                    medals.append(SONG_MEDALS[next_count])
        if grade == 3:
            medals.append("first-a")
        if grade == 4:
            medals.append("first-s")
        if grade == 5 and ranked:
            medals.append("perfect-pitch")
        if pp >= 1:
            medals.append("on-the-board")
        for medal in medals:
            if medal not in earned:
                db.execute("INSERT INTO player_medals VALUES (?,?,?)", (player, medal, date))
                earned.add(medal)
        if ALL_MEDALS <= earned:
            break


def award_ranked_chart_medals(db, map_hash):
    for player, in db.execute("SELECT DISTINCT player COLLATE NOCASE FROM scores WHERE map=?", (map_hash,)):
        award_medals(db, player)
