using System;
using System.IO;
using System.Security.Cryptography;

namespace Koe.Potato
{
    internal static class StockAtlasProjection
    {
        private const long StockLength = 211657432;
        private const string StockHash = "A202A2D90CBFE1BAF840D5F1437F856C116BCA3FE5D0C64C4EE7E5F5188CE168";
        private const string ProjectedHash = "DE5F237C91AC99EA97E5ABC0322CD8216975F41241A27B1068886CF8A949D40B";

        // Offsets and dimensions in the verified 1.12.5 sharedassets0 archive.
        private static readonly Atlas[] Atlases = {
            new Atlas(36828, 3468384, 116, 4096),    // drfont_daraehand_Basic
            new Atlas(36848, 20245728, 108, 2048),  // 851H-kktt02
            new Atlas(36868, 24440152, 120, 4096),  // NotoSansCJK-K01-Regular
            new Atlas(36908, 42266208, 120, 4096),  // NotoSansCJK-K02-Regular
            new Atlas(36968, 59043872, 116, 4096),  // NotoSansCJK04-Regular
            new Atlas(37008, 76345624, 108, 4096),  // 851H-kktt01
            new Atlas(37088, 93385536, 116, 4096),  // NotoSansCJK02-Regular
            new Atlas(37108, 110162880, 116, 4096), // NotoSansCJK03-Regular
        };

        private struct Atlas
        {
            internal readonly int SizeOffset, ObjectOffset, HeaderSize, Width;

            internal Atlas(int sizeOffset, int objectOffset, int headerSize, int width)
            {
                SizeOffset = sizeOffset;
                ObjectOffset = objectOffset;
                HeaderSize = headerSize;
                Width = width;
            }
        }

        internal static void Prepare(string original, string projected)
        {
            using (var source = File.OpenRead(original))
            {
                if (!Matches(source, StockHash)) throw new InvalidDataException("Unreviewed stock font archive");
                if (File.Exists(projected))
                    using (var cached = File.OpenRead(projected))
                        if (Matches(cached, ProjectedHash)) return;

                string pending = projected + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var target = new FileStream(pending, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    using (var writer = new BinaryWriter(target))
                    {
                        source.Position = 0;
                        source.CopyTo(target, 128 * 1024);
                        var rows = new byte[8192];
                        var reduced = new byte[2048];
                        var trailer = new byte[12];
                        foreach (var atlas in Atlases)
                            WriteReducedAtlas(source, writer, atlas, rows, reduced, trailer);
                        writer.Flush();
                        if (!Matches(target, ProjectedHash))
                            throw new InvalidDataException("Unexpected stock font archive projection");
                    }
                    if (File.Exists(projected)) File.Replace(pending, projected, null);
                    else File.Move(pending, projected);
                }
                finally
                {
                    if (File.Exists(pending)) File.Delete(pending);
                }
            }
        }

        private static void WriteReducedAtlas(Stream source, BinaryWriter target, Atlas atlas,
                                              byte[] rows, byte[] reduced, byte[] trailer)
        {
            Stream output = target.BaseStream;
            int width = atlas.Width, half = width / 2;
            int pixels = atlas.ObjectOffset + atlas.HeaderSize;
            int compactSize = half * half;
            output.Position = atlas.SizeOffset;
            target.Write(atlas.HeaderSize + compactSize + trailer.Length);
            output.Position = pixels - 72;
            target.Write(half);
            target.Write(half);
            target.Write(compactSize);
            output.Position = pixels - 52;
            target.Write(false);
            output.Position = pixels - sizeof(int);
            target.Write(compactSize);
            source.Position = pixels;
            for (int y = 0; y < half; ++y)
            {
                ReadFully(source, rows, width * 2);
                for (int x = 0; x < half; ++x)
                {
                    int at = x * 2;
                    reduced[x] = (byte)((rows[at] + rows[at + 1] + rows[width + at] + rows[width + at + 1] + 2) / 4);
                }
                target.Write(reduced, 0, half);
            }
            ReadFully(source, trailer, trailer.Length);
            target.Write(trailer);
        }

        private static void ReadFully(Stream source, byte[] buffer, int count)
        {
            for (int offset = 0; offset < count;)
            {
                int read = source.Read(buffer, offset, count - offset);
                if (read == 0) throw new EndOfStreamException("Truncated stock font archive");
                offset += read;
            }
        }

        private static bool Matches(Stream file, string expected)
        {
            if (file.Length != StockLength) return false;
            file.Position = 0;
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") == expected;
        }
    }
}
