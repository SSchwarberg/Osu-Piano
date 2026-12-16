"""Discover published Piano sets from operator-uploaded OSZ files."""
import json
from functools import lru_cache
from hashlib import file_digest, sha256
from stat import S_ISREG
from zlib import error as ZlibError
from zipfile import BadZipFile, ZipFile

from piano_packages import check_entries, fields, sections


def revision_id(path, stat):
    return sha256(f"{path.name}/{stat.st_ino}/{stat.st_size}/{stat.st_mtime_ns}".encode()).hexdigest()


def files(directory):
    for path in sorted(directory.glob("*"), key=lambda p: p.name.casefold()):
        if path.suffix.lower() != ".osz" or path.is_symlink():
            continue
        try:
            stat = path.stat()
        except FileNotFoundError:
            continue
        if S_ISREG(stat.st_mode):
            yield revision_id(path, stat), path, stat.st_size


def chart_details(chart):
    parts = sections(chart)
    header = parts[""][0]
    if header.startswith("osu!piano v1 columns="):
        keys = int(header.split("=")[1])
    elif fields(parts["[General]"]).get("Mode") == "piano":
        keys = int(float(fields(parts["[Difficulty]"])["CircleSize"]))
    else:
        raise ValueError("Expected a native piano chart")
    metadata = fields(parts["[Metadata]"])
    return dict(revision=sha256(chart).hexdigest(), title=metadata.get("Title") or "Piano chart",
                artist=metadata.get("Artist", ""), source=metadata.get("Source", ""),
                difficulty=metadata.get("Version", ""), keys=keys)


@lru_cache(maxsize=512)
def describe(path, revision, size):
    charts = []
    try:
        with path.open("rb") as stream, ZipFile(stream) as archive:
            check_entries(archive.infolist())
            for entry in archive.infolist():
                if not entry.filename.lower().endswith(".osu"):
                    continue
                charts.append(chart_details(archive.read(entry)))
            stream.seek(0)
            digest = file_digest(stream, "sha256").hexdigest()
    except (OSError, BadZipFile, ValueError, KeyError, IndexError, OverflowError, RuntimeError, EOFError, ZlibError):
        return None
    if charts:
        titles = {c["title"] for c in charts}
        return dict(title=titles.pop() if len(titles) == 1 else path.stem,
                    keys=sorted({c["keys"] for c in charts}), charts=charts,
                    revisions=[c["revision"] for c in charts], songs=sorted(c["difficulty"] or c["title"] for c in charts),
                    size=size, sha256=digest, download=f"song-packs/{revision}.osz")


def chart_revisions(directory):
    return {chart for revision, path, size in files(directory)
            if (pack := describe(path, revision, size)) for chart in pack["revisions"]}


def player_counts(db, directory, rows):
    """Sum unique players per difficulty across the set, before any page or rank filter."""
    members = {}
    page = {row[0] for row in rows}
    for revision, path, size in files(directory):
        pack = describe(path, revision, size)
        if pack:
            for chart in page.intersection(pack["revisions"]):
                members.setdefault(chart, set()).update(pack["revisions"])
    counts = {}
    grouped = {}
    for row in rows:
        revision = row[0]
        group = tuple(sorted(members.get(revision, ())))
        if group:
            if group not in grouped:
                grouped[group], = db.execute("""SELECT count(*) FROM (SELECT DISTINCT map,player COLLATE NOCASE FROM scores
                    WHERE map IN (SELECT value FROM json_each(?)))""", (json.dumps(group),)).fetchone()
            counts[revision] = grouped[group]
        else:
            counts[revision], = db.execute("""SELECT count(*) FROM (SELECT DISTINCT map,player COLLATE NOCASE FROM scores
                WHERE map=? OR map IN (SELECT sibling.map FROM chart_labels base JOIN chart_labels sibling
                    ON sibling.title=base.title COLLATE NOCASE AND coalesce(sibling.artist,'')=coalesce(base.artist,'') COLLATE NOCASE
                    JOIN chart_pp c ON c.map=sibling.map WHERE base.map=? AND base.title!='' AND c.identity IS NOT NULL))""",
                (revision,revision)).fetchone()
    return counts


