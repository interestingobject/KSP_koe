"""Check sampled RAM and both GPU memory counters against a Potato candidate's budget."""

import argparse
import csv
from datetime import datetime
from hashlib import sha256
import json
from pathlib import Path
from tempfile import NamedTemporaryFile


MIB = 1024 * 1024
PHASES = ("Startup", "Menu / KSC / VAB", "Flight", "Orbits")
ORBIT_ROUTE = "Sun Kerbin Mun Minmus Moho Eve Duna Ike Jool Laythe Vall Bop Tylo Gilly Pol Dres Eeloo".split()
CRAFT_HASH = "d2a0ca95fce9e4f55b07da23eda103b717ff4a7cd682bd28ca62241c429bef06"
SAVE_HASH = "2310b7a92681e2fd552b36134ea6abc40898c375578680c02d4b9e913cb9ec92"
EVIDENCE = ("Peaks.csv", "Resources.csv", "FlightPhases.txt", "Display.csv", "Inputs.csv",
            "Player.log", "../GameData-folders.txt")
# Measured bytes, in stage order, for WDDM local and process dedicated VRAM.
VRAM_REFERENCES = {
    "rare": ("V512R2048", "ef7a41101f904a7c74396cbdf1aa32d2ac0bd7012348a679f62d5ce80817af5a",
             ((514940928, 507478016), (503955456, 500813824), (449687552, 417968128), (430272512, 430272512))),
    "epic": ("V256R1024", "6cfce8d747a576f70301ed8e5bad25fab2a54fc8b5ec9a9c23fa3ea0d410c694",
             ((247541760, 247525376), (267706368, 267411456), (264359936, 256823296), (259670016, 256921600))),
}
RECORDS_PATH = Path(__file__).with_name("potato-vram-records.json")


def time_of(value):
    return datetime.fromisoformat(value.replace("Z", "+00:00"))


