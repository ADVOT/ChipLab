"""Shared checks for the two locally prepared archives. No network or Git operations."""
from __future__ import annotations

import hashlib
import json
import re
import shutil
import zipfile
from pathlib import Path, PurePosixPath


def require(ok, issue):
    if not ok:
        raise ValueError(str(issue))


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def write(path, data):
    with path.open("x", encoding="utf-8", newline="\n") as stream:
        json.dump(data, stream, indent=2, ensure_ascii=False)
        stream.write("\n")


def digest(path):
    h = hashlib.sha256()
    with path.open("rb") as src:
        for block in iter(lambda: src.read(1024 * 1024), b""):
            h.update(block)
    return h.hexdigest()


def rel(name):
    name = name.replace("\\", "/")
    p = PurePosixPath(name)
    require(name and not p.is_absolute() and name == p.as_posix() and not any(
        s in {".", ".."} or ":" in s or s.endswith((".", " ")) for s in p.parts), name)
    return name


def table(entries):
    result = {rel(k): v.lower() for k, v in entries.items()}
    require(len({k.casefold() for k in result}) == len(entries), "ambiguous name")
    require(all(re.fullmatch("[a-f0-9]{64}", v) for v in result.values()), "missing SHA-256")
    return result


def files(root):
    return {p.relative_to(root).as_posix(): p for p in sorted(root.rglob("*")) if p.is_file()}


def check_tree(root, hashes):
    actual = files(root)
    require(set(actual) == set(hashes), sorted(set(actual) ^ set(hashes))[:8])
    total = 0
    for key, src in actual.items():
        require(src.resolve().is_relative_to(root.resolve()) and digest(src) == hashes[key], key)
        total += src.stat().st_size
    return total


def pack(path, entries):
    members = {rel(k): v for k, v in entries.items()}
    require(len(entries) == len({k.casefold() for k in members}), "duplicate member")
    with zipfile.ZipFile(path, "x", compression=zipfile.ZIP_DEFLATED, compresslevel=5) as z:
        for name, item in sorted(members.items()):
            info = zipfile.ZipInfo(name, (2027, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_STORED if name.endswith((".gz", ".png", ".jpg")) else zipfile.ZIP_DEFLATED
            info.external_attr = 0o100644 << 16
            with z.open(info, "w") as dst:
                if isinstance(item, bytes):
                    dst.write(item)
                else:
                    with item.open("rb") as src:
                        shutil.copyfileobj(src, dst, length=1024*1024)


def unpack(path, dest, expected):
    # Only unpack a newly produced archive, to a new directory. Validate every
    # path against the inventory before opening any output file.
    with zipfile.ZipFile(path) as z:
        names = z.namelist()
        require(len(names) == len(expected) and set(names) == set(expected), "archive inventory mismatch")
        require(all(rel(n) == n for n in names), "unsafe archive path")
        dest.mkdir(parents=True, exist_ok=False)
        for name in names:
            target = dest / name
            require(target.resolve().is_relative_to(dest.resolve()), name)
            target.parent.mkdir(parents=True, exist_ok=True)
            with z.open(name, "r") as src, target.open("xb") as dst:
                shutil.copyfileobj(src, dst, length=1024*1024)
    check_tree(dest, expected)
