"""Verify the stock texture inventory and the exact dimensions of Rare Potato's archive edits."""

import argparse
import csv
from hashlib import file_digest
import json
from pathlib import Path
import re
import struct

from PIL import Image
import UnityPy


TEXTURE_TYPES = {"Texture2D", "Cubemap", "Texture2DArray", "Texture3D", "CubemapArray"}
DISK_TYPES = {".png", ".dds", ".mbm", ".tga", ".jpg", ".jpeg"}
SERIALIZED = re.compile(r"(?:[^.]+\.assets|level\d+|globalgamemanagers)", re.I)


def require(condition, message):
    if not condition:
        raise ValueError(message)


def read_catalog(path):
    archives = {}
    patches = None
    for line in path.read_text(encoding="utf-8-sig").splitlines():
        kind, name, original, edited = line.split("\t")
        if kind == "archive":
            require(Path(name).name == name and name not in archives, f"Invalid archive {name}")
            patches = {}
            archives[name] = int(original), edited.lower(), patches
        else:
            require(kind == "patch" and patches is not None and int(name) not in patches, f"Invalid patch {name}")
            patches[int(name)] = bytes.fromhex(original), bytes.fromhex(edited)
    return archives


def disk_size(path):
    with path.open("rb") as stream:
        header = stream.read(128)
    if path.suffix.lower() == ".dds":
        require(header[:4] == b"DDS ", f"Invalid DDS {path}")
        height, width = struct.unpack_from("<II", header, 12)
        mips = max(1, struct.unpack_from("<I", header, 28)[0])
        return width, height, mips
    if path.suffix.lower() == ".mbm":
        require(header[:4] == b"\x03KSP", f"Invalid MBM {path}")
        return *struct.unpack_from("<II", header, 4), 1
    with Image.open(path) as image:
        return *image.size, 1


