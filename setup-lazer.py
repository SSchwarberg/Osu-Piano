"""Populate the ignored parts of lazer/ without overwriting local edits."""
import argparse
import shutil
import subprocess
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent
UPSTREAM = "https://github.com/ppy/osu.git"
REVISION = "8a665636a339c5a2f63ddc84bba9cf972ca4cca7"


def prepare(source):
    # Keep upstream history and its index out of the Piano repository.
    with tempfile.TemporaryDirectory() as folder:
        def git(*args):
            return subprocess.run(["git", "-C", folder, *args], check=True, stdout=subprocess.PIPE).stdout

        git("init", "--quiet")
        git("fetch", "--depth=1", "--no-tags", source, REVISION)
        git("read-tree", REVISION)
        git("apply", "--cached", ROOT / "patches/lazer.patch")
        git("checkout-index", "--all")

        missing = []
        for name in git("ls-files", "-z").decode().split("\0")[:-1]:
            src = Path(folder) / name
            dst = ROOT / "lazer" / name
            if not dst.exists():
                missing.append((src, dst))
            elif src.read_bytes().replace(b"\r\n", b"\n") != dst.read_bytes().replace(b"\r\n", b"\n"):
                raise SystemExit(f"Local file differs: {dst}. Move it aside and rerun setup.")

        for src, dst in missing:
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src, dst)
        print(f"Prepared osu! {REVISION[:10]} with Piano integration ({len(missing)} files added).")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, help="Local ppy/osu Git repository for offline setup")
    args = parser.parse_args()
    prepare(args.source.resolve() if args.source else UPSTREAM)
