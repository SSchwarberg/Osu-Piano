import base64
import hashlib
import json
import sqlite3
import zlib
from contextlib import closing
import tempfile
from io import BytesIO
from zipfile import ZipFile
import piano_releases as releases
from types import SimpleNamespace
import unittest
import uuid
from pathlib import Path
from unittest.mock import Mock, patch

import piano_moderation as moderation
from piano_server import DISCORD_INVITE, Handler, initialise, set_native_rank
from piano_live import LiveSessions
from piano_pp import key_factor


class QuietHandler(Handler):
    def log_message(self, *args):
        pass


class ScoreServiceTest(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        path = Path(temp.name) / "scores.sqlite3"
        initialise(path)
        self.server = SimpleNamespace(database=path, song_packs=path.parent / "song-packs")
        self.user_ids = {}
        self.play = dict(id=str(uuid.uuid4()), map="a"*64, player="Piano player", total=12345,
                         accuracy=1, stars=2.15, combo=10, hits=[10, 0, 0, 0, 0, 0],
                         modsJson='[{"acronym":"NF"}]', date="2026-11-24T12:00:00Z",
                         pitches=list(range(21, 109)), frames=[dict(time=123, lanes=[0, 47, 87])])

    def api(self, path, data=None, headers=None, binary=False):
        if headers is None and data is not None and path in ("scores", "players"):
            uid = self.user_ids.setdefault(data["player"], data.get("userId", 100 + len(self.user_ids)))
            headers = {"X-Piano-User-Id": str(uid)}
        body = data if isinstance(data, bytes) else b"" if data is None else json.dumps(data).encode()
        method = "GET" if data is None else "POST"
        extra = "".join(f"{key}: {value}\r\n" for key, value in (headers or {}).items())
        target = path if path.startswith("/") else "/v1/" + path
        content_type = "application/octet-stream" if isinstance(data, bytes) else "application/json"
        wire = (f"{method} {target} HTTP/1.0\r\nContent-Type: {content_type}\r\n"
                f"{extra}Content-Length: {len(body)}\r\n\r\n").encode() + body
        connection = Mock()
        connection.makefile.return_value = BytesIO(wire)
        result = BytesIO()
        connection.sendall.side_effect = result.write
        QuietHandler(connection, ("localhost", 0), self.server)
        headers, payload = result.getvalue().split(b"\r\n\r\n", 1)
        self.response_headers = headers.split(b"\r\n")[1:]
        self.status = int(headers.split()[1])
        if binary:
            return payload
        return json.loads(payload) if payload else None

    def admin(self, action):
        with patch.dict("os.environ", {"PIANO_ADMIN_PASSWORD": "test"}):
            return self.api("/admin/data", action, {"Authorization": "Basic YWRtaW46dGVzdA==", "X-Piano-Admin": "1"})

    def test_admin_password_change_survives_restart_and_revokes_old_access(self):
        new = "A different café password!"
        request = {"action": "change-password", "current": "test", "new": new}
        self.api("/admin/data", request)
        self.assertEqual(self.status, 401)
        self.admin(dict(request, current="wrong"))
        self.assertEqual(self.status, 400)
        self.admin(dict(request, new="short"))
        self.assertEqual(self.status, 400)
        self.assertEqual(self.admin(request), {})
        initialise(self.server.database)
        self.admin(request)
        self.assertEqual(self.status, 401)
        header = "Basic " + base64.b64encode(("admin:" + new).encode()).decode()
        for route in ("/admin", "/admin?asset=piano.js", "/admin/data?view=users"):
            self.api(route, headers={"Authorization": header}, binary=True)
            self.assertEqual(self.status, 200)
        self.api("/admin/data", dict(request, current=new), {"Authorization": header})
        self.assertEqual(self.status, 403)
        self.api("/admin/data", dict(request, current=new, new="Another new password"),
                 {"Authorization": header, "X-Piano-Admin": "1"})
        self.assertEqual(self.status, 200)
        self.api("/admin", headers={"Authorization": header}, binary=True)
        self.assertEqual(self.status, 401)

    def test_admin_backup_report_is_optional(self):
        report = self.server.database.parent / "report.json"
        self.server.monitor = Mock()
        self.server.monitor.report.return_value = {}
        with patch("piano_server.BACKUP_REPORT", None):
            self.assertIsNone(self.admin(None)["backups"])
        with patch("piano_server.BACKUP_REPORT", report):
            self.assertIsNone(self.admin(None)["backups"])
            report.write_text('{"runs": []}')
            self.assertEqual(self.admin(None)["backups"], {"runs": []})
            history = {"runs": [{"result": "Failed", "reason": "Out of memory", "snapshot": None,
                                 "peakMemoryBytes": 1288490188}]}
            report.write_text(json.dumps(history))
            self.api("/admin/data", binary=True)
            self.assertEqual(self.status, 401)
            self.assertEqual(self.admin(None)["backups"], history)

    def test_admin_loads_matching_dashboard_assets(self):
        headers = {"Authorization": "Basic YWRtaW46dGVzdA=="}
        with patch.dict("os.environ", {"PIANO_ADMIN_PASSWORD": "test"}):
            page = self.api("/admin", headers=headers, binary=True)
            for name in ("piano.js", "piano.css"):
                route = "/admin?asset=" + name
                self.assertIn(route.encode(), page)
                self.assertEqual(self.api(route, headers=headers, binary=True), Path(__file__).with_name(name).read_bytes())
                self.api(route, binary=True)
                self.assertEqual(self.status, 401)
            self.api("/admin?asset=piano_server.py", headers=headers)
            self.assertEqual(self.status, 404)

    def test_song_browser_tracks_uploaded_files(self):
        folder = self.server.database.parent / "uploads"
        self.server.song_packs = folder
        self.assertEqual(self.api("song-packs"), [])
        folder.mkdir()
        path = folder / "any filename.OSZ"
        (folder / "incomplete.osz").write_bytes(b"interrupted upload")

        def upload(title):
            with ZipFile(path, "w") as pack:
                pack.writestr("custom.osu", f"osu!piano v1 columns=37\n[Metadata]\nTitle:{title}\n"
                              "Version:My song\n[Difficulty]\nCircleSize:37\n")

        upload("Uploaded today")
        row, = self.api("song-packs")
        self.assertEqual((row["title"], row["keys"], row["songs"]), ("Uploaded today", [37], ["My song"]))
        self.assertEqual(self.api(row["download"], binary=True), path.read_bytes())
        self.assertEqual(row["sha256"], hashlib.sha256(path.read_bytes()).hexdigest())
        details, = self.api("song-packs?library=1")[0]["charts"]
        with ZipFile(path) as archive:
            self.assertEqual(details["revision"], hashlib.sha256(archive.read("custom.osu")).hexdigest())
        self.assertEqual((details["title"], details["difficulty"], details["keys"]), ("Uploaded today", "My song", 37))
        upload("Replacement pack")
        self.api(row["download"])
        self.assertEqual(self.status, 404)
        changed, = self.api("song-packs")
        self.assertEqual(changed["title"], "Replacement pack")
        self.assertNotEqual(changed["sha256"], row["sha256"])
        path.unlink()
        self.assertEqual(self.api("song-packs"), [])

    def test_legacy_osz_checksum_migration(self):
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("DROP TABLE ranked_downloads")
            db.execute("CREATE TABLE ranked_downloads (map TEXT PRIMARY KEY, osz BLOB NOT NULL, origin TEXT NOT NULL)")
            db.execute("INSERT INTO ranked_downloads VALUES (?,?,?)", ("a"*64, b"example", "Original package"))
        initialise(self.server.database)
        initialise(self.server.database)
        with closing(sqlite3.connect(self.server.database)) as db:
            self.assertEqual(db.execute("SELECT osz,osz_sha256 FROM ranked_downloads").fetchone(),
                             (b"example", hashlib.sha256(b"example").hexdigest()))

    def test_reject_unsupported_pack_entries(self):
        import piano_packages
        import piano_song_packs
        folder = self.server.song_packs
        folder.mkdir()
        path = folder / "test.osz"
        for name in ("program.dll", "folder/../extra.png", "nested.zip", "Song.OGG", "child/chart.osu"):
            with self.subTest(name=name):
                with ZipFile(path, "w") as archive:
                    archive.writestr("song.ogg", b"audio")
                    archive.writestr("map.osu", "osu!piano v1 columns=25\n[General]\nAudioFilename:song.ogg")
                    archive.writestr(name, b"extra")
                with self.assertRaises(ValueError):
                    piano_packages.validate_pack(path)
                self.assertIsNone(piano_song_packs.describe(path, name, path.stat().st_size))

    def test_discord_invite(self):
        self.assertRegex(DISCORD_INVITE, r"^https://discord\.gg/[a-zA-Z0-9_-]+$")
        for path in ("/discord", "/discord?next=https://example.com"):
            self.assertEqual(self.api(path, binary=True), b"")
            self.assertEqual(self.status, 302)
            self.assertIn(b"Location: " + DISCORD_INVITE.encode(), self.response_headers)
            self.assertIn(b"Cache-Control: no-store", self.response_headers)

        page = self.api("/", binary=True)
        self.assertNotIn(b"discord.gg/", page)

    def test_public_banner_and_flag_asset(self):
        page = self.api("/", binary=True).decode()
        self.assertNotIn("Coming soon", page)
        self.assertRegex(page, r'<div class="cover-copy">\s*<h1 id="cover-title">osu!piano</h1>')
        self.assertIn('id="releases-link" href="/releases"', page)
        sprite = self.api("country-flags.webp", binary=True)
        self.assertIn(b"Content-Type: image/webp", self.response_headers)
        self.assertEqual(sprite[8:12], b"WEBP")

    def test_migrate_linked_account_and_keep_id_block(self):
        self.known_fixture_maps()
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("CREATE TABLE upload_accounts(user_id INTEGER, name TEXT, credential TEXT)")
            db.execute("INSERT INTO upload_accounts VALUES (17,'Alice','obsolete')")
            db.execute("INSERT INTO upload_blocks VALUES (17)")
        initialise(self.server.database)
        self.api("scores", dict(self.play, player="Renamed"), {"X-Piano-User-Id": "17"})
        self.assertEqual(self.status, 403)
        self.assertEqual(self.admin(dict(action="unblock-uploads", owner="Alice", value=17)), {})
        self.api("scores", dict(self.play, player="Renamed"), {"X-Piano-User-Id": "17"})
        self.assertEqual(self.status, 200)
        self.assertEqual(self.api("rankings")["rows"][0][1], "Alice")

    def test_prunes_existing_database_and_keeps_retry_identity(self):
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("ALTER TABLE scores DROP COLUMN fingerprint")
            for total in range(55):
                score = dict(self.play,id=str(uuid.uuid4()),total=total)
                db.execute("INSERT INTO scores(id,player,map,total,accuracy,pp,replay) VALUES(?,?,?,?,?,?,?)",
                           (score["id"],score["player"],score["map"],total,1,0,zlib.compress(json.dumps(score).encode())))
        initialise(self.server.database)
        initialise(self.server.database)
        with closing(sqlite3.connect(self.server.database)) as db:
            self.assertEqual(moderation.counts(db),dict(scores=55,users=1,replays=1))
            self.assertEqual(db.execute("SELECT min(total) FROM scores WHERE length(replay)>0").fetchone()[0],54)
            self.assertEqual(db.execute("SELECT count(*) FROM scores WHERE length(fingerprint)=32").fetchone()[0],54)

    def test_upgrade_keeps_one_replay_per_player_and_all_summaries(self):
        self.known_fixture_maps()
        winner = self.play
        self.api("scores", winner)
        # Reproduce the previous top 50 policy, including a stored compact upload fingerprint.
        old = dict(winner, id=str(uuid.uuid4()), player=winner["player"].upper(), total=100)
        signature = moderation.fingerprint([100, old])
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("PRAGMA user_version=4")
            db.execute("""INSERT INTO scores(id,player,map,total,accuracy,pp,replay,summary,fingerprint)
                          SELECT ?,?,map,?,accuracy,pp,?,summary,? FROM scores WHERE id=?""",
                       (old["id"], old["player"], old["total"], zlib.compress(json.dumps(old).encode()),
                        signature, winner["id"]))
        initialise(self.server.database)
        initialise(self.server.database)
        board, = self.api(f"maps/{winner['map']}/scores")
        self.assertEqual(board["id"], winner["id"])
        self.assertTrue(board["hasReplay"])
        self.assertEqual(self.api("players/Piano%20player/stats")["playCount"], 2)
        with closing(sqlite3.connect(self.server.database)) as db:
            self.assertEqual(db.execute("SELECT length(replay),fingerprint FROM scores WHERE id=?",
                                        (old["id"],)).fetchone(), (0, signature))

    def test_score_upload_requires_account_id_and_reserves_known_names(self):
        self.known_fixture_maps()
        for headers in ({}, {"Authorization": "Bearer obsolete"}, *(
                {"X-Piano-User-Id": value} for value in ("0", "1", "-2", "abc", "2147483648"))):
            self.api("scores", self.play, headers)
            self.assertEqual(self.status, 401)
        self.api("scores", self.play)
        self.assertEqual(self.status, 200)
        self.api("scores", self.play, {"X-Piano-User-Id": "17"})
        self.assertEqual(self.status, 409)
        self.api("players", dict(player="Other", userId=18), {"X-Piano-User-Id": "17"})
        self.assertEqual(self.status, 403)

    def test_full_autoplay_and_invalid_training_combinations_stay_local(self):
        self.known_fixture_maps()
        for mods in (["AT"], ["AT", "HPP"], ["APL", "APR"], ["SM", "SM"], ["UNKNOWN"]):
            self.api("scores", dict(self.play, modsJson=json.dumps([dict(acronym=m) for m in mods])))
            self.assertEqual(self.status, 400)
        self.assertEqual(self.api(f"maps/{self.play['map']}/scores"), [])
        self.assertEqual(self.api("rankings")["rows"], [])

    def test_visual_guides_keep_full_score_and_pp(self):
        score = dict(self.approve(self.native(25)), modsJson="[]")
        route = f"maps/{score['map']}"
        self.assertTrue(self.api(route + "/submission-policy?details=1&training=1")["rankedGuides"])
        normal_pp = self.api("scores", score)["pp"]
        self.assertGreater(normal_pp, 0)
        for names in (["HPP"], ["HMG"], ["HMG", "HPP"]):
            mods = json.dumps([dict(acronym=name) for name in names])
            play = dict(score, id=str(uuid.uuid4()), total=800000, modsJson=mods, player="+".join(names))
            self.assertAlmostEqual(self.api("scores", play)["pp"], normal_pp)
            row, = self.api(route + "/scores?mods=" + ",".join(names))
            self.assertEqual(row["total"], 800000)
            self.assertAlmostEqual(row["pp"], normal_pp)
        self.assertAlmostEqual(self.api("scores", dict(score, id=str(uuid.uuid4()),
                               modsJson='[{"acronym":"HPP"},{"acronym":"NF"}]'))["pp"], normal_pp * .75)

    def test_pedal_challenge_preserves_client_penalty_and_normal_note_pp(self):
        score = dict(self.approve(self.native(25)), modsJson="[]")
        route = f"maps/{score['map']}"
        self.assertTrue(self.api(route + "/submission-policy?details=1&training=1")["pedalChallenge"])
        normal_pp = self.api("scores", score)["pp"]
        play = dict(score, id=str(uuid.uuid4()), total=950000, unmodifiedTotal=1000000, modsJson='[{"acronym":"PC"}]', player="Pedal")
        replay = {k: play.pop(k) for k in ("frames", "pitches")}
        play.update(keyCount=len(replay["pitches"]), elapsedMs=0, replayKey=uuid.uuid4().hex)
        result = self.api("scores", play)
        self.assertAlmostEqual(result["pp"], normal_pp)
        self.assertTrue(result["needsReplay"])
        self.api("scores", dict(play, replay=replay))
        recording = self.api("replays/" + play["id"])
        self.assertEqual((recording["total"], recording["unmodifiedTotal"]), (950000, 1000000))
        row, = self.api(route + "/scores?mods=PC")
        self.assertEqual(row["total"], 950000)

    def test_training_is_visible_with_reduced_score_and_zero_pp(self):
        score = self.approve(self.native(25))
        route = f"maps/{score['map']}/scores"
        for acronym in ("SM", "APL", "APR", "RW"):
            mods = json.dumps([dict(acronym="HD"), dict(acronym=acronym)])
            play = dict(score, id=str(uuid.uuid4()), total=800000, modsJson=mods, player=acronym)
            self.assertEqual(self.api("scores", play)["pp"], 0)
            row, = self.api(route + "?mods=" + ",".join(sorted(["HD", acronym])))
            self.assertEqual((row["total"], row["pp"], row["modsJson"]), (200000, 0, mods))
            self.assertEqual(self.api("replays/" + play["id"])["total"], 200000)
        self.assertEqual(len(self.api(route)), 4)
        self.assertEqual(len(self.api("rankings")["rows"]), 4)
        with closing(sqlite3.connect(self.server.database)) as db:
            self.assertEqual(db.execute("SELECT max(base_pp),max(pp) FROM scores").fetchone(), (0, 0))

    def test_training_summary_and_replay_are_penalised_once_without_displacing_pp(self):
        score = self.approve(self.native(25))
        normal_pp = self.api("scores", score)["pp"]
        self.assertGreater(normal_pp, 0)
        route = f"maps/{score['map']}"
        self.assertTrue(self.api(route + "/submission-policy?details=1&training=1")["trainingScores"])
        mods = json.dumps([dict(acronym="HPP"), dict(acronym="HMG"), dict(acronym="RW"), dict(acronym="APL")])
        play = dict(score, id=str(uuid.uuid4()), modsJson=mods, keyCount=88, elapsedMs=0,
                    replayKey=uuid.uuid4().hex, unmodifiedTotal=800000, total=50000)
        replay = {k: play.pop(k) for k in ("frames", "pitches")}
        self.assertEqual(self.api("scores", play), dict(pp=0, needsReplay=True))
        self.api("scores", dict(play, total=50001, replay=replay))
        self.assertEqual(self.status, 409)
        self.assertEqual(self.api("scores", dict(play, replay=replay)), dict(pp=0, needsReplay=False))
        row, = self.api(route + "/scores")
        self.assertEqual((row["total"], row["pp"]), (50000, 0))
        self.assertEqual(self.api("replays/" + play["id"])["total"], 50000)
        stats = self.api("players/piano%20player/stats")
        self.assertAlmostEqual(stats["pp"], normal_pp)
        self.assertAlmostEqual(stats["bestPerformances"][0]["pp"], normal_pp)
        self.assertAlmostEqual(self.api("rankings")["rows"][0][3], normal_pp)
        self.assertEqual(self.api("rankings?scope=score")["rows"][0][10], 50000)
        # Inflating the submitted total cannot bypass the ceiling for two training mods.
        self.api("scores", dict(play, id=str(uuid.uuid4()), total=900000, unmodifiedTotal=1000000))
        self.assertEqual(self.api(route + "/scores")[0]["total"], 62500)

    def test_mania_pp_mods_on_ranked_chart(self):
        score = self.approve(self.native(25))
        def play(mods):
            return self.api("scores", dict(score, id=str(uuid.uuid4()), modsJson=json.dumps(mods)))["pp"]
        base = play([])
        self.assertGreater(base, 0)
        for acronym, settings, factor in (
                ("EZ", {}, .5), ("EZ", {"retries": 1}, 0), ("NF", {}, .75), ("NR", {}, 0), ("HR", {}, 0),
                ("HT", {}, 1), ("DT", {"adjust_pitch": True}, 1), ("DT", {"speed_change": 1.25}, 0),
                ("HT", {"speed_change": .8}, 0), ("HD", {}, 1), ("FI", {}, 1), ("SD", {}, 1),
                ("PF", {"require_perfect_hits": True}, 1)):
            with self.subTest(acronym=acronym, settings=settings):
                self.assertAlmostEqual(play([dict(acronym=acronym, settings=settings)]), base * factor)
        self.assertAlmostEqual(play([dict(acronym="NF"), dict(acronym="EZ")]), base * .375)

    def test_existing_mod_pp_corrected_once(self):
        score = self.approve(self.native(25))
        for index, acronym in enumerate(("EZ", "NR", "NF")):
            self.api("scores", dict(score, id=str(uuid.UUID(int=index)), modsJson=json.dumps([dict(acronym=acronym)])))
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("UPDATE scores SET base_pp=100,pp=80")
            db.execute("PRAGMA user_version=3")
        initialise(self.server.database)
        initialise(self.server.database)
        with closing(sqlite3.connect(self.server.database)) as db:
            self.assertEqual(db.execute("SELECT base_pp,pp FROM scores ORDER BY id").fetchall(),
                             [(50,40),(0,0),(100,80)])

    def test_alias_reset_and_name_color(self):
        self.known_fixture_maps()
        self.api("scores", dict(self.play, player="IamBaum"))
        request = dict(action="alias", owner="IamBaum")
        for reset in ("", "  ", "IamBaum", "iambaum"):
            self.assertEqual(self.admin(dict(request, value="Stage", nameColor="#CC33AA")), {})
            self.assertEqual(self.api("rankings")["nameColors"], {"Stage": "#cc33aa"})
            self.assertEqual(self.admin(dict(request, value=reset)), {})
            board, = self.api(f"maps/{self.play['map']}/scores")
            self.assertEqual((board["player"], board["userId"], board["nameColor"]), ("IamBaum", 100, "#cc33aa"))
        self.admin(dict(request, value="Oops", nameColor="invalid"))
        self.assertEqual(self.status, 400)
        self.assertEqual(self.api("rankings")["nameColors"], {"IamBaum": "#cc33aa"})
        self.assertEqual(self.admin(dict(request, value="", nameColor=None)), {})
        self.assertEqual(self.api("rankings")["nameColors"], {})

    def test_hand_preview_and_setup_on_overview(self):
        page = self.api("/", binary=True).decode()
        features = page.split('id="features"', 1)[1].split("</section>", 1)[0]
        headings = ("Find a song", "Play at your pace", "See where you stand", "Hand Position Preview",
                    "Practice a passage", "Play with sustain", "Keep piano up to date")
        positions = [features.index(f"<h2>{heading}</h2>") for heading in headings]
        self.assertEqual(positions, sorted(positions))
        self.assertNotIn("Turkish+March", features)
        self.assertNotIn("hand-caption", features)
        self.assertNotIn("<figcaption", features)
        self.assertIn('href="#hand-preview"', page)
        for value in ("Hand Position Preview", "/v1/turkish-march.mp4", "/v1/turkish-march.webp",
                      "Rewind", "Auto-Play Left", "Pedal Guide", "Pedal Challenge"):
            self.assertIn(value, features)
        guide = page.split('id="guide"', 1)[1].split("</section>", 1)[0]
        for value in ("Keyboard profiles", "Activate Profile", "Assign MIDI Key-Range", "MIDI CC64", "Pedal Challenge"):
            self.assertIn(value, guide)
        poster = self.api("turkish-march.webp", binary=True)
        self.assertIn(b"Content-Type: image/webp", self.response_headers)
        self.assertEqual(poster[8:12], b"WEBP")

    def test_gameplay_previews_support_seeking(self):
        for name in ("osu-piano-intro.mp4", "turkish-march.mp4"):
            video = Path(__file__).with_name(name).read_bytes()
            self.assertEqual(video[4:8], b"ftyp")
            for requested, start, end in (("0-99", 0, 100), ("-32", len(video) - 32, len(video))):
                body = self.api(name, headers={"Range": "bytes=" + requested}, binary=True)
                self.assertEqual(self.status, 206)
                self.assertEqual(body, video[start:end])
                self.assertIn(b"Content-Type: video/mp4", self.response_headers)
                self.assertIn(f"Content-Range: bytes {start}-{end-1}/{len(video)}".encode(), self.response_headers)
            self.api(name, headers={"Range": f"bytes={len(video)}-"}, binary=True)
            self.assertEqual(self.status, 416)

    def test_public_pages_and_legacy_bookmarks(self):
        for route in ("/", "/rankings", "/maps", "/releases"):
            self.assertIn(b'id="public-overview"', self.api(route, binary=True))
            self.assertEqual(self.status, 200)
        for tab, destination in (("overview", "/"), ("maps", "/maps"), ("releases", "/releases")):
            self.api("/rankings?tab=" + tab + "&search=two+words&page=2")
            self.assertEqual(self.status, 301)
            self.assertIn(("Location: " + destination + "?search=two+words&page=2").encode(), self.response_headers)

    def test_admin_alias_purge_and_read_controls(self):
        self.known_fixture_maps()
        self.api("scores", self.play)
        player = self.play["player"]
        request = dict(action="alias",owner=player,value="Anon")
        self.api("/admin/data",request)
        self.assertEqual(self.status,401)
        with patch.dict("os.environ", {"PIANO_ADMIN_PASSWORD":"test"}):
            self.api("/admin/data",request,{"Authorization":"Basic YWRtaW46dGVzdA=="})
        self.assertEqual(self.status,403)
        self.assertEqual(self.admin(request), {})
        self.assertEqual(self.api("rankings")["rows"][0][1],"Anon")
        self.assertFalse(self.api("rankings?username=piano")["rows"])
        self.assertEqual(self.api("players/Anon/stats")["playCount"],1)
        self.assertEqual(self.api("players/Piano%20player/stats")["playCount"],0)
        board = self.api(f"maps/{self.play['map']}/scores")[0]
        self.assertEqual((board["player"],board["userId"]),("Anon",None))
        self.assertEqual(self.api("replays/"+self.play["id"])["player"],"Anon")
        self.assertEqual(self.admin(dict(action="purge-score",owner=player,value=self.play["id"])),{})
        self.api("scores",self.play)
        self.assertEqual(self.status,409)
        self.api("replays/"+self.play["id"])
        self.assertEqual(self.status,404)
        self.api("scores", dict(self.play,id=str(uuid.uuid4())))
        self.assertEqual(self.api("rankings")["rows"][0][1],"Anon")
        self.assertEqual(self.admin(dict(action="purge-user",owner=player)),{})
        self.assertFalse(self.api("rankings")["rows"])
        with closing(sqlite3.connect(self.server.database)) as db:
            self.assertEqual(moderation.counts(db),dict(users=1,scores=0,replays=0))

    def test_publish_and_attach_large_osz(self):
        self.server.song_packs = self.server.database.parent / "song-packs"
        chart = b"osu!piano v1 columns=25\n[General]\nAudioFilename:song.ogg\n[Metadata]\nTitle:25K Song Pack 1\nVersion:Minuet\n[Difficulty]\nCircleSize:25\n[HitObjects]\n256,192,1000,1,0"
        payload = BytesIO()
        with ZipFile(payload,"w") as pack:
            pack.writestr("chart.osu", chart)
            pack.writestr("song.ogg", b"recording")
            pack.writestr("extra.wav", bytes(17*1024*1024))
        headers = {"Authorization":"Basic YWRtaW46dGVzdA==","X-Piano-Admin":"1","X-Piano-Filename":"25K%20Song%20Pack%201.osz"}
        score = self.approve(self.chart_score(chart.decode()))
        with patch.dict("os.environ", {"PIANO_ADMIN_PASSWORD":"test"}):
            self.assertEqual(self.api("/admin/package", payload.getvalue(), headers), {})
            self.assertEqual(self.api("song-packs")[0]["title"], "25K Song Pack 1")
            self.assertEqual(self.api("/admin/package", payload.getvalue(), dict(headers, **{"X-Piano-Revision":score["map"]})), {})
            self.api("/admin/package", b"bad replacement", headers)
            self.assertEqual(self.status, 400)
        self.assertEqual((self.server.song_packs / "25K Song Pack 1.osz").read_bytes(), payload.getvalue())
        with ZipFile(BytesIO(self.api("ranked-maps/"+score["map"]+".osz",binary=True))) as attached:
            self.assertEqual(attached.read("song.ogg"), b"recording")

    def test_unified_upload_ranks_complete_pack_or_nothing(self):
        self.server.song_packs = self.server.database.parent / "song-packs"
        headers = {"Authorization": "Basic YWRtaW46dGVzdA==", "X-Piano-Admin": "1",
                   "X-Piano-Filename": "two.osz", "X-Piano-Action": "rank"}
        chart = (b"osu!piano v1 columns=25\n[General]\nAudioFilename:song.ogg\n[Metadata]\n"
                 b"Title:Example\nVersion:One\n[Difficulty]\nCircleSize:25\n[HitObjects]\n256,192,1000,1,0")
        def archive(second):
            out = BytesIO()
            with ZipFile(out, "w") as pack:
                pack.writestr("one.osu", chart)
                pack.writestr("two.osu", second)
                pack.writestr("song.ogg", b"audio")
            return out.getvalue()

        with patch.dict("os.environ", {"PIANO_ADMIN_PASSWORD": "test"}):
            self.api("/admin/package", archive(chart + b"\ninvalid note"), headers)
            self.assertEqual(self.status, 400)
            self.assertFalse(self.api("ranked-maps")["rows"])
            self.assertFalse(self.api("song-packs"))
            good = archive(chart.replace(b"Version:One", b"Version:Two"))
            for _ in range(2):
                self.api("/admin/package", good, headers)
                self.assertEqual(self.status, 200)
                self.assertEqual(len(self.api("ranked-maps")["rows"]), 2)
                only, = self.api("song-packs")
                self.assertEqual(only["songs"], ["One", "Two"])
                self.assertEqual(self.api(only["download"], binary=True), good)

        hashes = sorted(hashlib.sha256(raw).hexdigest() for raw in (chart, chart.replace(b"Version:One", b"Version:Two")))
        target = dict(set=only["download"], revisions=hashes)
        # A stale selection must not apply a partial moderation change.
        self.admin(dict(target, revisions=hashes[:1], action="delete-map"))
        self.assertEqual(self.status, 400)
        self.assertEqual(self.api("ranked-maps/revisions"), hashes)
        self.assertEqual(self.admin(dict(target, action="hide-map")), {})
        self.assertEqual(self.api("song-packs"), [])
        self.assertEqual(self.api("native-maps/missing-stars"), [])
        self.assertEqual(self.admin(dict(target, action="show-map")), {})
        self.assertEqual(sorted(self.api("native-maps/missing-stars")), hashes)

        capable = {"X-Piano-Can-Report-Stars": "1"}
        def requested(download, headers=None):
            self.api(download, headers=headers, binary=True)
            self.assertEqual(self.status, 200)
            return [base64.b64decode(h.split(b": ", 1)[1]) for h in self.response_headers
                    if h.startswith(b"X-Piano-Report-Stars:")]
        self.assertEqual(requested(only["download"]), [])
        self.assertEqual(requested(only["download"], capable), [bytes([3])])
        self.assertEqual(requested(only["download"], capable), [])
        self.assertEqual(requested("song-packs/"+hashes[1]+".osz", capable), [])
        self.api("native-maps/missing-stars", {hashes[0]: 1.25})
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("UPDATE chart_pp SET stars_requested_until=0")
        self.assertEqual(requested(only["download"], capable), [bytes([2])])
        self.api("native-maps/missing-stars", {hashes[1]: 2.5})
        self.assertEqual(requested(only["download"], capable), [])

        for state in (False, True):
            self.assertEqual(self.admin(dict(target, action="set-map-rank", ranked=state)), {})
            self.assertEqual(self.api("ranked-maps/revisions"), hashes if state else [])
        self.assertEqual(self.admin(dict(target, action="delete-map")), {})
        self.assertEqual(self.api("ranked-maps/revisions"), [])
        self.assertEqual(self.api("song-packs"), [])

    def test_unranked_pack_search_stars_and_rank_toggle(self):
        self.server.song_packs = self.server.database.parent / "packs"
        raw = base64.b64decode(self.native(3)["chart"]).replace(b"[Metadata]", b"[Difficulty]\nCircleSize:88\n[General]\nAudioFilename:song.ogg\n[Metadata]")
        revision = hashlib.sha256(raw).hexdigest()
        out = BytesIO()
        with ZipFile(out, "w") as pack:
            pack.writestr("chart.osu", raw)
            pack.writestr("song.ogg", b"audio")
        headers = {"Authorization":"Basic YWRtaW46dGVzdA==", "X-Piano-Admin":"1",
                   "X-Piano-Filename":"set.osz", "X-Piano-Action":"publish"}
        with patch.dict("os.environ", {"PIANO_ADMIN_PASSWORD":"test"}):
            self.api("/admin/data",out.getvalue(),headers)
            self.assertEqual(self.status,200)
        entry, = self.api("native-maps?status=unranked")["rows"]
        self.assertEqual((entry[0],entry[5:]),(revision,[0,None]))
        self.assertEqual(self.api("native-maps?min=1")["rows"],[])
        route = "native-maps/missing-stars"
        self.assertEqual(self.api(route), [revision])
        self.api(route, {revision: 3.14, "bad": 1})
        self.assertEqual(self.status, 400)
        self.assertEqual(self.api(route), [revision])
        self.assertEqual(self.api(route, {revision: 3.14, "0"*64: 0}), {})
        self.assertEqual(self.api(route), [])
        self.assertEqual(self.api(route, {revision: 8.0}), {})
        self.assertEqual(self.api("native-maps?min=3&max=3.5")["rows"][0][-1], 3.14)
        self.api("scores", self.chart_score(raw.decode(), modsJson="[]"))
        self.assertEqual(self.api("native-maps?min=2.15&max=2.15")["rows"][0][-1],2.15)
        for state in (True,False):
            self.assertEqual(self.admin(dict(action="set-map-rank",map=revision,ranked=state)),{})
            self.assertEqual(len(self.api("native-maps?status=ranked")["rows"]),int(state))
            self.assertEqual(self.api("ranked-maps/revisions"), [revision] if state else [])
            entry, = self.api("song-packs")
            self.assertEqual(self.api(entry["download"],binary=True),out.getvalue())

    def test_map_catalogue_visibility_counts_and_pack_downloads(self):
        from piano_server import index_existing_packs
        pack = BytesIO()
        charts = []
        with ZipFile(pack, "w") as archive:
            archive.writestr("song.ogg", b"recording")
            for i in range(3):
                raw = base64.b64decode(self.native(3+i)["chart"]).replace(b"[Metadata]",
                    f"[General]\nAudioFilename:song.ogg\n[Metadata]\nVersion:Level {i}".encode())
                archive.writestr(f"{i}.osu", raw)
                charts.append(self.chart_score(raw.decode()))
        self.api("scores", self.native(2, title="Score-only chart"))
        with patch.dict("os.environ", {"PIANO_ADMIN_PASSWORD":"test"}):
            headers = {"Authorization":"Basic YWRtaW46dGVzdA==", "X-Piano-Admin":"1"}
            def maps():
                return self.api("/admin/data?view=maps", headers=headers)
            self.assertEqual(maps()["rows"], [])
            self.api("/admin/package", pack.getvalue(), dict(headers, **{"X-Piano-Filename":"Set.osz","X-Piano-Action":"publish"}))
            self.assertEqual(self.status, 200)
            for i in (0,0,1,1,2):
                self.api("scores",dict(charts[i], id=str(uuid.uuid4())))
            revision = charts[0]["map"]
            self.assertEqual(maps()["players"][revision], 3)
            self.assertEqual(self.api("native-maps")["players"][revision], 3)
            original = self.api("song-packs")[0]["download"]
            group, = self.api("native-maps?group=sets")["rows"]
            self.assertEqual((group["download"], group["players"], len(group["charts"])), (original, 3, 3))
            admin_group, = self.api("/admin/data?view=maps&group=sets", headers=headers)["rows"]
            self.assertEqual(admin_group["key"], group["key"])
            self.assertEqual(self.api("native-maps?group=sets&search=Missing")["rows"], [])
            self.assertEqual(self.api("native-maps?group=sets&page=2")["rows"], [])
            self.api(original,binary=True)
            self.assertEqual([r[6] for r in maps()["rows"]], [1,1,1])
            self.api("song-packs/"+revision+".osz",binary=True)
            self.assertEqual(next(r[6] for r in maps()["rows"] if r[0]==revision),2)
            self.assertEqual(self.admin(dict(action="set-map-rank",map=revision,ranked=True)),{})
            self.assertEqual(self.api("ranked-maps/revisions"), [revision])
            for action in ("hide-map","show-map","delete-map"):
                self.assertEqual(self.admin(dict(action=action,map=revision)),{})
                active = action == "show-map"
                self.assertEqual(self.api("ranked-maps/revisions"), [revision] if active else [])
                self.assertEqual(len(self.api("native-maps")["rows"]), 3 if active else 2)
                group, = self.api("native-maps?group=sets")["rows"]
                self.assertEqual(len(group["charts"]), 3 if active else 2)
                self.assertEqual(group["download"], original if active else None)
                self.api(original,binary=True)
                self.assertEqual(self.status, 200 if active else 404)
                entries = self.api("song-packs?library=1")
                self.assertEqual(len(entries), 1 if active else 2)
                self.assertEqual({c["revision"] for pack in entries for c in pack["charts"]},
                                 {c["map"] for c in charts if active or c["map"] != revision})
                self.assertTrue(all(entry["keys"] == [88] for entry in entries))
                self.api("song-packs/"+revision+".osz",binary=True)
                self.assertEqual(self.status, 200 if active else 404)
            index_existing_packs(self.server.database,self.server.song_packs)
            self.assertEqual(len(maps()["rows"]), 2)
            self.assertEqual(len(self.api("maps/"+revision+"/scores")),1)

    def test_submission_policy_and_score_only_review(self):
        native = self.native(6)
        raw = "osu file format v14\n[General]\nMode:3\n[Metadata]\nTitle:Converted"
        score = self.chart_score(raw,sourceRanked=True)
        revision = score["map"]
        route = f"maps/{revision}/submission-policy"
        self.assertEqual(self.api(route),"unseen")
        self.api("scores",dict(score,sourceRanked=False))
        self.assertEqual(self.status,403)
        self.api("scores",dict(native,sourceRanked=True))
        self.assertEqual(self.status,403)
        self.publish(native)
        self.assertEqual(self.api("maps/"+native["map"]+"/submission-policy"),"native")
        self.api("scores",native)
        self.assertEqual(self.status,200)
        self.api("scores",score)
        self.assertEqual(self.api(route),"ranked")
        with patch.dict("os.environ", {"PIANO_ADMIN_PASSWORD":"test"}):
            def uploads(scope=""):
                return self.api("/admin/data?view=uploads&scope="+scope, headers={"Authorization":"Basic YWRtaW46dGVzdA=="})["rows"]
            self.assertEqual([row[0] for row in uploads()],[revision])
            self.assertEqual(self.admin(dict(action="exclude-upload",map=revision)),{})
            self.assertFalse(uploads())
            self.assertEqual(uploads("excluded")[0][0],revision)
            self.assertEqual(self.admin(dict(action="blacklist-upload",map=revision)),{})
            self.assertEqual(self.api(route),"blocked")
            self.api("scores",dict(score,id=str(uuid.uuid4())))
            self.assertEqual(self.status,403)
            self.assertEqual(self.admin(dict(action="delete-upload",map=revision)),{})
            self.assertEqual(uploads("blacklisted")[0][-1],0)
            self.assertFalse(self.api(f"maps/{revision}/scores"))
            self.assertEqual(self.api(route),"blocked")
            self.assertEqual(self.admin(dict(action="restore-upload",map=revision)),{})
            self.assertEqual(self.api(route),"ranked")
            self.api("scores",score)
            self.assertEqual(self.status,409)

    def test_loved_conversions_receive_pp_and_respect_moderation(self):
        source = "osu file format v14\n[General]\nMode:3\n[Metadata]\nTitle:Loved conversion"
        score = self.chart_score(source, sourceRanked=False, sourceLoved=True, sourceOnlineId=123)
        route = f"maps/{score['map']}/submission-policy"
        self.api("scores", dict(score, sourceOnlineId=-1))
        self.assertEqual(self.status, 400)
        self.api("scores", dict(score, sourceRanked=True, sourceLoved=False, sourceOnlineId=0))
        self.assertEqual(self.status, 403)
        pp = self.api("scores", score)["pp"]
        self.assertGreater(pp, 0)
        ranked = self.chart_score(source + " Ranked", sourceRanked=True, sourceOnlineId=456)
        self.assertEqual(self.api("scores", ranked)["pp"], pp)
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("UPDATE chart_pp SET ranked=0,status_source='Previous server status' WHERE map=?", (score["map"],))
        self.assertEqual(self.api(route), "unranked")
        self.assertEqual(self.api(route + "?source=loved"), "loved")
        self.assertEqual(self.api("scores", dict(score, id=str(uuid.uuid4())))["pp"], pp)
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("UPDATE chart_pp SET ranked=0,status_source='Admin review' WHERE map=?", (score["map"],))
        self.assertEqual(self.api(route + "?source=loved"), "unranked")
        self.api("scores", dict(score, id=str(uuid.uuid4())))
        self.assertEqual(self.status, 403)

    def test_votes_require_play_and_follow_each_revision(self):
        first = self.publish(self.native(3))
        second = self.approve(self.native(4))
        revision = first["map"]
        vote = f"maps/{revision}/vote"
        self.api(vote, {"vote":1})
        self.assertEqual(self.status,401)
        self.api("scores", first)
        account = {"X-Piano-User-Id":str(self.user_ids[first["player"]])}
        self.assertEqual(self.api(vote, headers=account), dict(eligible=True,vote=0))
        self.api(f"maps/{second['map']}/vote", {"vote":1}, account)
        self.assertEqual(self.status,403)
        self.api(vote, {"vote":True}, account)
        self.assertEqual(self.status,400)
        for _ in range(2):
            self.assertEqual(self.api(vote, {"vote":1}, account)["vote"],1)
        self.assertEqual(self.api("native-maps")["votes"][revision],[1,0])
        self.assertEqual(self.api(vote, {"vote":-1}, account)["vote"],-1)
        self.api("scores",dict(first,id=str(uuid.uuid4()),player="Second"))
        other = {"X-Piano-User-Id":str(self.user_ids["Second"])}
        self.api(vote, {"vote":1}, other)
        self.assertEqual(self.api(vote, headers=account)["vote"],-1)
        self.assertEqual(self.api("native-maps")["votes"][revision],[1,1])
        self.admin(dict(action="hide-map",map=revision))
        self.api(vote, {"vote":1}, account)
        self.assertEqual(self.status,404)
        self.admin(dict(action="show-map",map=revision))
        self.assertEqual(self.api("native-maps")["votes"][revision],[1,1])
        self.admin(dict(action="delete-map",map=revision))
        self.publish(first)
        self.assertNotIn(revision,self.api("native-maps")["votes"])

    def test_client_versions_use_numeric_release_order_and_optional_build(self):
        from piano_server import request_versions
        with patch.dict("os.environ", {"PIANO_EXPECTED_CLIENT":"1.10.0+abcd"}):
            clients = ["1.9.0", "1.10-beta.2", "1.10", "1.10+abcd", "1.10.0+ffff", "2.0"]
            self.assertEqual(list(request_versions(clients)["statuses"].values()),
                             ["Outdated","Outdated","Build unreported","Current","Different build","Newer"])

    def test_ranked_musicxml_download_keeps_revision_and_follows_rank_status(self):
        chart = self.native(3, source="MusicXML")
        raw = base64.b64decode(chart["chart"]).replace(b"[Metadata]", b"[General]\nAudioFilename:song.wav\n[Metadata]")
        score = self.chart_score(raw.decode())
        self.approve(score)
        path = "ranked-maps/" + score["map"] + ".osz"
        self.assertEqual(self.api("ranked-maps?search=Example")["rows"][0][0], score["map"])
        entry, = self.api("song-packs?library=1")
        downloaded = self.api(path, binary=True)
        self.assertEqual(entry["sha256"], hashlib.sha256(downloaded).hexdigest())
        with ZipFile(BytesIO(downloaded)) as package:
            self.assertEqual(package.read("ranked.osu"), raw)
            audio = package.read("song.wav")
            self.assertEqual(audio[:4], b"RIFF")
            self.assertTrue(any(audio[44:]))
        supplied = BytesIO()
        with ZipFile(supplied, "w") as archive:
            archive.writestr("original.osu", raw)
            archive.writestr("song.wav", audio)
        self.assertEqual(self.admin(dict(action="attach-package", map=score["map"],
                                        archive=base64.b64encode(supplied.getvalue()).decode())), {})
        self.assertEqual(self.api("ranked-maps")["rows"][0][-1], "Original package")
        updated, = self.api("song-packs?library=1")
        self.assertEqual(updated["sha256"], hashlib.sha256(self.api(updated["download"], binary=True)).hexdigest())
        self.admin(dict(action="unrank-map",map=score["map"]))
        self.assertFalse(self.api("ranked-maps")["rows"])
        self.api(path)
        self.assertEqual(self.status,404)

    def test_moderation_search_scope_and_numeric_score_order(self):
        self.known_fixture_maps()
        self.api("scores", self.play)
        self.api("scores", dict(self.play,id=str(uuid.uuid4()),total=999))
        self.admin(dict(action="alias",owner=self.play["player"],value="Stage name"))
        uid = self.user_ids[self.play["player"]]
        self.admin(dict(action="block-uploads", owner=self.play["player"],value=uid))
        with closing(sqlite3.connect(self.server.database)) as db:
            for search in ("Stage",str(uid)):
                self.assertEqual(moderation.library(db,"users",search,1,scope="blocked",sort="scores")["rows"][0][0],self.play["player"])
            scores=moderation.library(db,"scores",self.play["player"],1,term="aaaa",scope="replay",sort="total")["rows"]
            self.assertEqual([r[3] for r in scores],[12345])
            self.assertFalse(moderation.library(db,"scores",self.play["player"],1,term="unknown")["rows"])
            with self.assertRaises(ValueError):
                moderation.library(db,"scores",self.play["player"],1,sort="invalid")

    def test_player_best_score_selection_precedes_sort_filters_and_pagination(self):
        charts = [f"{number:064x}" for number in range(28)]
        self.known_fixture_maps(charts)
        with closing(sqlite3.connect(self.server.database)) as db, db:
            def play(score_id, chart, pp, total, replay=b"", player="IamBaum"):
                db.execute("""INSERT INTO scores(id,map,player,pp,total,replay,accuracy,summary)
                    VALUES (?,?,?,?,?,?,0.9,'{"date":"2026-01-01"}')""", (score_id, chart, player, pp, total, replay))

            db.execute("UPDATE chart_pp SET identity=? WHERE map=?", (charts[0], charts[-1]))
            play("higher-pp", charts[0], 12, 499, b"replay")
            play("lower-total", charts[0], 9, 400)
            play("winner", charts[-1], 9, 500)
            play("other-player", charts[0], 10, 1000, player="Other")
            for n, chart in enumerate(charts[1:-1]):
                play(f"chart-{n}", chart, n + 10, n)
            def scores(page=1, **filters):
                return moderation.library(db, "scores", "IamBaum", page, **filters)
            for column in ("title", "total", "accuracy", "pp", "played", "replay"):
                for direction in ("asc", "desc"):
                    sort = column + "-" + direction
                    first = scores(sort=sort)
                    self.assertTrue(first["more"])
                    rows = first["rows"] + scores(2, sort=sort)["rows"]
                    self.assertEqual({r[0] for r in rows}, {"winner"} | {f"chart-{n}" for n in range(26)})
                    self.assertEqual(len(rows), 27)
                    if column in ("total", "pp"):
                        values = [r[3 if column == "total" else 7] for r in rows]
                        self.assertEqual(values, sorted(values, reverse=direction == "desc"))
            self.assertFalse(scores(scope="replay")["rows"])
            self.assertFalse(scores(term="higher-pp")["rows"])

    def test_catalogue_only_links_published_installable_assets(self):
        def release(tag, asset, draft=False):
            return dict(tag_name=tag, draft=draft, prerelease=False, published_at="2026-11-27T12:00:00Z",
                        assets=[dict(name=asset, state="uploaded", size=200)])
        batch = [release("v2.0.0", "osu.Game.Rulesets.Piano.dll", True),
                 release("v1.1.0", "songs.zip"), release("v1.0.0", "osu.Game.Rulesets.Piano.dll")]
        with patch.object(releases, "urlopen", return_value=BytesIO(json.dumps(batch).encode())):
            catalog = releases.fetch_releases()
        self.assertEqual([r["tag"] for r in catalog], ["v1.0.0"])
        self.assertTrue(catalog[0]["download"].endswith("/download/v1.0.0/osu.Game.Rulesets.Piano.dll"))

    def test_release_api_selects_highest_downloadable_stable_version(self):
        rows=[dict(tag="v"+v,version=v,prerelease=beta) for v,beta in [("1.9",False),("1.10",False),("2.0",True)]]
        with patch.object(releases,"_cached",None), patch.object(releases,"_expiry",0), patch.object(releases,"fetch_releases",return_value=rows) as fetch:
            self.assertEqual(self.api("releases/latest")["latest"]["tag"],"v1.10")
            self.assertEqual(self.api("releases/latest?channel=beta")["latest"]["tag"],"v2.0")
            self.assertEqual(self.api("releases")["releases"],rows)
            fetch.assert_called_once()

    def test_beta_order_and_stable_promotion(self):
        tags = ["v1.2.0-beta.2", "v1.1", "v1.2.0-beta.10", "v1.2.0-alpha.20"]
        def rows():
            return [dict(tag=t, version=t[1:], prerelease="-" in t) for t in tags]
        for winner in ["v1.2.0-beta.10", "v1.2.0-rc.1", "v1.2.0"]:
            if winner not in tags:
                tags.append(winner)
            with patch.object(releases, "_cached", None), patch.object(releases, "_expiry", 0), patch.object(releases, "fetch_releases", return_value=rows()):
                self.assertEqual(self.api("releases/latest?channel=beta")["latest"]["tag"], winner)
                self.assertEqual(self.api("releases/latest")["latest"]["tag"], "v1.2.0" if winner == "v1.2.0" else "v1.1")

    def test_admin_rank_replace_remove_is_atomic(self):
        first, second = self.native(24), self.native(25)
        self.api("scores",self.publish(first))
        self.assertEqual(self.admin(dict(action="rank-map",chart=first["chart"])),{})
        self.assertGreater(self.api("rankings")["rows"][0][3],0)
        self.admin(dict(action="replace-map",map=first["map"],chart="YWJj"))
        self.assertEqual(self.status,400)
        self.assertGreater(self.api("rankings")["rows"][0][3],0)
        self.assertEqual(self.admin(dict(action="replace-map",map=first["map"],chart=second["chart"])),{})
        self.assertEqual(self.api("rankings")["rows"][0][3],0)
        with closing(sqlite3.connect(self.server.database)) as db:
            self.assertEqual({r[0]:bool(r[4]) for r in moderation.library(db,"maps","",1)["rows"]},
                             {first["map"]:False,second["map"]:True})
        self.assertEqual(self.admin(dict(action="unrank-map",map=second["map"])),{})

    def test_deploy_health_probe_has_its_own_traffic_category(self):
        self.server.monitor = Mock()
        self.assertIs(self.api("health"), True)
        self.assertEqual(self.status, 200)
        self.assertEqual(self.server.monitor.record.call_args.args[:2], ("Health checks", 200))

    def test_traffic_details_survive_activity_restart_and_admin_reset(self):
        from piano_web import Monitor
        from piano_server import SERVER_VERSION
        def start():
            self.server.monitor = Monitor(self.server.database)
            self.server.monitor.stop.set()
            self.server.monitor.thread.join()
        start()
        self.api("releases/latest?channel=invalid", headers={"X-Piano-Client-Version": "1.2.0+abc"})
        for _ in range(205):
            self.api("health")
        start()
        monitor = self.server.monitor
        page = monitor.requests("7d", "Ruleset releases", True, 0)
        self.assertEqual(len(page["rows"]), 1)
        self.assertEqual(page["rows"][0][3], 400)
        self.assertEqual(page["rows"][0][5:], ("GET","/v1/releases/latest","Bad Request","1.2.0+abc",SERVER_VERSION))
        health = monitor.requests("1h","Health checks",False,0)
        self.assertEqual(health["rows"], [])
        totals = monitor.report("1h")["traffic"]
        self.assertEqual(next(row[1] for row in totals if row[0] == "Health checks"), 205)
        self.api("players/secret-name/stats?search=secret-name", headers={"X-Piano-Client-Version":"secret-name"})
        self.api("players/secret-name/invalid?user=secret-name", headers={"X-Piano-Client-Version":"secret-name"})
        self.assertNotIn("secret-name", str(monitor.requests("1h", "", False, 0)))
        self.api("/admin/data", {"action":"purge-traffic"})
        self.assertEqual(self.status, 401)
        self.assertTrue(monitor.report("1h")["traffic"])
        self.assertEqual(self.admin({"action":"purge-traffic"}), {})
        self.assertEqual(monitor.report("1h")["traffic"], [])
        self.assertEqual(monitor.requests("7d","",False,0)["rows"], [])
        self.assertIsNotNone(monitor.report("1h")["latest"])

    def test_username_search_preserves_rank_and_matches_literal_substrings(self):
        chart = self.approve(self.native(2, columns=25))
        for name, stars in (("Leader", 5), ("Straße_50%", 3), ("Third", 2)):
            self.api("players", {"player": name, "country": "DE"})
            self.api("scores", dict(chart, id=str(uuid.uuid4()), player=name, stars=stars))
        result = self.api("rankings?keys=21-35&country=DE&username=RASSE_50%25")
        self.assertEqual([row[:2] for row in result["rows"]], [[2, "Straße_50%"]])
        self.assertEqual(self.api("rankings?username=%25")["rows"], result["rows"])
        self.assertEqual(self.api("rankings?username=missing")["rows"], [])

    def test_in_game_rankings_use_profile_statistics(self):
        self.known_fixture_maps([self.play["map"], "b"*64])
        self.api("players", {"player": self.play["player"], "country": "DE"})
        for chart, accuracy in [(self.play["map"], 1), (self.play["map"], 0.9), ("b"*64, 0.91)]:
            self.api("scores", dict(self.play, id=str(uuid.uuid4()), map=chart, accuracy=accuracy))
            self.assertLess(self.status, 300)
        compact = self.api("rankings")["rows"]
        row, = self.api("rankings?details=1&country=DE")["rows"]
        self.assertEqual(row[:4], compact[0])
        self.assertAlmostEqual(row[4], (1 + 0.9 + 0.91) / 3)
        self.assertEqual(row[5:], [3, 1, 0, 1])
        self.assertEqual(self.api("rankings?details=1&country=AT")["rows"], [])

    def test_ranked_score_country_and_profile_links_use_existing_plays(self):
        self.known_fixture_maps()
        chart = self.approve(self.native(25))
        for player, country in (("Low", "DE"), ("High", "DE"), ("Solo", "AT")):
            self.api("players", dict(player=player, country=country))
        for player, score, total in (("Low", chart, 10), ("Low", chart, 20),
                                     ("Low", self.play, 1000), ("High", chart, 40), ("Solo", chart, 30)):
            self.api("scores", dict(score, player=player, total=total, id=str(uuid.uuid4())))
            self.assertEqual(self.status, 200)

        result = self.api("rankings?scope=score")
        self.assertEqual(result["scope"], "score")
        self.assertEqual([(r[1], r[9:]) for r in result["rows"]], [
            ("High", [40, 40, self.user_ids["High"]]), ("Solo", [30, 30, self.user_ids["Solo"]]),
            ("Low", [1030, 20, self.user_ids["Low"]])])
        countries = self.api("rankings?scope=country")["rows"]
        self.assertEqual([r[:4] for r in countries], [["DE", 2, 4, 60], ["AT", 1, 1, 30]])
        german = self.api("rankings?scope=performance&country=DE")["rows"]
        self.assertAlmostEqual(countries[0][4], sum(r[3] for r in german))
        self.admin(dict(action="alias", owner="Low", value="Anonymous"))
        anon, = self.api("rankings?scope=performance&username=Anonymous")["rows"]
        self.assertIsNone(anon[11])

    def test_public_rankings_pagination(self):
        names = [f"Player {rank}" for rank in range(1, 101)]
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.executemany("INSERT INTO scores(id,map,player,total,accuracy,pp,replay) VALUES (?,?,?,100,1,?,X'')",
                           [(str(rank), self.play["map"], name, 101 - rank) for rank, name in enumerate(names, 1)])

        first = self.api("rankings")
        self.assertTrue(first["more"])
        second = self.api("rankings?page=2")
        self.assertFalse(second["more"])
        for page, start in ((first, 0), (second, 50)):
            self.assertEqual([row[:2] for row in page["rows"]],
                             [[i + 1, names[i]] for i in range(start, start + 50)])

    def test_web_rankings_filter_before_chart_best(self):
        for name, country in (("Anna", "DE"), ("Bob", "AT")):
            self.api("players", {"player": name, "country": country})
        for name in ("Anna", "Bob"):
            for keys in (20, 21, 35, 36, 50, 51, 65, 66, 88):
                score = self.native(1, columns=keys)
                self.api("scores", dict(self.approve(score), player=name))
        total = self.api("rankings")["rows"]
        self.assertEqual([(r[0], r[1]) for r in total], [(1, "Anna"), (1, "Bob")])
        for low, high in ((21, 35), (36, 50), (51, 65), (66, 88)):
            rows = self.api(f"rankings?country=DE&keys={low}-{high}")["rows"]
            self.assertEqual(rows[0][:3], [1, "Anna", "DE"])
            self.assertEqual(len(rows), 1)
            self.assertAlmostEqual(rows[0][3], total[0][3] * key_factor(high))
        self.api("rankings?keys=20-40")
        self.assertEqual(self.status, 400)

    def test_live_presence_and_viewer_demand_are_separate(self):
        now = 0
        self.server.live = LiveSessions(lambda: now)
        self.server.monitor = Mock()
        path = "live/" + "1" * 32
        publisher = {"Authorization": "Bearer " + "2" * 32}
        batch = dict(sequence=0, frames=[], ended=False, metadata=dict(userId=42, map=self.play["map"],
                     pitches=self.play["pitches"], middleKeyOnRight=True, modsJson=""))
        def category():
            return self.server.monitor.record.call_args.args[0]
        self.assertEqual(self.api(path, batch, publisher), {"watching": False})
        self.assertEqual(category(), "Player presence updates")
        self.api("live/users/42")
        self.assertEqual(category(), "Spectator session lookups")
        self.assertEqual(self.api(path, dict(batch, sequence=1), publisher), {"watching": False})
        self.assertEqual(self.api(path)["frames"], [])
        self.assertEqual(category(), "Spectator frame reads")
        self.assertEqual(self.api(path, dict(batch, sequence=2), publisher), {"watching": True})
        self.api(path, dict(batch, sequence=3, frames=self.play["frames"]), publisher)
        self.assertEqual(category(), "Player replay uploads")
        now = 4
        received = self.api(path + "?after=2")
        self.assertEqual(received["frames"], self.play["frames"])
        self.assertEqual(received["ageMs"], 4000)
        now = 7
        self.assertEqual(self.api(path, dict(batch, sequence=4), publisher), {"watching": True})
        now = 10
        self.assertEqual(self.api(path, dict(batch, sequence=5), publisher), {"watching": False})

    def test_live_watch_retry_expire_and_high_lanes(self):
        now = 0
        self.server.live = LiveSessions(lambda: now)
        path = "live/" + "1" * 32
        publisher = {"Authorization": "Bearer " + "2" * 32}
        meta = dict(userId=42, map=self.play["map"], pitches=self.play["pitches"],
                    middleKeyOnRight=True, modsJson="")
        batch = dict(sequence=0, metadata=meta, ended=False, frames=self.play["frames"])
        self.api(path, batch, publisher)
        self.assertEqual(self.status, 200)
        self.assertEqual(self.api("live/users/42"), dict(meta, id="1" * 32))
        self.api(path, batch, publisher)
        self.assertEqual(self.api(path)["frames"], self.play["frames"])
        self.api(path, dict(batch, sequence=1, ended=True), {"Authorization": "Bearer " + "3"*32})
        self.assertEqual(self.status, 403)
        self.api(path, dict(batch, sequence=1, frames=[dict(time=124, lanes=[88])]), publisher)
        self.assertEqual(self.status, 400)
        self.api(path, dict(batch, sequence=1, ended=True, frames=[]), publisher)
        self.assertEqual(self.api(path + "?after=0"), dict(sequence=1, ended=True, ageMs=0, frames=[]))
        self.assertIsNone(self.api("live/users/42"))
        now = 31
        self.api(path)
        self.assertEqual(self.status, 410)

    def chart_score(self, chart, **changes):
        raw = chart.encode()
        return dict(self.play, **(dict(map=hashlib.sha256(raw).hexdigest(), chart=base64.b64encode(raw).decode(),
                                      id=str(uuid.uuid4())) | changes))

    def native(self, count, title="Example", offset=0, source="Piano", columns=88):
        chart = (f"osu!piano v1 columns={columns}\n[Metadata]\nTitle:{title}\nSource:{source}\n"
                 "[HitObjects]\n")
        for lane in range(count):
            chart += f"{(2*lane+1)*256//columns},192,{100*lane+offset},1,0\n"
        return self.chart_score(chart)

    def publish(self, score):
        from piano_server import store_uploaded_chart
        with closing(sqlite3.connect(self.server.database)) as db, db:
            store_uploaded_chart(db, base64.b64decode(score["chart"]), ranked=False)
        return score

    def known_fixture_maps(self, revisions=None):
        revisions = list(revisions or [self.play["map"]])
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.executemany("INSERT INTO chart_pp(map,identity,native_factor) VALUES (?,?,1)",
                           ((revision,revision) for revision in revisions))
            db.executemany("INSERT INTO published_charts VALUES (?)", ((revision,) for revision in revisions))

    def approve(self, score):
        path = self.server.database.with_name("reviewed.osu")
        path.write_bytes(base64.b64decode(score["chart"]))
        with closing(sqlite3.connect(self.server.database)) as db, db:
            self.assertEqual(set_native_rank(db, str(path), True), score["map"])
        return score

    def test_profile_stats_use_viewed_players_saved_plays(self):
        self.known_fixture_maps()
        ranked = self.approve(self.native(25))
        self.api("scores", ranked)
        self.api("scores", dict(ranked, id=str(uuid.uuid4()), accuracy=.8, total=20000))
        self.api("scores", dict(self.play, player="Someone else"))
        stats = self.api("players/piano%20player/stats")
        self.assertEqual((stats["playCount"], stats["totalScore"], stats["rankedScore"]), (2, 32345, 20000))
        self.assertEqual((stats["totalHits"], stats["maxCombo"], stats["accuracy"]), (20, 10, .9))
        self.assertEqual(stats["pp"], self.api("players/Piano%20player/rank")["pp"])
        self.assertIsNone(self.api("players/unknown/stats")["accuracy"])

    def test_profile_grade_counts_and_score_lists(self):
        self.known_fixture_maps()
        original = self.approve(self.native(25))
        self.api("scores", dict(original, accuracy=.98, hits=[4, 6, 0, 0, 0, 0]))
        variant = self.publish(self.native(25, title="Renamed difficulty"))
        self.api("scores", dict(variant, accuracy=.8, total=99999))
        for day in range(1, 8):
            self.api("scores", dict(self.play, id=str(uuid.uuid4()), accuracy=.95, hits=[8, 1, 1, 0, 0, 0],
                                    date=f"2026-12-0{day}T10:00:00Z", total=day))
        stats = self.api("players/Piano%20player/stats")
        self.assertEqual(stats["gradeCounts"], dict(SS=1, S=1, A=0, B=0, C=0, D=0))
        self.assertEqual([p["total"] for p in stats["recentScores"]], [7, 6, 5, 4, 3])
        self.assertEqual([p["title"] for p in stats["bestPerformances"]], ["Example"])
        self.assertEqual(self.api("players/unknown/stats")["recentScores"], [])

    def test_piano_profile_history_and_icons(self):
        chart = self.chart_score("osu!piano v1 columns=25\n[Metadata]\nTitle:Song\nArtist:Artist\nVersion:Easy")
        self.publish(chart)
        self.api("scores", dict(chart, date="2025-11-30T23:00:00Z"))
        self.api("scores", dict(chart, id=str(uuid.uuid4()), date="2026-01-01T00:00:00Z"))
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("INSERT INTO rank_history VALUES(date('now','-2 days'),'Piano player',3)")
        result = self.api("players/piano%20player/stats")
        self.assertEqual(result["monthlyPlays"], {"2025-11-01": 1, "2026-01-01": 1})
        self.assertEqual(len(result["rankHistory"]), 90)
        self.assertEqual(result["rankHistory"][-3:], [3, 0, 1])
        self.assertEqual(result["recentScores"][0]["artist"], "Artist")
        self.assertEqual(result["recentScores"][0]["mods"], ["NF"])
        unknown = self.api("players/unknown/stats")
        self.assertFalse(any(unknown["rankHistory"]))
        self.assertFalse(unknown["monthlyPlays"])

    def test_medals_backfill_and_live_unlocks(self):
        self.known_fixture_maps()
        def medals():
            return self.api("players/piano%20player/medals")

        ranked = self.publish(self.native(25))
        self.api("scores", ranked)
        self.assertEqual(medals(), {"first-notes": ranked["date"]})
        self.api("scores", dict(self.play, accuracy=.90))
        self.api("scores", dict(self.play, accuracy=.96, hits=[9, 0, 1, 0, 0, 0], id=str(uuid.uuid4())))
        self.assertEqual(set(medals()), {"first-notes", "first-a", "first-s"})
        self.approve(ranked)
        expected = {"on-the-board", "perfect-pitch", "first-notes", "first-a", "first-s"}
        self.assertEqual(set(medals()), expected)
        self.api("scores", self.publish(self.native(25, title="Renamed")))
        for i in range(7):
            self.api("scores", self.publish(self.native(25, offset=i+1)))
        self.assertEqual(set(medals()), expected)
        tenth = dict(self.native(25, offset=8), date="2026-12-01T12:00:00Z")
        self.publish(tenth)
        self.api("scores", tenth)
        self.api("scores", tenth)
        before = medals()
        self.assertEqual(before["encore"], tenth["date"])
        self.assertEqual(set(before), expected | {"encore"})
        with closing(sqlite3.connect(self.server.database)) as db:
            db.execute("DROP TABLE player_medals")
        initialise(self.server.database)
        initialise(self.server.database)
        self.assertEqual(before, medals())
        self.assertEqual(before, self.api("players/Piano%20player/stats")["medals"])
        self.assertEqual(self.api("players/another/medals"), {})

    def test_song_milestones_live_and_on_upgrade(self):
        from datetime import datetime, timedelta, timezone
        self.known_fixture_maps(f"{n:064x}" for n in range(1,1001))
        start = datetime(2026, 1, 1, tzinfo=timezone.utc)
        milestones = {10: "encore", 50: "songs-50", 100: "songs-100", 250: "songs-250",
                      500: "songs-500", 1000: "songs-1000"}
        expected = {}
        for n in range(1, 1001):
            date = (start + timedelta(minutes=n)).isoformat()
            self.api("scores", dict(self.play, id=str(uuid.uuid4()), map=f"{n:064x}", date=date))
            if n in milestones:
                expected[milestones[n]] = date
            if n in milestones or n + 1 in milestones:
                medals = self.api("players/Piano%20player/medals")
                self.assertEqual({k: v for k, v in medals.items() if k in milestones.values()}, expected)
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("DELETE FROM player_medals WHERE medal LIKE 'songs-%'")
            db.execute("PRAGMA user_version=1")
        initialise(self.server.database)
        self.assertEqual(self.api("players/Piano%20player/medals"), medals)

    def test_total_play_time_backfill_rates_and_retries(self):
        # Legacy play-time backfill requires a retained replay for every fixture.
        revisions = [letter * 64 for letter in "abc"]
        self.known_fixture_maps(revisions)
        rates = ([], [{"acronym": "HT"}], [{"acronym": "DT", "settings": {"speed_change": 2}}])
        for revision, mods in zip(revisions, rates):
            score = dict(self.play, map=revision, id=str(uuid.uuid4()), modsJson=json.dumps(mods),
                         frames=[dict(time=-2000, lanes=[]), dict(time=60000, lanes=[])])
            self.api("scores", score)
            self.api("scores", score)
        stats = "players/Piano%20player/stats"
        self.assertEqual(self.api(stats)["totalPlaySeconds"], 60 + 80 + 30)
        with closing(sqlite3.connect(self.server.database)) as db:
            db.execute("ALTER TABLE scores DROP COLUMN play_ms")
        initialise(self.server.database)
        self.assertEqual(self.api(stats)["totalPlaySeconds"], 170)
        self.assertEqual(self.api("players/unknown/stats")["totalPlaySeconds"], 0)

    def test_public_privacy_controls(self):
        for route in ("/", "/releases", "/rankings", "/maps"):
            html = self.api(route, binary=True)
            footer = html.split(b'<footer class="contact-links"', 1)[1].split(b'</footer>', 1)[0]
            self.assertNotIn(b'Discord', html.split(b'</header>', 1)[0])
            self.assertEqual(html.count(b'href="/discord"'), 1)
            self.assertIn(b'href="/discord"', footer)
            self.assertIn(b'Join us on Discord', footer)
            self.assertIn(b'href="https://osu.ppy.sh/"', footer)
            self.assertNotIn(b'osu.ppy.sh/users/', footer)
            self.assertEqual(footer.count(b'href="/privacy"'), 1)
            self.assertNotIn(b'#manage-data', footer)
            guide = html.split(b'id="guide"', 1)[1].split(b'</section>', 1)[0]
            self.assertNotIn(b'/privacy', guide)
        page = self.api("/privacy", binary=True)
        self.assertEqual(self.status, 200)
        for text in (b'id="manage-data"', b"STRATO", b"private osu! message", b"Online &amp; updates"):
            self.assertIn(text, page)
        choices = page.split(b'id="manage-data"', 1)[1].split(b'</div>', 1)[0]
        self.assertLess(choices.index(b'href="/discord"'), choices.index(b'href="https://osu.ppy.sh/users/'))
        self.assertIn(b"direct message to IamBaum", choices)
        self.assertNotIn(b"<script", page)

    def test_compact_summary_and_optional_replay(self):
        score = self.approve(self.native(88))
        policy = "maps/" + score["map"] + "/submission-policy?details=1"
        self.assertEqual(self.api(policy), dict(policy="native", needsChart=False))
        score.pop("chart")
        recording = dict(pitches=score.pop("pitches"), frames=score.pop("frames"))
        recording["frames"].append(dict(time=1234, lanes=[]))
        score.update(keyCount=88, elapsedMs=1111)
        result = self.api("scores", score)
        self.assertFalse(result["needsReplay"])
        self.assertAlmostEqual(result["pp"], 8 * 2**2.2 * (1 + .1 * 10 / 1500) * .75)
        self.assertEqual(self.api("scores", score), result)
        self.api("replays/" + score["id"])
        self.assertEqual(self.status, 404)
        self.api("scores", dict(score, replay=recording))
        self.assertEqual(self.status, 400)
        with closing(sqlite3.connect(self.server.database)) as db:
            self.assertEqual(db.execute("SELECT length(replay), play_ms FROM scores").fetchone(), (0, 1111))
        shared = dict(score, id=str(uuid.uuid4()), total=score["total"] + 1, replayKey=uuid.uuid4().hex)
        self.api("scores", dict(shared, replay=recording))
        self.assertEqual(self.status, 409)
        self.assertTrue(self.api("scores", shared)["needsReplay"])
        self.api("scores", dict(shared, replay=recording, replayKey=uuid.uuid4().hex))
        self.assertEqual(self.status, 409)
        self.api("scores", dict(shared, replay=dict(recording, pitches=[60])))
        self.assertEqual(self.status, 400)
        self.assertFalse(self.api("scores", dict(shared, replay=recording))["needsReplay"])
        self.assertFalse(self.api("scores", shared)["needsReplay"])
        replay = self.api("replays/" + shared["id"])
        self.assertEqual(replay["frames"], recording["frames"])
        self.assertNotIn("replayKey", replay)
        self.assertNotIn("elapsedMs", replay)

    def test_optional_replay_eligibility_checked_again_after_ranking_changes(self):
        self.known_fixture_maps()
        summary = dict(self.play, keyCount=88, elapsedMs=0, replayKey=uuid.uuid4().hex)
        replay = {k: summary.pop(k) for k in ("pitches", "frames")}
        self.assertTrue(self.api("scores", summary)["needsReplay"])
        for total in range(50):
            self.api("scores", dict(self.play, total=100000 + total, id=str(uuid.uuid4())))
        self.assertFalse(self.api("scores", dict(summary, replay=replay))["needsReplay"])
        self.assertFalse(self.api("scores", dict(summary, id=str(uuid.uuid4())))["needsReplay"])
        self.api("replays/" + summary["id"])
        self.assertEqual(self.status, 404)

    def test_only_request_chart_once(self):
        score = self.chart_score("osu file format v14\n[General]\nMode:3\n[Metadata]\nTitle:Converted",
                                 sourceRanked=True, sourceOnlineId=11, keyCount=88, elapsedMs=0)
        del score["frames"], score["pitches"]
        route = f"maps/{score['map']}/submission-policy?details=1"
        self.assertEqual(self.api(route), dict(policy="unseen", needsChart=True))
        self.api("scores", score)
        self.assertEqual(self.status, 200)
        self.assertEqual(self.api(route), dict(policy="ranked", needsChart=False))
        del score["chart"]
        self.api("scores", dict(score, id=str(uuid.uuid4())))
        self.assertEqual(self.status, 200)

    def test_admin_erasure_requires_matching_id_and_preserves_other_players(self):
        self.known_fixture_maps()
        self.api("scores", self.play)
        self.api("scores", dict(self.play, id=str(uuid.uuid4()), player="Other"))
        name = self.play["player"]
        self.admin(dict(action="alias", owner=name, value="Private", nameColor="#123456"))
        request = dict(action="erase-player", owner=name, value=100)
        self.api("/admin/data", request)
        self.assertEqual(self.status, 401)
        self.admin(dict(request, value=101))
        self.assertEqual(self.status, 400)
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("INSERT INTO native_votes VALUES (?,100,1)", (self.play["map"],))
            db.execute("INSERT INTO rank_warnings(map,reporter,reported) VALUES (?,100,1)", (self.play["map"],))
            db.execute("INSERT INTO upload_blocks VALUES (100)")
        self.assertEqual(self.admin(request), {})
        with closing(sqlite3.connect(self.server.database)) as db:
            self.assertEqual(db.execute("SELECT player FROM scores").fetchall(), [("Other",)])
            for table in ("native_votes", "rank_warnings", "aliases", "name_colors", "upload_blocks"):
                self.assertEqual(db.execute("SELECT count(*) FROM " + table).fetchone()[0], 0)
            for table, field in (("players","name"),("score_accounts","name"),("player_medals","player"),("rank_history","player")):
                self.assertFalse(db.execute(f"SELECT 1 FROM {table} WHERE {field}=?", (name,)).fetchone())
        self.api("replays/" + self.play["id"])
        self.assertEqual(self.status, 404)

    def test_pp_retry_and_replay(self):
        score = self.native(88)
        result = self.api("scores", self.approve(score))
        self.assertAlmostEqual(result["pp"], 8 * 2**2.2 * (1 + .1 * 10 / 1500) * .75)
        self.assertEqual(result, self.api("scores", score))
        self.assertEqual(len(self.api(f"maps/{score['map']}/scores")), 1)
        replay = self.api("replays/" + score["id"])
        self.assertEqual(replay, {k: v for k, v in score.items() if k != "chart"})

    def test_top_50_and_map_isolation(self):
        self.known_fixture_maps()
        low = dict(self.play,total=0,id=str(uuid.uuid4()))
        self.api("scores",low)
        for total in range(1,51):
            self.api("scores", dict(self.play, player=f"Player {total}", total=total, id=str(uuid.uuid4())))
        self.api("scores", dict(self.play, player="Player 50", total=49, id=str(uuid.uuid4())))
        self.api("replays/"+low["id"])
        self.assertEqual(self.status,404)
        self.api("scores",low)
        self.assertEqual(self.status,200)
        self.api("scores",dict(low,total=1))
        self.assertEqual(self.status,409)
        with closing(sqlite3.connect(self.server.database)) as db:
            self.assertEqual(moderation.counts(db),dict(users=51,scores=52,replays=50))
        self.api("scores", dict(self.play, map="b"*64))
        rows = self.api(f"maps/{self.play['map']}/scores")
        self.assertEqual([row["total"] for row in rows], list(range(50, 0, -1)))

    def test_upgrade_and_country_ranks_without_replaying(self):
        old = self.server.database.with_name("old.sqlite3")
        with closing(sqlite3.connect(old)) as db, db:
            db.execute("""CREATE TABLE scores(id TEXT PRIMARY KEY, map TEXT, player TEXT, total INTEGER,
                       accuracy REAL, pp REAL, replay BLOB)""")
            db.execute("INSERT INTO scores VALUES(?,?,?,?,?,?,?)",
                       (self.play["id"], self.play["map"], self.play["player"], 12345, 1, 0,
                        zlib.compress(json.dumps(self.play).encode())))
        self.server.database = old
        initialise(old)
        initialise(old)
        self.api("players", dict(player="Piano player", country="DE", userId=3))
        self.known_fixture_maps()
        self.user_ids["Jane"] = 4
        self.api("scores", dict(self.play, player="Jane", id=str(uuid.uuid4())))
        self.api("players", dict(player="Jane", country="GB", userId=4))
        self.assertEqual(self.api("players/Piano%20player/rank"), dict(globalRank=1, countryRank=1, pp=0))
        self.assertEqual(self.api("players/unknown/rank"), dict(globalRank=None, countryRank=None, pp=0))
        board = self.api(f"maps/{self.play['map']}/scores?country=DE&mods=NF")
        self.assertEqual(len(board), 1)
        self.assertEqual(board[0]["userId"], 3)
        self.assertEqual(board[0]["combo"], self.play["combo"])
        self.assertNotIn("frames", board[0])
        self.assertEqual(self.api(f"maps/{self.play['map']}/scores?mods="), [])
        self.assertEqual(self.api("replays/" + board[0]["id"]), self.play)

    def test_leaderboard_and_pp_use_the_same_personal_best(self):
        winner = self.approve(self.native(25))
        lower = dict(winner, id=str(uuid.uuid4()), total=12000, modsJson="[]")
        lower_pp = self.api("scores", lower)["pp"]
        pp = self.api("scores", winner)["pp"]
        self.assertGreater(lower_pp, pp)
        self.assertGreater(pp, 0)
        tied = dict(winner, id=str(uuid.uuid4()), accuracy=.99, modsJson="[]")
        self.api("scores", tied)
        other = dict(winner, player="Other", id=str(uuid.uuid4()), total=11000)
        self.api("scores", other)
        board = f"maps/{winner['map']}/scores"
        self.assertEqual([row["id"] for row in self.api(board)], [winner["id"], other["id"]])
        filtered, = self.api(board + "?mods=")
        self.assertEqual(filtered["id"], tied["id"])
        self.assertFalse(filtered["hasReplay"])
        self.api("replays/" + lower["id"])
        self.assertEqual(self.status, 404)
        stats = self.api("players/Piano%20player/stats")
        self.assertEqual(stats["playCount"], 3)
        self.assertEqual(len(stats["recentScores"]), 3)
        self.assertEqual(stats["pp"], pp)
        best, = stats["bestPerformances"]
        self.assertEqual((best["total"], best["pp"]), (winner["total"], pp))
        for query in ("", "&details=1", "&scope=performance", "&scope=score"):
            row, = self.api("rankings?username=Piano" + query)["rows"]
            self.assertEqual(row[3], pp)

    def test_zero_pp_best_and_fallback_after_removal(self):
        first = self.approve(self.native(25))
        pp = self.api("scores", first)["pp"]
        self.assertGreater(pp, 0)
        higher = dict(first, id=str(uuid.uuid4()), total=15000, modsJson='[{"acronym":"HR"}]')
        self.assertEqual(self.api("scores", higher)["pp"], 0)
        stats = self.api("players/Piano%20player/stats")
        self.assertEqual(stats["pp"], 0)
        self.assertEqual(stats["bestPerformances"], [])
        self.assertEqual(self.api("rankings")["rows"][0][3], 0)
        self.assertEqual(self.admin(dict(action="purge-score", owner=first["player"], value=higher["id"])), {})
        row, = self.api(f"maps/{first['map']}/scores")
        self.assertEqual(row["id"], first["id"])
        self.assertEqual(self.api("players/Piano%20player/rank")["pp"], pp)

    def test_personal_pp_counts_only_best_play_per_map(self):
        original = self.approve(self.native(24))
        pp = self.api("scores", original)["pp"]
        self.assertGreater(pp, 0)
        self.api("scores", dict(original, id=str(uuid.uuid4()), stars=1))
        self.api("scores", self.approve(self.native(24, title="Renamed")))
        self.assertEqual(self.api("players/Piano%20player/rank")["pp"], pp)
        self.api("scores", self.approve(self.native(24, offset=1)))
        self.assertEqual(self.api("players/Piano%20player/rank")["pp"], pp * 2)

    def test_native_key_scaling_and_wheels(self):
        base = self.api("scores", self.approve(self.native(88)))["pp"]
        for n, factor in [(1, 0), (20, 0), (21, .8), (25, .8119402985), (54, .8985074627), (88, 1)]:
            with self.subTest(n=n):
                self.assertAlmostEqual(self.api("scores", self.approve(self.native(1, columns=n)))["pp"], base * factor)
        chart = self.native(20, columns=26, source="bmson")
        raw = base64.b64decode(chart["chart"]).decode() + "501,192,3000,1,0\n"
        self.assertAlmostEqual(self.api("scores", self.approve(self.chart_score(raw)))["pp"], base * key_factor(26))

    def test_ranked_conversion_updates_previous_plays(self):
        raw = "osu file format v14\n[General]\nMode:3\n[HitObjects]\n"
        score = self.chart_score(raw, effectiveKeys=3, pitches=list(range(48, 73)), frames=[dict(time=1, lanes=[0])])
        # Seed a pre-policy play for the historical PP recalculation.
        with patch("piano_server.submission_policy", return_value="ranked"):
            self.assertEqual(self.api("scores", score)["pp"], 0)
        with closing(sqlite3.connect(self.server.database)) as db, db:
            checksum, = db.execute("SELECT checksum FROM chart_pp").fetchone()
            self.assertEqual(checksum, hashlib.md5(raw.encode()).hexdigest())
            moderation.update_ranked_revision(db, score["map"], True)
        base = 8 * 2**2.2 * (1 + .1 * 10 / 1500) * .75
        self.assertAlmostEqual(self.api("scores", score)["pp"], base * .8119402985 * .75)
        for keys in (20, 40, 60, 80, 88):
            self.assertAlmostEqual(self.api("scores", dict(score, id=str(uuid.uuid4()), pitches=list(range(21, 21 + keys))))["pp"],
                                   base * key_factor(keys) * .75)
        self.assertAlmostEqual(self.api("players/Piano%20player/rank")["pp"], base * .75)
        self.api("scores", self.chart_score(raw.replace("3","0"), effectiveKeys=88))
        self.assertEqual(self.status,403)

    def test_upgrade_reweights_ranked_native_and_conversion_by_displayed_width(self):
        native = self.approve(self.native(1, columns=25))
        converted = self.chart_score("osu file format v14\n[General]\nMode:3\n",
                                     pitches=list(range(48, 73)), effectiveKeys=1, frames=[dict(time=0, lanes=[0])])
        native_pp = self.api("scores", native)["pp"]
        converted["sourceRanked"] = True
        self.api("scores", converted)
        with closing(sqlite3.connect(self.server.database)) as db, db:
            moderation.update_ranked_revision(db, converted["map"], True)
            db.execute("UPDATE chart_pp SET native_factor=0")
            db.execute("UPDATE scores SET convert_factor=0, pp=0")
            db.execute("PRAGMA user_version=2")
        initialise(self.server.database)
        initialise(self.server.database)
        self.assertGreater(native_pp, 0)
        self.assertAlmostEqual(self.api("scores", native)["pp"], native_pp)
        self.assertAlmostEqual(self.api("scores", converted)["pp"], native_pp * .75)

    def test_native_chart_arriving_later_reweights_old_score(self):
        score = self.native(24)
        chartless = {k: v for k, v in score.items() if k != "chart"}
        self.api("scores", chartless)
        self.assertEqual(self.status,403)
        self.publish(score)
        self.api("scores", dict(score, id=str(uuid.uuid4()), player="Another player"))
        self.assertEqual(self.api("scores", chartless)["pp"], 0)
        with closing(sqlite3.connect(self.server.database)) as db, db:
            set_native_rank(db, score["map"], True)
        pp = self.api("scores", chartless)["pp"]
        self.assertGreater(pp, 0)
        self.assertAlmostEqual(self.api("players/Piano%20player/rank")["pp"], pp)
        self.assertEqual(self.api("replays/" + score["id"]), chartless)

    def test_native_approval_is_exact_persistent_and_revocable(self):
        score = self.native(25)
        self.api("scores", dict(score, ranked=True))
        self.assertEqual(self.status,403)
        self.api("scores", self.publish(score))
        self.approve(score)
        self.assertGreater(self.api("players/Piano%20player/rank")["pp"], 0)
        initialise(self.server.database)
        self.assertGreater(self.api("scores", dict(score, id=str(uuid.uuid4())))["pp"], 0)
        self.api("scores", self.native(25, title="Copy"))
        self.assertEqual(self.status,403)
        with closing(sqlite3.connect(self.server.database)) as db, db:
            set_native_rank(db, score["map"], False)
        rows = self.api(f"maps/{score['map']}/scores")
        self.assertEqual([r["pp"] for r in rows], [0])
        self.assertEqual(self.api("players/Piano%20player/rank")["pp"], 0)

    def test_upgrade_removes_automatic_native_pp_only(self):
        native = self.native(25)
        convert = self.chart_score("osu file format v14\n[General]\nMode:3\n", effectiveKeys=25)
        self.api("scores", self.publish(native))
        convert["sourceRanked"] = True
        self.api("scores", convert)
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("DROP TABLE player_medals")
            db.execute("UPDATE chart_pp SET ranked=1 WHERE map=?", (convert["map"],))
            db.execute("UPDATE scores SET pp=base_pp*convert_factor*.5 WHERE map=?", (convert["map"],))
            db.execute("ALTER TABLE chart_pp DROP COLUMN native_ranked")
            db.execute("UPDATE scores SET pp=123 WHERE map=?", (native["map"],))
        initialise(self.server.database)
        self.assertEqual(self.api("scores", native)["pp"], 0)
        self.assertGreater(self.api("scores", convert)["pp"], 0)
        with self.assertRaises(ValueError), closing(sqlite3.connect(self.server.database)) as db, db:
            set_native_rank(db, convert["map"], True)

    def test_client_status_and_mismatch_review(self):
        score = self.chart_score("osu file format v14\n[General]\nMode:3\n", sourceRanked=True)
        self.assertGreater(self.api("scores", score)["pp"], 0)
        conflict = dict(score, id=str(uuid.uuid4()), player="Challenger", sourceRanked=False)
        self.api("players", {"player":"Challenger","country":"DE"})
        self.api("scores", conflict)
        self.assertEqual(self.status,403)
        self.api("scores", dict(conflict,id=str(uuid.uuid4())))
        with closing(sqlite3.connect(self.server.database)) as db:
            warning, = moderation.library(db,"warnings","",1)["rows"]
            self.assertEqual((warning[4],warning[6],warning[8],warning[9]), (1,0,"Challenger",2))
            user, = moderation.library(db,"users","Challenger",1)["rows"]
            self.assertEqual(user[5],1)
        self.assertEqual(self.admin(dict(action="dismiss-report",warning=warning[0])),{})
        self.api("scores", dict(conflict,id=str(uuid.uuid4())))
        with closing(sqlite3.connect(self.server.database)) as db:
            warning, = moderation.library(db,"warnings","",1)["rows"]
        self.assertEqual(self.admin(dict(action="accept-report",warning=warning[0])),{})
        self.api("scores", score)
        self.assertEqual(self.status,403)
        self.assertEqual(self.admin(dict(action="block-uploads",owner=user[0],value=user[3])),{})
        self.api("scores",dict(conflict,id=str(uuid.uuid4())))
        self.assertEqual(self.status,403)
        self.assertEqual(self.admin(dict(action="unblock-uploads",owner=user[0],value=user[3])),{})
        self.api("scores",dict(conflict,id=str(uuid.uuid4())))
        self.assertEqual(self.status,403)
        with closing(sqlite3.connect(self.server.database)) as db:
            self.assertEqual(len(moderation.library(db,"warnings","",1)["rows"]),1)

    def test_conversion_promotion_and_legacy_status(self):
        chart = self.chart_score("osu file format v14\n[General]\nMode:0\n")
        self.api("scores", chart)
        self.assertEqual(self.status,403)
        from piano_server import register_chart
        with closing(sqlite3.connect(self.server.database)) as db, db:
            raw = base64.b64decode(chart["chart"])
            register_chart(db,chart["map"],raw)
            db.execute("INSERT INTO charts VALUES (?,?)",(chart["map"],zlib.compress(raw)))
            moderation.record_rank_report(db,chart["map"],100,False)
        self.api("scores", dict(chart,id=str(uuid.uuid4()),sourceRanked=False))
        self.api("scores", dict(chart,id=str(uuid.uuid4()),sourceRanked=True))
        self.assertEqual(self.status,403)
        with closing(sqlite3.connect(self.server.database)) as db:
            warning, = moderation.library(db,"warnings","",1)["rows"]
        self.admin(dict(action="accept-report",warning=warning[0]))
        self.assertGreater(self.api("scores", chart)["pp"],0)
        native = dict(self.native(25),sourceRanked=True)
        self.api("scores",native)
        self.assertEqual(self.status,403)
        self.api("scores",dict(chart,id=str(uuid.uuid4()),sourceRanked="false"))
        self.assertEqual(self.status,400)
        with closing(sqlite3.connect(self.server.database)) as db, db:
            db.execute("ALTER TABLE chart_pp DROP COLUMN status_source")
        initialise(self.server.database)
        self.api("scores",dict(chart,id=str(uuid.uuid4()),sourceRanked=False))
        with closing(sqlite3.connect(self.server.database)) as db:
            warning, = moderation.library(db,"warnings","",1)["rows"]
            self.assertEqual(warning[5],"Previous server status")

    def test_social_scopes_filter_before_ranking_and_follow_team_changes(self):
        self.known_fixture_maps()
        base = f"maps/{self.play['map']}/scores"
        for user, team in [(10, 2), (20, 2), (30, 3)]:
            name = f"Player {user}"
            self.api("players", dict(player=name, userId=user, teamId=team))
            self.api("scores", dict(self.play, id=str(uuid.uuid4()), player=name, total=user))
        for i in range(51):
            self.api("scores", dict(self.play, id=str(uuid.uuid4()), total=100+i))

        friends = self.api(base + "/friends?mods=NF", headers={"X-Piano-Player-Ids": "10,30"})
        self.assertEqual([s["userId"] for s in friends], [30, 10])
        self.assertEqual(self.api(base + "/friends"), [])
        self.assertEqual([s["userId"] for s in self.api(base + "/team?teamId=2")], [20, 10])
        self.api("players", dict(player="Player 20", userId=20, teamId=0))
        self.api("players", dict(player="Player 10", userId=10))  # Older client.
        self.assertEqual([s["userId"] for s in self.api(base + "/team?teamId=2")], [10])
        self.assertEqual(self.api(base + "/team?teamId=2&mods="), [])
        self.api(base + "/team?teamId=0")
        self.assertEqual(self.status, 400)

    def test_chart_hash_deduplication_and_old_queue_retry(self):
        chart = b"osu file format v14\n[HitObjects]\n"
        score = dict(self.play, map=hashlib.sha256(chart).hexdigest())
        upload = dict(score, chart=base64.b64encode(chart).decode())
        self.api("scores", dict(upload, chart="YQ=="))
        self.assertEqual(self.status, 400)
        self.assertEqual(self.api("maps/" + score["map"] + "/scores"), [])
        self.api("scores", score)
        self.assertEqual(self.status,403)
        score["sourceRanked"] = upload["sourceRanked"] = True
        original = self.api("scores", upload)
        self.assertEqual(self.api("scores", score), original)
        retry_id = str(uuid.uuid4())
        self.assertEqual(self.api("scores", dict(upload, id=retry_id)), original)
        # Identical results use the same deterministic ID tie-break for the board and replay.
        winner, other = sorted([score["id"], retry_id])
        row, = self.api(f"maps/{score['map']}/scores")
        self.assertEqual(row["id"], winner)
        self.assertEqual(self.api("replays/" + winner), dict(score, id=winner))
        self.api("replays/" + other)
        self.assertEqual(self.status, 404)
        with closing(sqlite3.connect(self.server.database)) as db:
            rows = db.execute("SELECT map, content FROM charts").fetchall()
            self.assertEqual([(key, zlib.decompress(blob)) for key, blob in rows], [(score["map"], chart)])

    def test_invalid_lane(self):
        self.api("scores", dict(self.play, frames=[dict(time=0, lanes=[88])]))
        self.assertEqual(self.status, 400)


if __name__ == "__main__":
    unittest.main()