def check_patch(obj, image, original, edited, block, data_path):
    name = image.m_Name
    require(obj.get_raw_data() == original and len(original) == len(edited), f"Wrong source for {name}")
    require(not image.m_IsReadable and not image.m_StreamingMipmaps, f"Unsafe source allocation for {name}")
    width, height, mips = image.m_Width, image.m_Height, image.m_MipCount
    require(min(width, height) > 4, f"Technical strip must stay intact: {name}")
    offset = ((len(name.encode("utf-8")) + 3) & ~3) + 12
    new_width, new_height, new_length, _, new_mips = struct.unpack_from("<5I", edited, offset)
    skip = mips - new_mips
    require(0 < skip < mips and (new_width, new_height) == (max(1, width >> skip), max(1, height >> skip)),
            f"Incorrect mip dimensions for {name}")
    lengths = [((max(1, width >> level) + 3) // 4) * ((max(1, height >> level) + 3) // 4) * block
               for level in range(mips)]
    source = image.m_StreamData
    removed = sum(lengths[:skip])
    require(source.size == sum(lengths) and new_length == sum(lengths[skip:]), f"Incorrect mip byte count for {name}")
    require(source.offset + source.size <= (data_path / source.path).stat().st_size, f"Invalid stream range for {name}")
    image.m_Width, image.m_Height, image.m_MipCount = new_width, new_height, new_mips
    image.m_CompleteImageSize = new_length
    image.m_IgnoreMasterTextureLimit = True
    source.offset += removed
    source.size -= removed
    image.save()
    require(obj.data == edited, f"Invalid edit or Unity still applies its global mip limit to {name}")
    return new_width, new_height, new_mips


def report(game, inventory, archives, output):
    index = {(row["path"], int(row["object"])): row for row in inventory}
    require(len(index) == len(inventory), "Duplicate stock texture identities")
    data = game / "KSP_x64_Data"
    rows = []

    def record(path, key, name, kind, actual, prepared=None):
        relative = path.relative_to(game).as_posix()
        entry = index.pop((relative, key), None)
        require(entry is not None, f"Uncatalogued texture {relative}:{key}")
        expected = entry["w"], entry["h"], entry["mips"]
        require(actual == expected and entry["name"] == name, f"Stock texture changed: {relative}:{key} {name}")
        rows.append((relative, key, name, kind, *actual, *(prepared or actual),
                     "fixed prepared size" if prepared else "stock source"))

    for path in sorted((game / "GameData" / "Squad").rglob("*")):
        if path.is_file() and path.suffix.lower() in DISK_TYPES:
            size = disk_size(path)
            # DDS cubemap faces use the same width, height and mip count.
            kind = index.get((path.relative_to(game).as_posix(), 0), {}).get("kind", "Texture2D")
            record(path, 0, path.stem, kind, size)
    for path in sorted(data.iterdir()):
        if not path.is_file() or not SERIALIZED.fullmatch(path.name):
            continue
        meta = archives.pop(path.name, None)
        patches = meta[2] if meta else {}
        with path.open("rb") as stream:
            if meta:
                require(path.stat().st_size == meta[0] and file_digest(stream, "sha256").hexdigest() == meta[1],
                        f"Unrecognized stock archive: {path.name}")
                stream.seek(0)
            for obj in UnityPy.load(stream).objects:
                if obj.type.name not in TEXTURE_TYPES:
                    continue
                image = obj.read()
                size = image.m_Width, image.m_Height, getattr(image, "m_MipCount", 0) or 1
                if min(size[:2]) <= 0:
                    continue
                patch = patches.pop(obj.byte_start, None)
                prepared = None
                if patch:
                    block = {10: 8, 12: 16, 24: 16, 25: 16, 26: 8, 27: 16}.get(int(image.m_TextureFormat))
                    require(obj.type.name == "Texture2D" and block, f"Unsupported edit for {image.m_Name}")
                    prepared = check_patch(obj, image, *patch, block, data)
                record(path, obj.path_id, image.m_Name, obj.type.name, size, prepared)
        require(not patches, f"Unknown texture offsets in {path.name}: {sorted(patches)}")
    require(not index and not archives, f"Missing {len(index)} textures and {len(archives)} archives")
    with output.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(("path", "object_id", "name", "kind", "stock_width", "stock_height", "stock_mips",
                         "prepared_width", "prepared_height", "prepared_mips", "archive_policy"))
        writer.writerows(rows)
    print(f"Verified {len(rows)} stock textures, {sum(row[-1] == 'fixed prepared size' for row in rows)} archive edits")
    return rows


def check_live(rows, live, stock_live):
    expected = {}
    stock_scenery = set()
    for path, _, name, kind, before_w, before_h, _, after_w, after_h, _, policy in rows:
        if (path.startswith("KSP_x64_Data/") and
                not re.search(r"sdf|font|swirlsMap", name, re.I)):
            stock_scenery.add((name, kind, (before_w, before_h)))
        if policy != "fixed prepared size":
            continue
        after = after_w, after_h
        for size in ((before_w, before_h), after):
            expected.setdefault((name, kind, size), set()).add(after)

    stock_sizes = {}
    stock_global_sizes = {}
    stock_exact = {}
    stock_exact_by_stage = {}
    if stock_live:
        with stock_live.open(encoding="utf-8", newline="") as stream:
            for row in csv.DictReader(stream):
                key = row["name"], row["kind"]
                size = int(row["gpu_width"]), int(row["gpu_height"])
                if min(size) > 0:
                    stock_sizes.setdefault((row["stage"], *key), set()).add(size)
                    stock_global_sizes.setdefault(key, set()).add(size)
                    unity = int(row["unity_width"]), int(row["unity_height"])
                    stock_exact.setdefault((*key, unity), set()).add(size)
                    stock_exact_by_stage.setdefault((row["stage"], *key, unity), set()).add(size)

    with (live / "LiveTextureBindings.csv").open(encoding="utf-8", newline="") as stream:
        bound = {(row["stage"], row["texture_id"]) for row in csv.DictReader(stream)}
    stages = set()
    bodies = set()
    errors = []
    checked = 0
    checked_parts = 0
    technical_strips = {"ColorRamp", "ColorRamp2", "MovementBands"}
    checked_strips = set()
    with (live / "LiveTextureSizes.csv").open(encoding="utf-8", newline="") as stream:
        for row in csv.DictReader(stream):
            stage, name = row["stage"], row["name"]
            stages.add(stage.split("/", 1)[0])
            if stage.startswith("FLIGHT/"):
                bodies.add(stage)
            actual = int(row["gpu_width"]), int(row["gpu_height"])
            if stage == "MAINMENU" and name in technical_strips:
                checked_strips.add(name)
                if actual != (2, 4096):
                    errors.append(f"{stage} {name}: technical strip {actual}, expected 2 x 4096")
            if (stage == "EDITOR" and name.startswith(("Squad/Parts/", "Squad/zDeprecated/")) and
                    "/@thumbs/" not in name and row["kind"] == "Texture2D"):
                checked_parts += 1
                if min(actual) <= 0 or max(actual) > 512:
                    errors.append(f"{stage} {name}: part texture {actual}, expected a valid size up to 512")
            if (stage, row["texture_id"]) not in bound:
                continue
            unity = int(row["unity_width"]), int(row["unity_height"])
            sizes = expected.get((name, row["kind"], unity))
            identity = name, row["kind"], unity
            if sizes is None and identity in stock_scenery:
                sizes = stock_exact_by_stage.get((stage, *identity))
                if sizes is None:
                    observed = stock_exact.get(identity, ())
                    sizes = observed if len(observed) == 1 else ()
                if sizes:
                    checked += 1
                    if actual not in sizes:
                        errors.append(f"{stage} {name}: GPU {actual}, stock Q2 {sorted(sizes)}")
                continue
            if not sizes:
                continue
            checked += 1
            key = name, row["kind"]
            stock = stock_sizes.get((stage, *key))
            if stock is None:
                observed = stock_global_sizes.get(key, ())
                stock = observed if len(observed) == 1 else ()
            if actual not in sizes and (min(actual) <= 0 or actual not in stock):
                errors.append(f"{stage} {name}: GPU {actual}, expected {sorted(sizes)}")
    require({"MAINMENU", "SPACECENTER", "EDITOR", "FLIGHT"} <= stages, f"Incomplete live coverage: {sorted(stages)}")
    require(len(bodies) == 17, f"Expected 17 bodies, reached {len(bodies)}")
    require(checked > 0, "No bound scenery textures were measured")
    require(checked_parts > 0 and checked_strips == technical_strips, "Part textures or technical strips were not measured")
    print(f"Checked {checked} live scenery allocations across {len(bodies)} bodies, "
          f"{checked_parts} loaded part textures and {len(checked_strips)} technical strips")
    if errors:
        failures = live / "LiveTextureSizeFailures.txt"
        failures.write_text("\n".join(errors) + "\n", encoding="utf-8")
        raise ValueError(f"{len(errors)} live texture size regressions. Full list: {failures}")


def check_loading_art(inventory, path):
    originals = {}
    for row in inventory:
        originals.setdefault(row["name"], set()).add((row["w"], row["h"]))
    with path.open(encoding="utf-8", newline="") as stream:
        rows = list(csv.DictReader(stream))
    require(rows, "No visible loading artwork was measured")
    for row in rows:
        name = row["image"]
        size = int(row["texture_width"]), int(row["texture_height"])
        if name in originals:
            require(size in originals[name], f"Loading image {name} no longer has its original dimensions")
        source_aspect = float(row["source_width"]) / float(row["source_height"])
        target_aspect = float(row["rect_width"]) / float(row["rect_height"])
        require(row["preserve_aspect"] == "True" or abs(target_aspect / source_aspect - 1) < .005,
                f"Loading image {name} is stretched from {source_aspect:.3f} to {target_aspect:.3f}")
    print(f"Verified original dimensions and display aspect for {len(rows)} observed loading images")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path)
    parser.add_argument("inventory", type=Path)
    parser.add_argument("report", type=Path)
    parser.add_argument("--catalog", type=Path, default=Path(__file__).resolve().parents[1]
                        / "src/potato/stock-1125-mixed-mips.tsv")
    parser.add_argument("--live", type=Path, help="Report directory from the stand-only D3D11 probe")
    parser.add_argument("--live-reference", type=Path, help="Expected dimensions from a separate stock-quality audit")
    parser.add_argument("--stock-live", type=Path, help="Native sizes from an unmodified game at texture quality 2")
    parser.add_argument("--loading-art", type=Path, help="Visible artwork rectangles measured during loading")
    args = parser.parse_args()
    inventory = json.loads(args.inventory.read_text(encoding="utf-8-sig"))
    require(not inventory["errors"], "Stock inventory contains unreadable assets")
    rows = report(args.game, inventory["textures"], read_catalog(args.catalog), args.report)
    if args.loading_art:
        check_loading_art(inventory["textures"], args.loading_art)
    if args.live:
        if args.live_reference:
            with args.live_reference.open(encoding="utf-8", newline="") as stream:
                rows = [(row["path"], row["object_id"], row["name"], row["kind"],
                         int(row["stock_width"]), int(row["stock_height"]), int(row["stock_mips"]),
                         int(row["prepared_width"]), int(row["prepared_height"]), int(row["prepared_mips"]),
                         row["archive_policy"]) for row in csv.DictReader(stream)]
        check_live(rows, args.live, args.stock_live)
