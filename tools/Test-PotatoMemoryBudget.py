"""Check sampled RAM and both GPU memory counters against a Potato candidate's budget."""

import argparse
import csv
from datetime import datetime
from pathlib import Path


MIB = 1024 * 1024


def time_of(value):
    return datetime.fromisoformat(value.replace("Z", "+00:00"))


def samples(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        return [(time_of(row["utc"]), row) for row in csv.DictReader(stream)]


def peak(rows, key):
    return max(int(row[key]) for row in rows if row.get(key))


def summarize(report):
    captures = samples(report / "Peaks.csv")
    counters = samples(report / "Resources.csv")
    if not captures or not counters:
        raise ValueError("Missing memory samples")
    phases = {}
    for line in (report / "FlightPhases.txt").read_text(encoding="utf-8-sig").splitlines():
        stamp, marker, *_ = line.split()
        phases.setdefault(marker, time_of(stamp))
    if "PASS" not in phases or "OrbitTourComplete" not in phases:
        raise ValueError("The flight and the orbit tour must complete to check the budget")
    start, end = captures[0][0], captures[-1][0]
    boundaries = (start, phases["MainMenu"], phases["FlightReady"], phases["OrbitStart"], end)
    windows = list(zip(("Startup", "Menu / KSC / VAB", "Flight", "Orbits"), boundaries, boundaries[1:]))
    windows.extend((("Flight and orbits", phases["FlightReady"], end), ("Full run", start, end)))
    rows = []
    for name, first, last in windows:
        segment = [row for when, row in captures if first <= when <= last]
        counts = [row for when, row in counters if first <= when <= last]
        rows.append((name, peak(segment, "working_set_bytes"), peak(segment, "private_bytes"),
                     peak(segment, "wddm_local_usage"), peak(counts, "dedicated_gpu_bytes")))
    return rows


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("report", type=Path)
    parser.add_argument("--ram", type=int, default=2048)
    parser.add_argument("--vram", type=int, default=512)
    parser.add_argument("--scope", choices=("full", "flight"), default="full")
    parser.add_argument("--csv", type=Path)
    args = parser.parse_args()
    results = summarize(args.report)
    headings = ("Phase", "Working set MiB", "Private commit MiB", "WDDM local MiB", "Dedicated counter MiB")
    formatted = [(name, *(f"{value / MIB:.2f}" for value in values)) for name, *values in results]
    print("\t".join(headings))
    for row in formatted:
        print("\t".join(row))
    if args.csv:
        with args.csv.open("w", encoding="utf-8", newline="") as stream:
            writer = csv.writer(stream)
            writer.writerow(headings)
            writer.writerows(formatted)
    name, ram, _, local, dedicated = results[-2 if args.scope == "flight" else -1]
    vram = max(local, dedicated)
    passed = ram <= args.ram * MIB and vram <= args.vram * MIB
    print(f"{name}: {'PASS' if passed else 'FAIL'} against {args.ram} MiB RAM and {args.vram} MiB VRAM "
          f"(higher GPU counter: {vram / MIB:.2f} MiB)")
    raise SystemExit(0 if passed else 1)
