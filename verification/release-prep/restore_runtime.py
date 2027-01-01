"""Restore runtime inputs for the desktop build from the matching release ZIP."""
from __future__ import annotations

import argparse
import hashlib
import zipfile
from pathlib import Path

from release_io import digest, load, require, table

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]


def source_input(name):
    special = {
        "ChipLab.Volume.dll": "Native/Renderer/ChipLab.Volume.dll",
        "Models/board.glb": "assets/board.glb",
        "Evidence/isa.json": "ASIC/isa.json",
        "Evidence/switch-checks.txt": "verification/switch-checks.txt",
    }
    if name in special:
        return special[name]
    if name.startswith(("Evidence/", "Models/", "Silicon/")):
        return "Native/" + name
    return None


def restore(archive):
    ledger = load(HERE.parent / "desktop-win-x64.json")
    records = table(ledger["files"])
    needed = {n: source_input(n) for n in records if source_input(n) is not None}
    require("Silicon/mx1.rc" in needed and "Silicon/mx5.rc" in needed, "missing RC entries")
    checksum = (HERE / "desktop-zip.sha256").read_text("utf-8").split()[0]
    require(digest(archive) == checksum, f"Expected desktop archive {records['ChipLab.dll'][:12]}")
    missing = []
    with zipfile.ZipFile(archive) as z:
        inventory = z.namelist()
        require(len(inventory) == len(set(inventory)), "duplicate ZIP member")
        for name, rel in needed.items():
            source = "桌面版/" + name
            require(source in inventory, source)
            target = ROOT / rel
            require(target.resolve().is_relative_to(ROOT), rel)
            if target.exists():
                require(target.is_file() and digest(target) == records[name], f"Preserving changed file: {rel}")
            else:
                missing.append((name, target))
        for name, target in missing:
            target.parent.mkdir(parents=True, exist_ok=True)
            h = hashlib.sha256()
            with z.open("桌面版/" + name) as src, target.open("xb") as dst:
                for part in iter(lambda: src.read(1024*1024), b""):
                    h.update(part)
                    dst.write(part)
            require(h.hexdigest() == records[name], name)
    print("PASS", records["ChipLab.dll"][:12], len(needed), "runtime inputs,", len(missing), "restored")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    restore(parser.parse_args().archive)
