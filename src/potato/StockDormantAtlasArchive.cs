using System;
using System.IO;
using System.Security.Cryptography;

namespace Koe.Potato
{
    internal static class StockDormantAtlasArchive
    {
        private const long StockLength = 211657432;
        private const long StockStreamLength = 819211580;
        private const int BankLength = 44187648;
        private const string StockHash = "A202A2D90CBFE1BAF840D5F1437F856C116BCA3FE5D0C64C4EE7E5F5188CE168";
        private const string ProjectionHash = "30847FAF270B12378AC6953DD5C8C03A3DCD09865ECC3DCAF1D3B1805117EF39";
        private const string AudioProjectionHash = "92DB1690E8C3CB61DB779F18DC4F5702A975E32732E1E86DC189485669E2BC5B";
        private const string BootArtProjectionHash = "079B3D3F0C5824A831BF150AD38FC108D6F444D03973B33429B04EE3462101F4";
        private const long EpicD3D11Length = 80006712;
        private const string EpicD3D11Hash = "A4AA4147FA6145A525BFB9406A2899003834396D1BA963FE6C01891309609F12";
        private const string EpicD3D11PcmHash = "20B6EB95ECEB74E4B9836E688F441805F7786B5AF823AD3A6D9B61FF1D0E582E";
        private const string EpicD3D11ShadowHash = "4F0F3D6B4B385E1757748B864D3F88B5437D717F8C026F31C7C174ACEFAEDF14";
        private const string EpicStartupFacilityHash = "B79A6BFFFC38587C07B32593AD09537D1280E128DB0ED4AA10D446B1D313F678";
        private const string EpicStreamedAmbienceHash = "56DDCE79DB9331893AFB8E9A42C1380EFC0882CD41FC9FF58FA0703A6C80DFCB";
        private const string EpicResidentMipHash = "F8A2DB88372D5F83E41A9FF7AF1D9144204D8D2CF586203A0FEFB04D667F3114";
        private const string EpicRawMipHash = "74BDB21A9C5225000741A3BFB734E1202EF321814131DB419F8949B5F0F31A5D";
        private const string EpicResidentMipStreamedAmbienceHash = "F8525695A828195BF6E4B2B5E6FEEFC774A5C0D7A5B30A4D58329F9BB70A939F";
        private const string EpicForwardHash = "142347651999B9E6D04CBF8E21489655DC169EB257CC8C86D75AE438835FD910";
        private const string EpicForwardStreamedAudioHash = "E2206C66464D2CF1C1311DC9AD8724EB3C2CF9230A839798D6EC690AC3951014";
        private const int EpicD3D11ShadowLength = 76409368;
        private const int EpicForwardLength = 75804720;
        private const string BankHash = "7D9B205191BE368DBF02A5747AE04DCAEA32FE710EA4C14562EEE897B69FC0E0";

        internal static readonly Record[] Atlases = {
            new Record("HappyZcool", 36808, 3468240, 104, 4096, 4096, 763401676, 0),
            new Record("drfont_daraehand_Basic", 36828, 3468384, 116, 4096, 4096, -1, 4194304),
            new Record("851H-kktt02", 36848, 20245728, 108, 2048, 2048, -1, 8388608),
            new Record("NotoSansCJK-K01-Regular", 36868, 24440152, 120, 4096, 4096, -1, 9437184),
            new Record("NotoSansCJK-K02-Regular", 36908, 42266208, 120, 4096, 4096, -1, 13631488),
            new Record("NotoSansCJKtc-Regular", 36928, 59043560, 116, 4096, 4096, 780178892, 17825792),
            new Record("NotoSansCJK04-Regular", 36968, 59043872, 116, 4096, 4096, -1, 22020096),
            new Record("851H-kktt01", 37008, 76345624, 108, 4096, 4096, -1, 26214400),
            new Record("NotoSansCJKjp-Regular", 37068, 93385376, 116, 4096, 2048, 801674700, 30408704),
            new Record("NotoSansCJK02-Regular", 37088, 93385536, 116, 4096, 4096, -1, 32505856),
            new Record("NotoSansCJK03-Regular", 37108, 110162880, 116, 4096, 4096, -1, 36700160),
            new Record("HappyZcool02", 37128, 126940224, 108, 4096, 2048, 810063308, 40894464),
            new Record("NotoSansCJK-J-Regular", 36888, 41217504, 116, 1024, 1024, -1, 42991616),
            new Record("851H-kktt-J", 36988, 75821216, 108, 1024, 512, -1, 43253760),
            new Record("NotoSansCJK-Jext-Regular", 37028, 93122960, 120, 1024, 512, 801150412, 43384832, divisor: 1),
            new Record("HappyZcool03", 18708, 1020832, 108, 512, 512, 0, 43909120, divisor: 1),
            new Record("HappyZcool04", 18728, 1020984, 108, 128, 128, 262144, 44171264, divisor: 1),
        };

