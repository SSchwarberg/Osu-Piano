"""Build a single-difficulty osu! archive around the exact ranked revision."""
from array import array
from collections import defaultdict
from functools import lru_cache
import csv
import hashlib
from io import BytesIO
import math
from pathlib import Path, PureWindowsPath
from stat import S_IFDIR, S_IFMT, S_IFREG
import sys
import wave
from zipfile import BadZipFile, ZipFile, ZIP_DEFLATED
import zlib

FIRST_PITCH = {25: 48, 32: 41, 37: 48, 49: 36, 61: 36, 73: 28, 76: 28, 88: 21}
RATE = 12000
ROOT = Path(__file__).parent


def sections(chart):
    result = defaultdict(list)
    section = ""
    for line in chart.decode("utf-8-sig").splitlines():
        line = line.strip()
        if line.startswith("["):
            section = line
        elif line and not line.startswith("//"):
            result[section].append(line)
    return result


def fields(lines):
    return {k.strip(): v.strip() for k, sep, v in (line.partition(":") for line in lines) if sep}


def asset_name(name):
    if not name or not name.isprintable() or PureWindowsPath(name).drive or any(p in ("", ".", "..") for p in name.replace("\\", "/").split("/")):
        raise ValueError("Invalid chart asset name.")
    return name.replace("\\", "/")


def media(parts):
    audio = asset_name(fields(parts["[General]"]).get("AudioFilename", ""))
    backgrounds = []
    for line in parts["[Events]"]:
        event = next(csv.reader([line], skipinitialspace=True))
        if len(event) >= 3 and event[0] in ("0", "Background"):
            backgrounds.append(asset_name(event[2]))
    return audio, backgrounds


@lru_cache(maxsize=128)
def piano_note(pitch):
    frequency = 440 * 2 ** ((pitch - 69) / 12)
    # A damped, three-partial piano tone for charts received without their source audio.
    partials = [(h, gain) for h, gain in ((1, 1), (2, .30), (3, .13)) if h * frequency < RATE / 2]
    return array("h", (round(10000 * min(1, i / 60) * math.exp(-2.3 * i / RATE)
                             * sum(g * math.sin(2 * math.pi * h * frequency * i / RATE) for h, g in partials))
                       for i in range(RATE * 3)))


