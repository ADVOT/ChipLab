"""Run or audit the first lesson and issue 18/19 in an unpacked ChipLab desktop."""
from __future__ import annotations

import argparse
import os
from pathlib import Path, PureWindowsPath
import subprocess

from release_io import check_tree, digest, files, load, require, table, write

HERE = Path(__file__).resolve().parent
LEDGER = HERE.parent / "desktop-win-x64.json"
SUITES = {"graphite-wide": (), "graphite-narrow": ("narrow",),
          "paper-wide": ("paper",), "paper-narrow": ("paper", "narrow")}
NAMES = ("ChipLab.exe", "ChipLab.dll", "ChipLab.Engine.dll", "ChipLab.Layout.dll",
         "ChipLab.Course.dll", "ChipLab.Volume.dll")


def run(exe, dest, args):
    require(not dest.exists(), dest)
    dest.mkdir(parents=True)
    cmd = [str(exe), args[0], str(dest), *args[1:]]
    proc = subprocess.Popen(cmd, cwd=exe.parent, creationflags=subprocess.CREATE_NO_WINDOW,
                            env={**os.environ, "CHIPLAB_WARP": "0"})
    while proc.poll() is None:
        try:
            proc.wait(timeout=20)
        except subprocess.TimeoutExpired:
            print(dest.name, len(list(dest.glob("*.png"))), "images", flush=True)
    require(proc.returncode == 0, f"Desktop failed ({proc.returncode}): {dest}")


def inspect(folder, desktop, expected, direct):
    log = (folder / "interaction.txt").read_text("utf-8-sig")
    require("FAIL" not in log and not (folder / "ChipLab-error.log").exists(), folder)
    result = {"checks": sum(s.startswith("PASS  ") for s in log.splitlines()),
              "images": len(list(folder.glob("*.png"))),
              "hashes": {n: digest(p) for n, p in files(folder).items()}}
    if folder.name == "lesson":
        tutor = load(folder / "tutorial.json")
        course = [r for r in tutor["trace"] if r["chapter"] == "path"]
        require([q["step"] for q in course] == list(range(1, 10)) and all(q["framed"] for q in course),
                "first lesson targets")
        require(course[0]["target"] == "open-Cpu" and course[0]["clock"] == 4 and
                course[-1]["clock"] == 5 and course[-1]["retired"] == 4 and course[-1]["t2"] == 21, "first lesson")
        require("PASS  automatic question on first launch" in log and "PASS  same HWND throughout practice" in log,
                "initial prompt and single-window tutorial")
        require(tutor["steps"] == tutor["pointed"] == len(tutor["trace"]) == 76, "tutorial")
        return dict(result, firstLesson=len(course), targets=tutor["steps"], t2=course[-1]["t2"])

    loaded = load(folder / "runtime.json")["files"]
    require({PureWindowsPath(e["path"]).name: e["sha256"].lower() for e in loaded} ==
            {n: expected[n] for n in NAMES}, "assembly provenance")
    if direct:
        require(all(Path(e["path"]).resolve().parent == desktop for e in loaded), "wrong executable location")
    raw = load(folder / "operands.json")
    rows = {row["name"]: row for row in raw}
    require(result["checks"] >= 50 and result["images"] == len(rows) == len(raw) == 18, folder)
    for name, entry in rows.items():
        require((folder / (name + ".png")).stat().st_size > 1024, name)
        require(entry["light"] == folder.name.startswith("paper") and
                (entry["ActualWidth"] < 1190) == folder.name.endswith("narrow"), (folder.name, name))
        if entry["cue"]:
            require(entry["cue"] in entry["words"], "cue missing on screen: " + name)
    def expect(label, *phrases, **fields):
        item = rows[label]
        require(all(item[k] == n for k, n in fields.items()), (folder.name, label, fields))
        if phrases:
            require(item["drawn"] and all(p in item["tip"] for p in phrases), (label, item["tip"]))
    expect("01-immediate", "3 未用", "选立即数 7", "0 + 7 = 7", Cycle=5, Scope=2, pick="E_FB",
           b=3, right=7, alu=7, src=1, cue="")
    expect("01b-priority", a=7, cue="正在看 WB #2，点 EX #4 看 A 路 7")
    expect("02-immediate-end", Retired=4, t1=7, s1=7)
    expect("03-subtract", "WB → A 21", "MEM → B 3", "21 − 3 = 18", Cycle=5, a=21, b=3, right=3, alu=18)
    expect("05-store", "32 + 0 = 32", "21 待存", Cycle=5, a=32, b=21, right=0, alu=32, memoryWrite=False)
    expect("07-store-mem", Cycle=6, memoryWrite=True, writeData=21)
    expect("08-bubble", Cycle=7, cue="")
    expect("11-id", Scope=1, cue="正在看 ID #6，点 EX #5 看两路 21")
    expect("12-tracked", Scope=0, cue="")
    expect("13-debug", Scope=0, cue="")
    for way in ["clock", "edges", "steps"]:
        for phase in ["09-", "10-"]:
            branch = phase + way
            ex = way == "clock" or phase == "10-"
            expect(branch, Cycle=8, Retired=3, High=False, a=21, b=21, alu=42, pick="E_FA", Lane=1,
                   Scope=2 if ex else 0, cue="" if ex else "正在看 IF #8，点 EX #5 看两路 21")
            if ex:
                require({"A  21", "B  21"}.issubset(rows[branch]["words"]), "A/B missing")
        require(way + " reached the same settled C8 wires" in log and
                way + " returns both 21s, same MUX, bit, camera, machine and wires" in log, way)
    return dict(result, width=round(raw[0]["ActualWidth"],2), height=round(raw[0]["ActualHeight"],2))


def check(desktop, dest, recording):
    model = load(LEDGER)
    expected = table(model["files"])
    revision = expected["ChipLab.dll"][:12]
    dest = (dest or HERE / ("desktop-" + revision)).resolve()
    if recording:
        require(desktop is not None, "specify --desktop PATH to record")
        desktop = desktop.resolve()
        require(not dest.is_relative_to(desktop), "separate your test output and installation")
        dest.mkdir(parents=True, exist_ok=False)
    if desktop:
        require(check_tree(desktop, expected) == model["bytes"], "unpacked data mismatch")
    results = {}
    for case in ["lesson", *SUITES]:
        folder = dest / case
        if recording:
            args = (["--capture-focus", "tutorial", "paper", "narrow", "demo"] if case == "lesson"
                    else ["--capture-map", "operands", *SUITES[case]])
            run(desktop / "ChipLab.exe", folder, args)
        results[case] = inspect(folder, desktop, expected, recording)
        print("PASS", case, {k:v for k,v in results[case].items() if k != "hashes"}, flush=True)
    info = dict(revision=revision, runner=digest(Path(__file__)), io=digest(HERE/"release_io.py"),
                ledger=digest(LEDGER), runtime={name:expected[name] for name in NAMES},
                files=len(expected), checks=sum(results[n]["checks"] for n in SUITES),
                images=sum(results[n]["images"] for n in SUITES), suites=results)
    if recording:
        require(check_tree(desktop, expected) == model["bytes"], "desktop mutated during tests")
        write(dest / "report.json", info)
    else:
        require(info == load(dest / "report.json"), "mismatched run or changed evidence")
    print("PASS", revision, info["checks"], "operand checks", info["images"], "images")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--record", action="store_true", help="must use a new output directory")
    parser.add_argument("--desktop", type=Path, help="folder containing the unpacked ChipLab.exe")
    parser.add_argument("--out", type=Path)
    args = parser.parse_args()
    check(args.desktop, args.out, args.record)