        internal sealed class Record
        {
            internal readonly string Name;
            internal readonly int SizeOffset, ObjectOffset, HeaderSize, Width, Height, StreamOffset, BankOffset;
            internal readonly int Divisor;
            internal bool Streamed => StreamOffset >= 0;
            internal int LoadedWidth => Width / Divisor;
            internal int LoadedHeight => Height / Divisor;

            internal Record(string name, int sizeOffset, int objectOffset, int headerSize,
                            int width, int height, int streamOffset, int bankOffset, int divisor = 2)
            {
                Name = name + " SDF Atlas";
                SizeOffset = sizeOffset;
                ObjectOffset = objectOffset;
                HeaderSize = headerSize;
                Width = width;
                Height = height;
                StreamOffset = streamOffset;
                BankOffset = bankOffset;
                Divisor = divisor;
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
                            var input = atlas.Streamed ? resources : source;
                            input.Position = atlas.Streamed ? atlas.StreamOffset : pixels;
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

        internal static bool HasPreparedInput(string archive, string bank, out bool hasFacilityPlaceholder)
        {
            hasFacilityPlaceholder = false;
            using (var input = File.OpenRead(archive))
            using (var reader = new BinaryReader(input))
            {
                if (input.Length == EpicD3D11Length || input.Length == EpicD3D11ShadowLength ||
                    input.Length == EpicForwardLength)
                {
                    using (var sha = SHA256.Create())
                    {
                        string hash = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                        bool facility = hash == EpicStartupFacilityHash || hash == EpicStreamedAmbienceHash ||
                                        hash == EpicResidentMipHash || hash == EpicRawMipHash ||
                                        hash == EpicResidentMipStreamedAmbienceHash || hash == EpicForwardHash ||
                                        hash == EpicForwardStreamedAudioHash;
                        if (!facility && hash != EpicD3D11Hash && hash != EpicD3D11PcmHash &&
                            hash != EpicD3D11ShadowHash)
                            return false;
                        if (!Matches(bank, BankLength, BankHash)) return false;
                        hasFacilityPlaceholder = facility;
                        return true;
                    }
                }
                if (input.Length != StockLength) return false;
                var first = Atlases[0];
                input.Position = first.ObjectOffset + first.HeaderSize - 72;
                if (reader.ReadInt32() != 1) return false;
                input.Position = 0;
                using (var sha = SHA256.Create())
                {
                    string hash = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                    return (hash == ProjectionHash || hash == AudioProjectionHash || hash == BootArtProjectionHash) &&
                           Matches(bank, BankLength, BankHash);
                }
            }
        }

        private static void WritePixels(Stream source, Stream bank, Record atlas, byte[] rows, byte[] reduced)
        {
            int width = atlas.Width;
            for (int y = 0; y < atlas.LoadedHeight; ++y)
            {
                int count = width * atlas.Divisor;
                for (int offset = 0; offset < count;)
                {
                    int read = source.Read(rows, offset, count - offset);
                    if (read == 0) throw new EndOfStreamException(atlas.Name);
                    offset += read;
                }
                if (atlas.Divisor == 1)
                {
                    bank.Write(rows, 0, width);
                    continue;
                }
                for (int x = 0; x < atlas.LoadedWidth; ++x)
                {
                    int at = x * 2;
                    reduced[x] = (byte)((rows[at] + rows[at + 1] + rows[width + at] + rows[width + at + 1] + 2) / 4);
                }
                bank.Write(reduced, 0, atlas.LoadedWidth);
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