def preview(parts):
    header = parts[""][0]
    keys = (int(header.split("=")[1]) if header.startswith("osu!piano v1 columns=")
            else int(float(fields(parts["[Difficulty]"])["CircleSize"])))
    first = FIRST_PITCH[keys]
    notes = []
    length = 0
    work = 0
    for line in parts["[HitObjects]"]:
        x, _, onset, kind, _, *extra = line.split(",")
        start = int(onset)
        end = int(extra[0].partition(":")[0]) if int(kind) & 128 else start + 210
        if not 0 <= start < end <= 1800000:
            raise ValueError("Unsupported note time.")
        frames = min(3 * RATE, max(1, (end - start) * RATE // 1000) + RATE // 10)
        offset = start * RATE // 1000
        notes.append((offset, frames, first + min(keys - 1, max(0, int(x) * keys // 512))))
        length = max(length, end * RATE // 1000 + RATE // 10)
        work += frames
    if not notes or work > 100_000_000:
        raise ValueError("A source package is required for this chart.")
    mix = array("i", [0]) * length
    for offset, frames, pitch in notes:
        sample = piano_note(pitch)
        for i in range(frames):
            mix[offset+i] += sample[i] * min(RATE//10, frames-i) // (RATE//10)
    peak = max(26000, max(mix), -min(mix))
    pcm = array("h", (v * 26000 // peak for v in mix))
    if sys.byteorder != "little":
        pcm.byteswap()
    output = BytesIO()
    with wave.open(output, "wb") as wav:
        wav.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
        wav.writeframes(pcm.tobytes())
    return output.getvalue()


def build_musicxml(chart):
    parts = sections(chart)
    if fields(parts["[Metadata]"]).get("Source") != "MusicXML":
        return None
    audio, backgrounds = media(parts)
    if not audio.lower().endswith(".wav"):
        return None
    out = BytesIO()
    with ZipFile(out, "w", ZIP_DEFLATED, compresslevel=2) as package:
        package.writestr("ranked.osu", chart)
        package.writestr(audio, preview(parts))
        for name in set(backgrounds):
            if name.lower().endswith((".jpg", ".jpeg")):
                package.write(ROOT / "piano-cover.jpg", name)
            elif name.lower().endswith(".png"):
                package.write(ROOT / "piano-icon.png", name)
    return out.getvalue()


def store_download(db, revision, package, origin):
    db.execute("INSERT OR REPLACE INTO ranked_downloads (map,osz,origin,osz_sha256) VALUES (?,?,?,?)",
               (revision, package, origin, hashlib.sha256(package).hexdigest()))


def ensure_download(db, revision):
    if db.execute("SELECT 1 FROM ranked_downloads WHERE map=?", (revision,)).fetchone():
        return
    row = db.execute("SELECT content FROM charts WHERE map=?", (revision,)).fetchone()
    if row:
        try:
            package = build_musicxml(zlib.decompress(row[0]))
        except (ValueError, KeyError, IndexError, UnicodeError, csv.Error):
            return
        if package:
            store_download(db, revision, package, "Reconstructed preview")


# Keep the download policy in sync with PianoDownload.cs. Local imports have their own formats.
PACK_TYPES = frozenset(".osu .osb .wav .mp3 .ogg .flac .jpg .jpeg .png .webp .mp4 .avi .m4v .webm "
                       ".musicxml .xml .abc .mid .midi .bmson .txt .md".split())


def check_entries(entries):
    if len(entries) > 10000 or sum(e.file_size for e in entries) > 1024**3:
        raise ValueError("Package too large.")
    paths = set()
    for entry in entries:
        name = entry.filename.removesuffix("/")
        parts = name.split("/")
        kind = S_IFMT(entry.external_attr >> 16)
        if (asset_name(name) != name or ":" in name or any(part.endswith((" ", ".")) for part in parts)
                or name.casefold() in paths or entry.flag_bits & 1 or kind not in (0, S_IFDIR if entry.is_dir() else S_IFREG)):
            raise ValueError("Invalid or duplicate archive entry.")
        paths.add(name.casefold())
        if entry.is_dir():
            if entry.file_size:
                raise ValueError("Invalid directory entry.")
            continue
        extension = Path(name).suffix.lower()
        if extension not in PACK_TYPES:
            raise ValueError("Unsupported file type in beatmap archive.")
        if extension == ".osu" and (len(parts) != 1 or entry.file_size > 16 * 1024**2):
            raise ValueError("Invalid chart in pack.")


def validate_pack(path):
    """Check a complete playable set before publishing it in the song browser."""
    try:
        with ZipFile(path) as source:
            entries = source.infolist()
            check_entries(entries)
            files = {asset_name(e.filename) for e in entries if not e.is_dir()}
            charts = [e for e in entries if e.filename.lower().endswith(".osu")]
            if not charts:
                raise ValueError("The pack contains no charts.")
            for entry in charts:
                parts = sections(source.read(entry))
                if not (parts[""] and parts[""][0].startswith("osu!piano v1 columns=") or
                        fields(parts["[General]"]).get("Mode") == "piano"):
                    raise ValueError("Expected a native Piano chart.")
                audio, backgrounds = media(parts)
                if not {audio, *backgrounds} <= files:
                    raise ValueError("The pack is missing referenced media.")
            if source.testzip() is not None:
                raise ValueError("The package is damaged.")
    except BadZipFile as error:
        raise ValueError("Select a valid OSZ archive.") from error


def install_package(db, file, selected=None, include_unranked=False):
    """Attach original media to matching native revisions in an operator-supplied OSZ."""
    count = 0
    try:
        with ZipFile(file) as source:
            entries = source.infolist()
            check_entries(entries)
            charts = [e for e in entries if e.filename.lower().endswith(".osu")]
            for entry in charts:
                chart = source.read(entry)
                revision = hashlib.sha256(chart).hexdigest()
                if selected and selected != revision:
                    continue
                if not db.execute("SELECT 1 FROM chart_pp WHERE map=? AND identity IS NOT NULL AND map NOT IN (SELECT map FROM map_visibility WHERE state='deleted') AND (native_ranked=1 OR ?)", (revision, include_unranked or selected == revision)).fetchone():
                    continue
                parts = sections(chart)
                audio, backgrounds = media(parts)
                media_files = {audio, *backgrounds}
                if not media_files <= set(source.namelist()):
                    raise ValueError("The package is missing referenced audio or artwork.")
                out = BytesIO()
                with ZipFile(out, "w", ZIP_DEFLATED, compresslevel=2) as package:
                    package.writestr("ranked.osu", chart)
                    for asset in entries:
                        if asset.is_dir() or asset in charts:
                            continue
                        # Single-chart archives may also use keysounds or storyboard assets.
                        if len(charts) == 1 or asset.filename in media_files or asset.filename.startswith("Sources/"):
                            package.writestr(asset.filename, source.read(asset))
                store_download(db, revision, out.getvalue(), "Song pack" if include_unranked else "Original package")
                count += 1
    except BadZipFile as error:
        raise ValueError("Select a valid .osz archive.") from error
    if not count:
        raise ValueError("No matching native revision was found in this archive.")
    return count