def catalogue_sets(db, directory, query, admin=False):
    from piano_moderation import CATALOGUE

    page = int(query.get("page", ["1"])[0])
    name = query.get("search", [""])[0].strip().casefold()
    status = query.get("scope" if admin else "status", [""])[0]
    low = float(query["min"][0]) if "min" in query else None
    high = float(query["max"][0]) if "max" in query else None
    if (not 1 <= page <= 1000000 or len(name) > 128 or status not in ("", "ranked", "unranked")
            or any(not 0 <= n <= 10000 for n in (low, high) if n is not None)
            or low is not None and high is not None and low > high):
        raise ValueError("Invalid map filters.")

    packs = [pack for revision, path, size in files(directory) if (pack := describe(path, revision, size))]
    members = {chart for pack in packs for chart in pack["revisions"]}
    visibility = "" if admin else " AND v.state IS NULL"
    charts = {}
    for revision,title,artist,difficulty,origin,ranked,stars,state,downloads in db.execute(
            """SELECT c.map,l.title,l.artist,l.difficulty,d.origin,c.native_ranked,round(c.stars,2),v.state,
                (SELECT n FROM map_download_counts WHERE map=c.map) """ + CATALOGUE + visibility,
            (json.dumps(sorted(members)),)):
        charts[revision] = dict(revision=revision, title=title or "Untitled", artist=artist or "", difficulty=difficulty or "",
                                origin=origin, ranked=bool(ranked), stars=stars)
        if admin:
            charts[revision].update(hidden=state == "hidden", downloads=downloads or 0)
    groups = []

    def add_group(key, title, revisions, download):
        entries = [charts[r] for r in dict.fromkeys(revisions) if r in charts]
        def matches(chart):
            stars = chart["stars"]
            return ((not status or chart["ranked"] == (status == "ranked"))
                    and (low is None or stars is not None and stars >= low)
                    and (high is None or stars is not None and stars <= high)
                    and name in " ".join([title,chart["title"],chart["artist"],chart["difficulty"]]).casefold())
        if not any(matches(c) for c in entries):
            return
        artists = {c["artist"] for c in entries}
        groups.append(dict(key=key, title=title, artist=artists.pop() if len(artists)==1 else "Various Artists",
                           download=download, charts=sorted(entries,key=lambda c:(c["difficulty"].casefold(),c["revision"]))))

    blocked = {r for r, in db.execute("SELECT map FROM map_visibility")}
    for pack in packs:
        download = None if not blocked.isdisjoint(pack["revisions"]) else pack["download"]
        add_group(pack["download"], pack["title"], pack["revisions"], download)
    for r in charts.keys() - members:
        chart = charts[r]
        download = f"song-packs/{r}.osz" if chart["origin"] and r not in blocked else None
        add_group(r,chart["title"],[r],download)

    groups.sort(key=lambda g:(g["title"].casefold(),g["key"]))
    size = 10 if admin else 25
    selected = groups[(page-1)*size:page*size]
    revisions = {c["revision"] for g in selected for c in g["charts"]}
    votes = {r:[up,down] for r,up,down in db.execute("""SELECT map,sum(vote=1),sum(vote=-1) FROM native_votes
        WHERE map IN (SELECT value FROM json_each(?)) GROUP BY map""",(json.dumps(sorted(revisions)),))}
    counts = dict(db.execute("""SELECT map,count(DISTINCT player COLLATE NOCASE) FROM scores
        WHERE map IN (SELECT value FROM json_each(?)) GROUP BY map""",(json.dumps(sorted(revisions)),)))
    for group in selected:
        group["players"] = sum(counts.get(c["revision"],0) for c in group["charts"])
        for chart in group["charts"]:
            chart["votes"] = votes.get(chart["revision"],[0,0])
            chart["players"] = counts.get(chart["revision"],0)
    return dict(rows=selected, more=page*size<len(groups), highestStars=max((c["stars"] or 0 for c in charts.values()),default=0))