def samples(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        return [(time_of(row["utc"]), row) for row in csv.DictReader(stream)]


def read_csv(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        return list(csv.DictReader(stream))


def read_phases(report):
    return [line.split() for line in (report / "FlightPhases.txt").read_text(encoding="utf-8-sig").splitlines()]


def peak(rows, key):
    return max(int(row[key]) for row in rows if row.get(key))


def summarize(report, check_coverage=False):
    captures = samples(report / "Peaks.csv")
    counters = samples(report / "Resources.csv")
    if not captures or not counters:
        raise ValueError("Missing memory samples")
    phases = {}
    for stamp, marker, *_ in read_phases(report):
        phases.setdefault(marker, time_of(stamp))
    if "PASS" not in phases or "OrbitTourComplete" not in phases:
        raise ValueError("The flight and the orbit tour must complete to check the budget")
    start, end = captures[0][0], captures[-1][0]
    boundaries = (start, phases["MainMenu"], phases["FlightReady"], phases["OrbitStart"], end)
    if check_coverage:
        if any(first >= last for first, last in zip(boundaries, boundaries[1:])):
            raise ValueError("The phase timestamps are out of order")
        check_samples(captures, "wddm_local_usage", start, end, 2)
        check_samples(counters, "dedicated_gpu_bytes", start, end, 8)
    windows = list(zip(PHASES, boundaries, boundaries[1:]))
    windows.extend((("Flight and orbits", phases["FlightReady"], end), ("Full run", start, end)))
    rows = []
    for name, first, last in windows:
        segment = [row for when, row in captures if first <= when <= last]
        counts = [row for when, row in counters if first <= when <= last]
        rows.append((name, peak(segment, "working_set_bytes"), peak(segment, "private_bytes"),
                     peak(segment, "wddm_local_usage"), peak(counts, "dedicated_gpu_bytes")))
    return rows


def check_samples(samples, key, start, end, max_gap):
    times = [when for when, row in samples if start <= when <= end and row.get(key) and int(row[key]) > 0]
    boundaries = [start, *times, end]
    if not times or any(not 0 <= (last - first).total_seconds() <= max_gap
                        for first, last in zip(boundaries, boundaries[1:])):
        raise ValueError(f"Incomplete or unordered telemetry for {key} (maximum gap {max_gap} s)")


def verify_fixture(report, settings_hash):
    phases = [row[1:] for row in read_phases(report)]
    markers = (["MainMenu", "1280x720", "Direct3D11"], ["EditorCraft", "Parts=353"],
               ["FlightReady", "PadParts=353"], ["OrbitTourComplete", "17"])
    if any(marker not in phases for marker in markers) or not any(
            row[:2] == ["PASS", "AirborneParts=345"] for row in phases):
        raise ValueError("The 1280x720 Direct3D 11 benchmark craft did not complete the route")
    for marker in ("OrbitStart", "OrbitDone"):
        if [row[1] for row in phases if row[0] == marker] != ORBIT_ROUTE:
            raise ValueError(f"Unexpected orbital route ({marker})")
    display = read_csv(report / "Display.csv")
    if ({row["scene"] for row in display} != {"LOADING", "MAINMENU", "SPACECENTER", "EDITOR", "FLIGHT"}
            or any((row["width"], row["height"]) != ("1280", "720") for row in display)
            or any((row["camera_width"], row["camera_height"]) != ("1280", "720")
                   for row in display if row["scene"] == "FLIGHT")):
        raise ValueError("The measured display and flight camera must be 1280x720")
    inputs = {row["Path"].replace("\\", "/").rsplit("/", 1)[-1]: row["Hash"].lower()
              for row in read_csv(report / "Inputs.csv")}
    for name, expected in (("01KOE.craft", CRAFT_HASH), ("persistent.sfs", SAVE_HASH),
                           ("settings.cfg", settings_hash)):
        if inputs.get(name) != expected:
            raise ValueError(f"Benchmark input changed: {name}")
    folders = (report.parent / "GameData-folders.txt").read_text(encoding="utf-8-sig").splitlines()
    if sorted(folders) != ["000_Harmony", "KerbalOverEngineering", "Squad"]:
        raise ValueError("The Potato reference uses stock GameData with only KOE and Harmony")
    log = (report / "Player.log").read_text(encoding="utf-8-sig", errors="replace")
    if "[KSP Version]: 1.12.5.3190 (WindowsPlayer x64) (x64) en-us" not in log:
        raise ValueError("The KSP build or active language differs from the frozen reference")
    if "Version:  Direct3D 11.0" not in log or "Renderer: NVIDIA GeForce RTX 4060 (ID=0x2882)" not in log:
        raise ValueError("GPU or graphics backend differs from the frozen reference")


def file_hash(path):
    return sha256(path.read_bytes()).hexdigest()


def verify_vram(report, reference, package=None):
    profile, settings, expected = VRAM_REFERENCES[reference]
    record = json.loads(RECORDS_PATH.read_text(encoding="utf-8"))[reference]
    locked_peaks = record["peaks_bytes"]
    if (len(locked_peaks) != len(PHASES) or any(len(row) != 2 for row in locked_peaks)
            or any(not 0 < value <= limit for row, cap in zip(locked_peaks, expected)
                   for value, limit in zip(row, cap))):
        raise ValueError(f"Invalid {reference} VRAM acceptance record")
    verify_fixture(report, settings)
    results = summarize(report, check_coverage=True)
    regressions = []
    for (phase, _, _, *actual), limits in zip(results, locked_peaks):
        for name, value, limit in zip(("WDDM local", "Dedicated"), actual, limits):
            if value > limit:
                regressions.append(f"{phase} / {name}: +{(value - limit) / MIB:.3f} MiB ({value - limit} bytes)")
    if regressions:
        raise ValueError("VRAM regression against " + reference + ":\n  " + "\n  ".join(regressions))
    if package is not None:
        if package.suffix.lower() != ".zip":
            raise ValueError("Candidate must be the tested ZIP")
        record = json.loads((report / "CandidateRun.json").read_text(encoding="utf-8-sig"))
        if record["profile"] != profile or record["package_sha256"].lower() != file_hash(package):
            raise ValueError("The benchmark profile or tested ZIP does not match this candidate")
        if record["evidence"] != {name: file_hash(report / name) for name in EVIDENCE}:
            raise ValueError("The benchmark evidence changed after the run")
    return results


def save_records(records):
    stream = NamedTemporaryFile(mode="w", encoding="utf-8", dir=RECORDS_PATH.parent, delete=False)
    pending = Path(stream.name)
    try:
        with stream:
            json.dump(records, stream, indent=2)
            stream.write("\n")
        pending.replace(RECORDS_PATH)
    finally:
        pending.unlink(missing_ok=True)


def publish_zip(destination, payload):
    stream = NamedTemporaryFile(dir=destination.parent, delete=False)
    pending = Path(stream.name)
    try:
        with stream:
            stream.write(payload)
        try:
            destination.hardlink_to(pending)
        except FileExistsError as error:
            raise FileExistsError(f"Accepted ZIP already exists: {destination}") from error
    finally:
        pending.unlink(missing_ok=True)


def accept_vram(report, reference, package, publish):
    lock = RECORDS_PATH.with_suffix(".lock")
    with lock.open("x"):
        pass
    try:
        results = verify_vram(report, reference, package)
        payload = package.read_bytes()
        digest = sha256(payload).hexdigest()
        run = json.loads((report / "CandidateRun.json").read_text(encoding="utf-8-sig"))
        if digest != run["package_sha256"].lower():
            raise ValueError("The tested ZIP changed during acceptance")
        records = json.loads(RECORDS_PATH.read_text(encoding="utf-8"))
        previous = records[reference]
        updated = {"package_sha256": digest, "peaks_bytes": [list(row[-2:]) for row in results[:len(PHASES)]]}
        if updated != previous:
            records[reference] = updated
            save_records(records)
        try:
            publish(payload)
        except Exception:
            if updated != previous:
                records[reference] = previous
                save_records(records)
            raise
        return results
    finally:
        lock.unlink()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("report", type=Path)
    parser.add_argument("--ram", type=int, default=2048)
    parser.add_argument("--vram", type=int, default=512)
    parser.add_argument("--scope", choices=("full", "flight"), default="full")
    parser.add_argument("--csv", type=Path)
    parser.add_argument("--vram-reference", choices=VRAM_REFERENCES)
    parser.add_argument("--accept-package", type=Path, help="Require benchmark evidence for this exact ZIP")
    parser.add_argument("--accepted-zip", type=Path, help="Save a passing ZIP under a new name")
    args = parser.parse_args()
    if args.accept_package and not args.vram_reference:
        parser.error("--accept-package requires --vram-reference")
    if args.accepted_zip and not args.accept_package:
        parser.error("--accepted-zip requires --accept-package")
    if args.vram_reference and args.scope != "full":
        parser.error("VRAM acceptance requires the complete route")
    try:
        if args.accepted_zip:
            results = accept_vram(args.report, args.vram_reference, args.accept_package,
                                  lambda payload: publish_zip(args.accepted_zip, payload))
        elif args.vram_reference:
            results = verify_vram(args.report, args.vram_reference, args.accept_package)
        else:
            results = summarize(args.report)
    except (OSError, ValueError, KeyError) as error:
        parser.exit(1, f"FAIL: {error}\n")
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
    if args.vram_reference:
        subject = "Accepted ZIP" if args.accepted_zip else "Telemetry comparison only"
        if args.accept_package and not args.accepted_zip:
            subject = "Tested ZIP check"
        print(f"{subject}: PASS against {args.vram_reference} VRAM reference")
        raise SystemExit(0)
    name, ram, _, local, dedicated = results[-2 if args.scope == "flight" else -1]
    vram = max(local, dedicated)
    passed = ram <= args.ram * MIB and vram <= args.vram * MIB
    print(f"{name}: {'PASS' if passed else 'FAIL'} against {args.ram} MiB RAM and {args.vram} MiB VRAM "
          f"(higher GPU counter: {vram / MIB:.2f} MiB)")
    raise SystemExit(0 if passed else 1)
