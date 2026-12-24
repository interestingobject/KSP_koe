"""Build the stable Retooled texture indexes from the installed stock data."""

import argparse
from collections import defaultdict
from hashlib import sha256
from pathlib import Path
import json

import UnityPy


FACE_NAMES = (
    "GalaxyTex_PositiveX", "GalaxyTex_NegativeX", "GalaxyTex_NegativeY",
    "GalaxyTex_PositiveY", "GalaxyTex_PositiveZ", "GalaxyTex_NegativeZ",
)
FACE_BYTES = 134217888 // 6


def texture_ranges(data, asset_names, wanted):
    ranges = defaultdict(list)
    for name in asset_names:
        with_file = UnityPy.load(str(data / name))
        for reader in with_file.objects:
            if reader.type.name != "Texture2D" or reader.peek_name() not in wanted:
                continue
            texture = reader.read()
            stream = texture.m_StreamData
            if not stream or not stream.size:
                continue
            source = Path(stream.path).name
            if source != stream.path or not source.endswith(".assets.resS"):
                continue
            key = (texture.m_Name, texture.m_Width, texture.m_Height,
                   texture.m_MipCount, int(texture.m_TextureFormat))
            ranges[key].append((source, stream.offset, stream.size))
    return ranges


def chunks(data, source, offset, length, block_size=1024 * 1024):
    with (data / source).open("rb") as stream:
        stream.seek(offset)
        while length:
            block = stream.read(min(length, block_size))
            if not block:
                raise EOFError(f"Truncated texture range in {source}")
            length -= len(block)
            yield block


def digest(data, entry):
    hash_ = sha256()
    for block in chunks(data, *entry):
        hash_.update(block)
    return hash_.hexdigest()


def prepare(data, legacy, output):
    output.mkdir(parents=True, exist_ok=True)
    wanted = {}
    asset_names = set()
    for row in (legacy / "stock-textures.tsv.koefile").read_text().splitlines():
        name, source, _, length, old_hash, width, height, mips, fmt, binding = row.split("\t")
        wanted[(name, int(width), int(height), int(mips), int(fmt))] = (int(length), old_hash, binding)
        asset_names.add(source.removesuffix(".resS"))

    ranges = texture_ranges(data, sorted(asset_names), {key[0] for key in wanted})
    rows, missing, changed = [], [], []
    jool = None
    for key, (length, previous, binding) in wanted.items():
        matches = ranges[key]
        if len(matches) != 1 or matches[0][2] != length:
            missing.append({"texture": key, "binding": binding, "matches": matches})
            continue
        source, offset, length = matches[0]
        current = digest(data, matches[0])
        if current != previous:
            changed.append({"texture": key[0], "previous": previous, "stable": current})
        name, width, height, mips, fmt = key
        rows.append("\t".join(map(str, (name, source, offset, length, current,
                                        width, height, mips, fmt, binding))))
        if name == "swirlsMap" and binding == "Jool._SwirlRotationControlTexture" and fmt == 3:
            if length % 3:
                raise ValueError("Jool RGB payload has an invalid length")
            expanded = sha256()
            for block in chunks(data, source, offset, length, 3 * 65536):
                rgba = bytearray(len(block) // 3 * 4)
                rgba[0::4], rgba[1::4], rgba[2::4] = block[0::3], block[1::3], block[2::3]
                rgba[3::4] = b"\xff" * (len(block) // 3)
                expanded.update(rgba)
            jool = "\t".join(map(str, (source, offset, length, current, expanded.hexdigest())))
    (output / "stock-textures.tsv.koefile").write_text("\n".join(rows) + "\n", encoding="utf-8")
    if jool is not None:
        (output / "jool.tsv.koefile").write_text(jool, encoding="utf-8")
    else:
        raise ValueError("The stock Jool RGB texture is unresolved")

    # Stable retains the original BC7 LDR faces and stores its independent
    # BC6H HDR faces in resources.assets. Never substitute one for the other.
    for hdr, filename, format_, names, asset in (
        (False, "stock-galaxy.tsv.koefile", 25, FACE_NAMES, "sharedassets2.assets"),
        (True, "stock-galaxy-hdr.tsv.koefile", 24,
         tuple(name.replace("GalaxyTex_", "GalaxyTexHdr_") for name in FACE_NAMES), "resources.assets"),
    ):
        faces = texture_ranges(data, (asset,), set(names))
        aggregate = sha256()
        face_rows = []
        for face in names:
            matches = faces[(face, 4096, 4096, 13, format_)]
            if len(matches) != 1:
                raise ValueError(f"Stock galaxy face {face} is unresolved: {matches}")
            source, offset, length = matches[0]
            if source != asset + ".resS" or length != FACE_BYTES:
                raise ValueError(f"Stock galaxy face {face} has an unexpected backing range")
            face_digest = sha256()
            for block in chunks(data, source, offset, length):
                face_digest.update(block)
                aggregate.update(block)
            face_rows.append(f"{offset}\t{face_digest.hexdigest()}")
        (output / filename).write_text("\n".join([aggregate.hexdigest(), *face_rows]) + "\n", encoding="utf-8")
    (output / "runtime-mvid.txt.koefile").write_text(
        "b3526633-53e4-4240-8a13-33f4a5b2bca7", encoding="utf-8")
    report = {"scaled_textures": len(rows), "expected": len(wanted), "unresolved": missing,
              "changed_stock_payloads": changed, "galaxy_faces": 12,
              "jool_verified": True}
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("data", type=Path)
    parser.add_argument("legacy", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    print(json.dumps(prepare(args.data, args.legacy, args.output), indent=2))
