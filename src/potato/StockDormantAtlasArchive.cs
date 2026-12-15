using System;
using System.IO;
using System.Security.Cryptography;

namespace Koe.Potato
{
    internal static class StockDormantAtlasArchive
    {
        private const long StockLength = 211657432;
        private const long StockStreamLength = 819211580;
        private const int BankLength = 42991616;
        private const string StockHash = "A202A2D90CBFE1BAF840D5F1437F856C116BCA3FE5D0C64C4EE7E5F5188CE168";
        private const string ProjectionHash = "12E6218E15CB88618F81872B8C07A617D0E8597F30B5D15353ECA56E4844E1C3";
        private const string BankHash = "6EB2826640F0EEC2521D7DEA0ACE170E705D20591855B2E9D127587C0E5868A5";

        internal static readonly Record[] Atlases = {
            new Record("HappyZcool", 36808, 3468240, 104, 4096, 4096, 763401676, 0),
            new Record("drfont_daraehand_Basic", 36828, 3468384, 116, 4096, 4096, 0, 4194304),
            new Record("851H-kktt02", 36848, 20245728, 108, 2048, 2048, 0, 8388608),
            new Record("NotoSansCJK-K01-Regular", 36868, 24440152, 120, 4096, 4096, 0, 9437184),
            new Record("NotoSansCJK-K02-Regular", 36908, 42266208, 120, 4096, 4096, 0, 13631488),
            new Record("NotoSansCJKtc-Regular", 36928, 59043560, 116, 4096, 4096, 780178892, 17825792),
            new Record("NotoSansCJK04-Regular", 36968, 59043872, 116, 4096, 4096, 0, 22020096),
            new Record("851H-kktt01", 37008, 76345624, 108, 4096, 4096, 0, 26214400),
            new Record("NotoSansCJKjp-Regular", 37068, 93385376, 116, 4096, 2048, 801674700, 30408704),
            new Record("NotoSansCJK02-Regular", 37088, 93385536, 116, 4096, 4096, 0, 32505856),
            new Record("NotoSansCJK03-Regular", 37108, 110162880, 116, 4096, 4096, 0, 36700160),
            new Record("HappyZcool02", 37128, 126940224, 108, 4096, 2048, 810063308, 40894464),
        };

        internal sealed class Record
        {
            internal readonly string Name;
            internal readonly int SizeOffset, ObjectOffset, HeaderSize, Width, Height, StreamOffset, BankOffset;

            internal Record(string name, int sizeOffset, int objectOffset, int headerSize,
                            int width, int height, int streamOffset, int bankOffset)
            {
                Name = name + " SDF Atlas";
                SizeOffset = sizeOffset;
                ObjectOffset = objectOffset;
                HeaderSize = headerSize;
                Width = width;
                Height = height;
                StreamOffset = streamOffset;
                BankOffset = bankOffset;
            }
        }

        internal static void Prepare(string original, string projection, string bank)
        {
            using (var source = File.OpenRead(original))
            using (var resources = File.OpenRead(original + ".resS"))
            {
                if (!Matches(source, StockLength, StockHash) || resources.Length != StockStreamLength)
                    throw new InvalidDataException("Unreviewed stock atlas archives");
                if (Matches(projection, StockLength, ProjectionHash) && Matches(bank, BankLength, BankHash)) return;

                string stamp = "." + Guid.NewGuid().ToString("N") + ".tmp";
                string assetCandidate = projection + stamp, bankCandidate = bank + stamp;
                try
                {
                    using (var asset = new FileStream(assetCandidate, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    using (var raw = new FileStream(bankCandidate, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    using (var writer = new BinaryWriter(asset))
                    {
                        source.Position = 0;
                        source.CopyTo(asset, 128 * 1024);
                        var rows = new byte[8192];
                        var reduced = new byte[2048];
                        var placeholder = new byte[16];
                        foreach (var atlas in Atlases)
                        {
                            int pixels = atlas.ObjectOffset + atlas.HeaderSize;
                            var input = atlas.StreamOffset == 0 ? source : resources;
                            input.Position = atlas.StreamOffset == 0 ? pixels : atlas.StreamOffset;
                            if (raw.Position != atlas.BankOffset) throw new InvalidDataException(atlas.Name);
                            WritePixels(input, raw, atlas, rows, reduced);

                            asset.Position = atlas.SizeOffset;
                            writer.Write(atlas.HeaderSize + placeholder.Length);
                            asset.Position = pixels - 72;
                            writer.Write(1);
                            writer.Write(1);
                            writer.Write(1);
                            asset.Position = pixels - 52;
                            writer.Write(true);
                            asset.Position = pixels - sizeof(int);
                            writer.Write(1);
                            writer.Write(placeholder);
                        }
                        writer.Flush();
                        raw.Flush();
                        if (!Matches(asset, StockLength, ProjectionHash) || !Matches(raw, BankLength, BankHash))
                            throw new InvalidDataException("Unexpected dormant atlas projection");
                    }
                    Publish(bankCandidate, bank);
                    Publish(assetCandidate, projection);
                }
                finally
                {
                    if (File.Exists(assetCandidate)) File.Delete(assetCandidate);
                    if (File.Exists(bankCandidate)) File.Delete(bankCandidate);
                }
            }
        }

        private static void WritePixels(Stream source, Stream bank, Record atlas, byte[] rows, byte[] reduced)
        {
            int width = atlas.Width, half = width / 2;
            for (int y = 0; y < atlas.Height / 2; ++y)
            {
                int count = width * 2;
                for (int offset = 0; offset < count;)
                {
                    int read = source.Read(rows, offset, count - offset);
                    if (read == 0) throw new EndOfStreamException(atlas.Name);
                    offset += read;
                }
                for (int x = 0; x < half; ++x)
                {
                    int at = x * 2;
                    reduced[x] = (byte)((rows[at] + rows[at + 1] + rows[width + at] + rows[width + at + 1] + 2) / 4);
                }
                bank.Write(reduced, 0, half);
            }
        }

        private static bool Matches(string path, long length, string expected)
        {
            if (!File.Exists(path)) return false;
            using (var stream = File.OpenRead(path)) return Matches(stream, length, expected);
        }

        private static bool Matches(Stream file, long length, string expected)
        {
            if (file.Length != length) return false;
            file.Position = 0;
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") == expected;
        }

        private static void Publish(string pending, string target)
        {
            if (File.Exists(target)) File.Replace(pending, target, null);
            else File.Move(pending, target);
        }
    }
}
