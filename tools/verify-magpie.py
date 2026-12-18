"""Require the entire Magpie input tree to match the pinned GitHub archive."""
import hashlib
import json
import os
from pathlib import Path
import sys
import zipfile


def matches(source, archive, revision):
    prefix = f"magpie-{revision}/"
    wanted = set()
    for entry in archive.infolist():
        if not entry.filename.startswith(prefix):
            return False
        if entry.is_dir():
            continue
        name = entry.filename[len(prefix):]
        path = source / name
        if path.stat().st_size != entry.file_size or path.read_bytes() != archive.read(entry):
            return False
        wanted.add(name)
    for root, dirs, files in os.walk(source, onerror=fail):
        for item in dirs + files:
            path = Path(root) / item
            if path.is_symlink() or getattr(path, "is_junction", lambda: False)():
                return False
        for item in files:
            name = (Path(root) / item).relative_to(source).as_posix()
            if name not in wanted:
                return False
    return bool(wanted)


def fail(error):
    raise error


def verify():
    root = Path(__file__).resolve().parents[1]
    pin = json.loads((root / "pins/magpie.json").read_text(encoding="utf-8"))
    archive = root / ".build" / ("magpie-" + pin["tag"] + ".zip")
    with archive.open("rb") as stream:
        if hashlib.sha256(stream.read()).hexdigest() != pin["sha256"].lower():
            return False
        with zipfile.ZipFile(stream) as package:
            return matches(Path(sys.argv[1]), package, pin["revision"])


if __name__ == "__main__":
    try:
        sys.exit(0 if verify() else 1)
    except (OSError, zipfile.BadZipFile):
        sys.exit(1)
