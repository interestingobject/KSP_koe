using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Koe.Potato
{
    internal sealed unsafe class StockTerrainLz4Archive
    {
        private const int BlockSize = 65536;
        private const int CacheSlots = 64;
        private const string ArchiveHash = "047E87AC18C5EFB95029D9417D6FB30A956A61EC4C17C7361E9AAD93CA25C65F";

        private sealed class DecodedBlock
        {
            internal int Index = -1;
            internal readonly byte[] Bytes = new byte[BlockSize];
        }

        private sealed class Reader
        {
            internal readonly StockTerrainLz4Archive Owner;
            // Keep the last block private so another reader can replace a cache slot safely.
            internal readonly DecodedBlock Recent = new DecodedBlock();

            internal Reader(StockTerrainLz4Archive owner) { Owner = owner; }
        }

        [ThreadStatic] private static Reader reader;
        private readonly DecodedBlock[] cache = new DecodedBlock[CacheSlots];
        private readonly bool[] replaceSecond = new bool[CacheSlots / 2];
        private readonly StockMapWindow window;
        private readonly int[] offsets;
        private readonly int[] lengths;
        private int misses;
        private int restores;

        internal int CacheMisses => Volatile.Read(ref misses);
        internal int BulkRestores => Volatile.Read(ref restores);
        internal int MapCount { get; }

        internal StockTerrainLz4Archive(string path, IEnumerable<SceneMapRange> ranges)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
            using (var reader = new BinaryReader(stream, Encoding.ASCII, true))
            {
                string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                if (hash != ArchiveHash) throw new InvalidDataException("Terrain archive SHA-256 mismatch");
                stream.Position = 0;
                if (Encoding.ASCII.GetString(reader.ReadBytes(8)) != "KOEPQSL1")
                    throw new InvalidDataException("Invalid terrain archive signature");
                MapCount = reader.ReadInt32();
                int count = reader.ReadInt32();
                if (MapCount <= 0 || count <= 0 || 16L + 12L * MapCount + 8L * count > stream.Length)
                    throw new InvalidDataException("Invalid terrain archive index size");

                var byOffset = new Dictionary<int, SceneMapRange>();
                foreach (var range in ranges) byOffset.Add(range.Offset, range);
                var entries = new (SceneMapRange Range, int First)[MapCount];
                int next = 0;
                for (int i = 0; i < MapCount; ++i)
                {
                    int offset = reader.ReadInt32(), length = reader.ReadInt32(), first = reader.ReadInt32();
                    if (!byOffset.TryGetValue(offset, out var range) || range.Length != length ||
                        range.Name.IndexOf("biome", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        length <= 0 || length % BlockSize != 0 || first != next)
                        throw new InvalidDataException("Invalid terrain archive map entry");
                    entries[i] = (range, first);
                    byOffset.Remove(offset);
                    next = checked(next + length / BlockSize);
                }
                if (next != count) throw new InvalidDataException("Terrain archive block count mismatch");

                offsets = new int[count];
                lengths = new int[count];
                long position = stream.Position + 8L * count;
                for (int i = 0; i < count; ++i)
                {
                    int offset = reader.ReadInt32(), length = reader.ReadInt32();
                    if (offset != position || length <= 0 || length > BlockSize)
                        throw new InvalidDataException("Invalid terrain archive block entry");
                    offsets[i] = offset;
                    lengths[i] = length;
                    position += length;
                }
                if (position != stream.Length) throw new InvalidDataException("Terrain archive data size mismatch");

                using (var mapping = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read,
                                                                     HandleInheritability.None, true))
                    window = new StockMapWindow(mapping, 0, checked((int)stream.Length));
                foreach (var entry in entries) entry.Range.ArchiveBlock = entry.First;
            }
        }

        internal byte Read(int first, int index)
        {
            int id = first + index / BlockSize;
            var thread = reader;
            if (thread == null || thread.Owner != this) reader = thread = new Reader(this);
            var block = thread.Recent;
            if (block.Index != id) ReadBlock(id, block);
            return block.Bytes[index & (BlockSize - 1)];
        }

        private void ReadBlock(int id, DecodedBlock destination)
        {
            int pair = id & (CacheSlots / 2 - 1);
            int first = 2 * pair;
            lock (cache)
            {
                int slot;
                if (cache[first]?.Index == id) slot = first;
                else if (cache[first + 1]?.Index == id) slot = first + 1;
                else slot = first + (replaceSecond[pair] ? 1 : 0);
                var block = cache[slot] ?? (cache[slot] = new DecodedBlock());
                if (block.Index != id)
                {
                    block.Index = -1;
                    fixed (byte* output = block.Bytes) Decode(id, output);
                    block.Index = id;
                    ++misses;
                }
                replaceSecond[pair] = slot == first;
                Buffer.BlockCopy(block.Bytes, 0, destination.Bytes, 0, BlockSize);
            }
            destination.Index = id;
        }

        internal void Copy(int first, byte[] target)
        {
            fixed (byte* output = target)
                for (int offset = 0; offset < target.Length; offset += BlockSize)
                    Decode(first + offset / BlockSize, output + offset);
            Interlocked.Increment(ref restores);
        }

        private void Decode(int id, byte* output)
        {
            byte* input = window.Pointer + offsets[id];
            int bytes = lengths[id];
            if (bytes == BlockSize) Buffer.MemoryCopy(input, output, BlockSize, BlockSize);
            else DecodeBlock(input, bytes, output);
            GC.KeepAlive(window);
        }

        private static void DecodeBlock(byte* input, int length, byte* output)
        {
            byte* end = input + length;
            byte* target = output;
            byte* outputEnd = output + BlockSize;
            while (input < end)
            {
                int token = *input++;
                int literals = ReadLength(token >> 4, ref input, end);
                if (literals > end - input || literals > outputEnd - target)
                    throw new InvalidDataException("Invalid terrain LZ4 literals");
                Buffer.MemoryCopy(input, target, outputEnd - target, literals);
                input += literals;
                target += literals;
                if (input == end) break;

                if (end - input < 2) throw new InvalidDataException("Truncated terrain LZ4 offset");
                int distance = input[0] | input[1] << 8;
                input += 2;
                int match = ReadLength(token & 15, ref input, end) + 4;
                if (distance <= 0 || distance > target - output || match > outputEnd - target)
                    throw new InvalidDataException("Invalid terrain LZ4 match");
                byte* repeated = target - distance;
                int available = distance;
                while (match != 0)
                {
                    int copy = Math.Min(available, match);
                    Buffer.MemoryCopy(repeated, target, outputEnd - target, copy);
                    match -= copy;
                    target += copy;
                    available += copy;
                }
            }
            if (target != outputEnd) throw new InvalidDataException("Unexpected terrain LZ4 block length");
        }

        private static int ReadLength(int initial, ref byte* input, byte* end)
        {
            if (initial != 15) return initial;
            int extra;
            do
            {
                if (input == end) throw new InvalidDataException("Truncated terrain LZ4 length");
                extra = *input++;
                initial += extra;
            } while (extra == 255);
            return initial;
        }
    }
}
