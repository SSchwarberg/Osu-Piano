"""Short-lived replay batches shared by the Piano score service."""
from collections import deque
from threading import Lock
from time import monotonic
import json
import math
import re
import secrets


def validate_state(state):
    if state is None:
        return
    if not isinstance(state, dict) or set(state) != {"total", "combo", "maxCombo", "hits", "stats"}:
        raise ValueError()
    for key, limit in (("total", 2**63), ("combo", 2**31), ("maxCombo", 2**31)):
        if type(state[key]) is not int or not 0 <= state[key] < limit:
            raise ValueError()
    hits = state["hits"]
    if not isinstance(hits, dict) or len(hits) > 64 or any(
        not re.fullmatch("[a-zA-Z0-9]{1,32}", key) or type(count) is not int or not 0 <= count < 2**31
        for key, count in hits.items()
    ):
        raise ValueError()
    stats = state["stats"]
    fields = {"baseScore", "maximumBaseScore", "accuracyJudgementCount", "comboPortion", "bonusPortion"}
    if not isinstance(stats, dict) or set(stats) != fields or type(stats["accuracyJudgementCount"]) is not int:
        raise ValueError()
    for key in fields:
        if type(stats[key]) not in (float, int) or not 0 <= stats[key] < 2**53:
            raise ValueError()


class LiveSessions:
    def __init__(self, clock=monotonic):
        self.clock = clock
        self.lock = Lock()
        self.sessions = {}

    def purge(self):
        now = self.clock()
        self.sessions = {k: s for k, s in self.sessions.items() if now - s["seen"] < 30}

    def forget(self, user_id):
        with self.lock:
            self.sessions = {k: s for k, s in self.sessions.items() if s["metadata"]["userId"] != user_id}

    def publish(self, session, token, body):
        if not re.fullmatch("[0-9a-f]{32}", token):
            return 403, "Missing publisher key"
        with self.lock:
            self.purge()
            state = self.sessions.get(session)
            if state and not secrets.compare_digest(token, state["token"]):
                return 403, "Incorrect publisher key"
            frames = body["frames"]
            seq = body["sequence"]
            if type(seq) is not int or not isinstance(frames, list) or len(frames) > 256 or type(body["ended"]) is not bool:
                raise ValueError()
            if state is None:
                if seq != 0:
                    return 410, "Session expired"
                meta = body["metadata"]
                pitches = meta["pitches"]
                if not (type(meta["userId"]) is int and 1 < meta["userId"] < 2**31 and
                        re.fullmatch("[0-9a-fA-F]{64}", meta["map"]) and isinstance(pitches, list) and
                        1 <= len(pitches) <= 88 and all(type(p) is int and 21 <= p <= 108 for p in pitches) and
                        len(set(pitches)) == len(pitches) and type(meta["middleKeyOnRight"]) is bool and
                        type(meta.get("spaceRepeats", False)) is bool and
                        isinstance(meta["modsJson"], str) and len(meta["modsJson"]) <= 8192):
                    raise ValueError()
                mods = json.loads(meta["modsJson"] or "[]")
                if not isinstance(mods, list) or any(m["acronym"] not in ("DT", "HT", "NF") for m in mods):
                    raise ValueError()
                if len(self.sessions) >= 128:
                    return 503, "Session capacity reached"
                state = dict(token=token, metadata={k: meta[k] for k in ("userId", "map", "pitches", "middleKeyOnRight", "modsJson")},
                             viewer_seen=-math.inf, batches=deque(maxlen=16), sequence=-1, time=-math.inf, ended=False)
                if "spaceRepeats" in meta:
                    state["metadata"]["spaceRepeats"] = meta["spaceRepeats"]
            if seq == state["sequence"]:
                return 200, {"watching": self.clock() - state["viewer_seen"] < 5}
            if state["ended"] or seq != state["sequence"] + 1:
                return 409, "Unexpected batch"
            previous = state["time"]
            for frame in frames:
                if not isinstance(frame, dict) or frame.keys() - {"time", "lanes", "state"}:
                    raise ValueError()
                t, lanes = frame["time"], frame["lanes"]
                if not (type(t) in (int, float) and -86400000 <= t <= 86400000 and t >= previous and
                        isinstance(lanes, list) and len(lanes) <= len(state["metadata"]["pitches"]) and
                        all(type(n) is int and 0 <= n < len(state["metadata"]["pitches"]) for n in lanes)):
                    raise ValueError()
                validate_state(frame.get("state"))
                previous = t
            state.update(sequence=seq, time=previous, seen=self.clock(), ended=body["ended"])
            state["batches"].append((seq, frames))
            self.sessions[session] = state
            return 200, {"watching": self.clock() - state["viewer_seen"] < 5}

    def lookup(self, user):
        with self.lock:
            self.purge()
            for sid, state in reversed(self.sessions.items()):
                if not state["ended"] and state["metadata"]["userId"] == user:
                    return dict(state["metadata"], id=sid)
        return None

    def read(self, session, after):
        with self.lock:
            self.purge()
            state = self.sessions.get(session)
            if not state:
                return 410, "Session expired"
            batches = list(state["batches"])
            if after is None:
                batches = batches[-2:]
            elif after < batches[0][0] - 1:
                return 410, "Viewer fell behind"
            else:
                batches = [b for b in batches if b[0] > after]
            state["viewer_seen"] = self.clock()
            return 200, dict(sequence=state["sequence"], ended=state["ended"], ageMs=round(1000 * (self.clock() - state["seen"])),
                             frames=[frame for _, frames in batches for frame in frames])
