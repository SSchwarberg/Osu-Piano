"""Public ruleset builds from the project's GitHub releases."""
import json
import re
import threading
import time
from urllib.parse import quote
from urllib.request import Request, urlopen

REPO = "SSchwarberg/Osu-Piano"
SITE = f"https://github.com/{REPO}/releases"
ASSETS = ("osu.Game.Rulesets.Piano.dll", "osu-piano-beta.zip")
_lock = threading.Lock()
_cached = None
_expiry = 0


# Numeric revisions also support existing four-part assembly tags.
TAG = re.compile(r"[vV]?(\d{1,5}(?:\.\d{1,5}){1,3})(?:-(alpha|beta|rc)\.(\d{1,8}))?")


def release_order(row):
    match = TAG.fullmatch(row["tag"])
    parts = (match[1] + ".0.0.0").split(".")[:4]
    stage = {None: 3, "rc": 2, "beta": 1, "alpha": 0}[match[2]]
    return (*map(int, parts), stage, int(match[3] or 0), not row["prerelease"])


def fetch_releases():
    result = []
    page = 1
    while True:
        request = Request(f"https://api.github.com/repos/{REPO}/releases?per_page=100&page={page}",
                          headers={"User-Agent": "osu-piano-server", "Accept": "application/vnd.github+json"})
        with urlopen(request, timeout=5) as response:
            batch = json.load(response)
        for item in batch:
            if item["draft"]:
                continue
            tag = item["tag_name"]
            assets = {a["name"] for a in item["assets"] if a["state"] == "uploaded" and a["size"] > 0}
            asset = next((name for name in ASSETS if name in assets), None)
            if asset is None:
                continue
            version = TAG.fullmatch(tag)
            result.append(dict(tag=tag, version=tag.lstrip("vV") if version else None, prerelease=item["prerelease"],
                               published=item["published_at"], filename=asset, notes=f"{SITE}/tag/{quote(tag,safe='')}",
                               download=f"{SITE}/download/{quote(tag,safe='')}/{asset}"))
        if len(batch) < 100:
            return sorted(result, key=lambda r: r["published"], reverse=True)
        page += 1


def catalogue():
    global _cached, _expiry
    with _lock:
        if time.monotonic() >= _expiry:
            try:
                rows = fetch_releases()
                valid = [r for r in rows if r["version"] and TAG.fullmatch(r["tag"])]
                stable = [r for r in valid if not r["prerelease"] and "-" not in r["version"]]
                latest = max(stable, key=release_order, default=None)
                _cached = dict(releases=rows, latest=latest, beta=max(valid, key=release_order, default=None))
                _expiry = time.monotonic() + 300
            except (OSError, ValueError, KeyError, TypeError):
                _expiry = time.monotonic() + 30
        if _cached is None:
            raise OSError("Release catalogue temporarily unavailable.")
        return _cached
