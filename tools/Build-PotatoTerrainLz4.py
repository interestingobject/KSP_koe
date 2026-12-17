"""Build a lossless 64 KiB block archive for the stock Epic PQS maps."""

import argparse
import csv
from hashlib import file_digest
import mmap
from pathlib import Path
import struct

import lz4.block


STOCK_HASH = "09e9525ab0fa6aa359fce06be20735bfbdb4e4339cc597da019ed2b7d5d81c3c"
BLOCK = 64 * 1024
RANGES = Path(__file__).resolve().parents[1] / "src/potato/stock-1125-map-ranges.tsv"


def build(stock, archive):
    with RANGES.open(newline="", encoding="utf-8-sig") as stream:
        maps = [(int(row["offset"]), int(row["size"])) for row in csv.DictReader(stream, delimiter="\t")
                if "biome" not in row["map"].lower()]
    if not maps or any(size <= 0 or size % BLOCK for _, size in maps):
        raise ValueError("Terrain ranges must end on block boundaries")
    count = sum(size // BLOCK for _, size in maps)
    with stock.open("rb") as stream:
        if file_digest(stream, "sha256").hexdigest() != STOCK_HASH:
            raise ValueError("The stock planetary archive does not match KSP 1.12.5.3190")
        with mmap.mmap(stream.fileno(), 0, access=mmap.ACCESS_READ) as source, archive.open("xb") as out:
            out.write(struct.pack("<8sii", b"KOEPQSL1", len(maps), count))
            block_index = 0
            for offset, size in maps:
                out.write(struct.pack("<iii", offset, size, block_index))
                block_index += size // BLOCK
            index = out.tell()
            out.seek(index + count * 8)
            positions = []
            for offset, size in maps:
                for position in range(offset, offset + size, BLOCK):
                    data = source[position:position + BLOCK]
                    encoded = lz4.block.compress(data, mode="fast", store_size=False)
                    if len(encoded) < len(data):
                        if lz4.block.decompress(encoded, uncompressed_size=BLOCK) != data:
                            raise ValueError(f"Round-trip mismatch at stock offset {position}")
                    else:
                        encoded = data
                    positions.append(struct.pack("<ii", out.tell(), len(encoded)))
                    out.write(encoded)
            total = out.tell()
            out.seek(index)
            out.writelines(positions)
    with archive.open("rb") as stream:
        print(f"{len(maps)} maps, {count} blocks, {count * BLOCK} -> {total} bytes")
        print(file_digest(stream, "sha256").hexdigest())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("stock", type=Path)
    parser.add_argument("archive", type=Path)
    arguments = parser.parse_args()
    build(arguments.stock, arguments.archive)
