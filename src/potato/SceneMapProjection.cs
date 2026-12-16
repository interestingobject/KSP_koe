using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Soe.Menu;

namespace Koe.Potato
{
    internal sealed class SceneMapRange
    {
        internal readonly string Name;
        internal readonly int Width, Height, Channels, Offset, Length;
        internal StockMapWindow Window;
        internal int UsedInEpoch;
        internal int TerrainEpoch;
        internal int ArchiveBlock = -1;

        internal SceneMapRange(string line)
        {
            string[] row = line.Split('\t');
            if (row.Length != 7 || row[0].Length == 0) throw new InvalidDataException("Invalid stock map record");
            Name = row[0];
            Width = Parse(row[2]);
            Height = Parse(row[3]);
            Channels = Parse(row[4]);
            Offset = Parse(row[5]);
            Length = Parse(row[6]);
            if (Width <= 0 || Height <= 0 || Channels < 1 || Channels > 4 ||
                Offset < SceneMapProjection.HeaderBytes + 4 || (Offset & 3) != 0 ||
                (long)Width * Height * Channels != Length || (Length & 7) != 0)
                throw new InvalidDataException("Invalid stock map extent: " + Name);
        }

        private static int Parse(string value)
        {
            return int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
        }
    }

    internal static class SceneMapProjection
    {
        private const string SourceSha256 = "09E9525AB0FA6AA359FCE06BE20735BFBDB4E4339CC597DA019ED2B7D5D81C3C";
        private const string ProjectionSha256 = "81FB85CCB54F107AFA49210F8CFB5310FD876DFD63FC7DA1B571B5F2CD6C46F6";
        private const string MixedProjectionSha256 = "A551EC79F39A68D562681732C26982F59958C46E16675F11D773301AB29B9225";
        private const string EpicProjectionSha256 = "DDF82239AAF32FB2020CED0EF20D3991052A62A64EF7F50F129D4F13AE434D0A";
        private const string EpicD3D11ProjectionSha256 = "59A02533176BCB80272593407F6F146FB8BD1F9787AB24BCDA31C340FC63CE9D";
        private const string EpicD3D11PcmProjectionSha256 = "D1D09F3F20C3D79704A54AC69D3C808A7C95D758FD8E416B6CE2642710B78E47";
        private const string EpicD3D11ShadowProjectionSha256 = "844F1AB1915F429D259D0FCA15860CA6D1DAE87AA899CB89E2915194E0A5A2D7";
        private const string EpicD3D11PackedVerticesSha256 = "19455FA9CD89997489E7BF528EBEE2268223FEE9C1A2CFEE6900B8F6FC77EF23";
        private const string EpicD3D11ResidentMipSha256 = "F8B07FFA7C2B8DECBB6BCC759B44F0DD858087FCD24B49FBC4DB45792E85A5D2";
        private const string EpicD3D11RawMipSha256 = "BB9D70D9642AC2B32653E6BE0B7973EEF684A911BE6189EDF900D94A8D490B6C";
        private const string EpicDetailTailSha256 = "D8B346FCF3986E90480CE48410376E538B2F12CD8CBC9CC235145157186C339A";
        private const string EpicStreamingWorldSha256 = "BC4936F603576DF6E069EB7B62D4658894AE70EC253521338EF0B05BE49219D0";
        private const string EpicForwardWorldSha256 = "96ADD94C74B3C6CA3774CB13ED7682B6A7360DF5BD0167B040A0E3434238475B";
        private const string EpicDetailBankSha256 = "21C041F9C14B8F8AE9F91A301712E9FA3FF8D67BB174CFD34DCC1256460F2EF8";
        private static bool MixedPolicy => StartupOptions.PotatoModeEnabled;
        private static bool EpicPolicy => StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024;
        private const int SourceBytes = 552175132;
        private const int CountOffset = 3649, TableStart = 3656, TableCount = 21148, EntryBytes = 20;
        internal const int HeaderBytes = 427856;

        private sealed class Edit
        {
            internal readonly int Offset, Before;
            internal readonly byte[] Bytes;
            internal int Saved { get { return Before - Bytes.Length; } }

            internal Edit(int offset, int before, byte[] bytes)
            {
                Offset = offset;
                Before = before;
                Bytes = bytes;
            }
        }

        internal static List<SceneMapRange> ReadRanges(string path)
        {
            var ranges = new List<SceneMapRange>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            using (var stream = File.OpenText(path))
            {
                if (stream.ReadLine() != "map\tname\twidth\theight\tchannels\toffset\tsize")
                    throw new InvalidDataException("Missing stock map catalog header");
                for (string line; (line = stream.ReadLine()) != null;)
                {
                    var range = new SceneMapRange(line);
                    if (!names.Add(range.Name))
                        throw new InvalidDataException("Duplicate stock map name: " + range.Name);
                    ranges.Add(range);
                }
            }
            if (ranges.Count != 34) throw new InvalidDataException("Unexpected number of stock map payloads");
            ranges.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            long end = HeaderBytes;
            foreach (var range in ranges)
            {
                if ((long)range.Offset - 4 < end || (long)range.Offset + range.Length > SourceBytes)
                    throw new InvalidDataException("Overlapping stock map extents");
                end = (long)range.Offset + range.Length;
            }
            return ranges;
        }

        internal static string Prepare(string sourcePath, string destination, List<SceneMapRange> ranges,
                                       IReadOnlyList<StockMixedTextureCatalog.Patch> visualEdits)
        {
            using (var source = File.OpenRead(sourcePath))
            {
                if (source.Length != SourceBytes || Digest(source) != SourceSha256)
                    throw new InvalidDataException("Unreviewed stock scene archive");
                if (EpicPolicy && UnityEngine.SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Direct3D11)
                {
                    string d3d = Path.Combine(Path.GetDirectoryName(destination), "stock-1125-epic-d3d11-sharedassets9.assets");
                    if (File.Exists(d3d))
                        using (var prepared = File.OpenRead(d3d))
                        {
                            string digest = Digest(prepared);
                            if (digest == EpicD3D11ProjectionSha256 || digest == EpicD3D11PcmProjectionSha256)
                                return d3d;
                            if (GameSettings.SHADOWS_QUALITY == 0 &&
                                UnityEngine.QualitySettings.shadows == UnityEngine.ShadowQuality.Disable)
                            {
                                if (digest == EpicD3D11ShadowProjectionSha256)
                                {
                                    UnityEngine.Debug.Log("[KOE Potato Mode] Using the Direct3D world shader archive for disabled shadows");
                                    return d3d;
                                }
                                bool detailBank = digest == EpicDetailTailSha256 || digest == EpicStreamingWorldSha256 ||
                                                  digest == EpicForwardWorldSha256;
                                if ((digest == EpicD3D11PackedVerticesSha256 || digest == EpicD3D11ResidentMipSha256 ||
                                     digest == EpicD3D11RawMipSha256 || (detailBank && HasDetailBank(sourcePath))) &&
                                    PackedVertexFormatsSupported())
                                {
                                    UnityEngine.Debug.Log("[KOE Potato Mode] Using the Direct3D world archive with compact static vertex streams");
                                    return d3d;
                                }
                            }
                        }
                }
                source.Position = 0;
                var header = new byte[HeaderBytes];
                ReadFully(source, header, header.Length);
                VerifyHeader(header);
                var edits = BuildEdits(ranges, visualEdits);
                int projectedBytes = RewriteIndex(header, edits);

                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                if (MatchesProjection(destination, projectedBytes)) return destination;
                string pending = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var target = File.Open(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        target.Write(header, 0, header.Length);
                        var buffer = new byte[128 * 1024];
                        foreach (var edit in edits)
                        {
                            CopyBytes(source, target, edit.Offset - source.Position, buffer);
                            target.Write(edit.Bytes, 0, edit.Bytes.Length);
                            source.Position += edit.Before;
                        }
                        CopyBytes(source, target, source.Length - source.Position, buffer);
                        if (target.Position != projectedBytes)
                            throw new InvalidDataException("Incomplete projected stock scene");
                    }

                    if (!MatchesProjection(pending, projectedBytes))
                        throw new InvalidDataException("Generated stock scene index does not match the reviewed projection");
                    if (File.Exists(destination))
                        File.Replace(pending, destination, null);
                    else
                        File.Move(pending, destination);
                    return destination;
                }
                finally
                {
                    if (File.Exists(pending)) File.Delete(pending);
                }
            }
        }

        private static bool HasDetailBank(string sourcePath)
        {
            string file = Path.Combine(Path.GetDirectoryName(sourcePath), "koe_epic_world_details.resS");
            if (!File.Exists(file)) return false;
            using (var bank = File.OpenRead(file))
                return bank.Length == 3 * 1024 * 1024 && Digest(bank) == EpicDetailBankSha256;
        }

        private static bool PackedVertexFormatsSupported()
        {
            return UnityEngine.SystemInfo.SupportsVertexAttributeFormat(UnityEngine.Rendering.VertexAttributeFormat.SNorm8, 4) &&
                   UnityEngine.SystemInfo.SupportsVertexAttributeFormat(UnityEngine.Rendering.VertexAttributeFormat.SNorm16, 4) &&
                   UnityEngine.SystemInfo.SupportsVertexAttributeFormat(UnityEngine.Rendering.VertexAttributeFormat.Float16, 2) &&
                   UnityEngine.SystemInfo.SupportsVertexAttributeFormat(UnityEngine.Rendering.VertexAttributeFormat.Float16, 4);
        }

        private static List<Edit> BuildEdits(IEnumerable<SceneMapRange> ranges,
                                            IReadOnlyList<StockMixedTextureCatalog.Patch> visualEdits)
        {
            var edits = new List<Edit>();
            var emptyArray = new byte[sizeof(int)];
            foreach (var range in ranges)
                edits.Add(new Edit(range.Offset - sizeof(int), range.Length + sizeof(int), emptyArray));

            int terrainMip = EpicPolicy ? 3 : MixedPolicy ? 2 : 1;
            RetainTerrainMipTail(edits, 88859656, 1024, 4, 11, terrainMip); // diffuseTextureArray
            RetainTerrainMipTail(edits, 122414184, 512, 3, 10, terrainMip); // normalTextureArray
            if (EpicPolicy)
            {
                const int noise = 79272128;
                const int firstMipBytes = 128 * 128 * 128 * 4;
                const int tailBytes = 9586980 - firstMipBytes;
                edits.Add(Ints(noise + 36, 64, 64, 64, 7, tailBytes));
                edits.Add(Ints(noise + 84, tailBytes));
                edits.Add(new Edit(noise + 88, firstMipBytes, Array.Empty<byte>()));
            }
            byte[] preloadOff = { 0 };
            foreach (int offset in StockEffectAudio.PreloadFlag.Values)
                edits.Add(new Edit(offset, 1, preloadOff));
            const int swirl = 939616;
            edits.Add(Ints(swirl + 24, JoolSwirlProjection.Width, JoolSwirlProjection.Height, JoolSwirlProjection.Size));
            if (JoolSwirlProjection.HalfResolution) edits.Add(Ints(swirl + 36, JoolSwirlProjection.Format));
            edits.Add(Ints(swirl + 96, 0, JoolSwirlProjection.Size));
            byte[] resource = Encoding.ASCII.GetBytes(JoolSwirlProjection.Name);
            if (resource.Length != 25) throw new InvalidDataException("Unexpected Jool resource name length");
            edits.Add(new Edit(swirl + 108, resource.Length, resource));
            if (visualEdits != null)
                foreach (var patch in visualEdits)
                    edits.Add(new Edit(patch.Offset, patch.Before.Length, patch.After));
            edits.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            return edits;
        }

        private static void RetainTerrainMipTail(List<Edit> edits, int objectOffset, int side, int bytesPerPixel,
                                                 int mips, int firstMip)
        {
            const int layers = 6;
            const int pixelData = 92;
            int chain = 0, omitted = 0;
            for (int mip = 0; mip < mips; ++mip)
            {
                int edge = side >> mip;
                int bytes = edge * edge * bytesPerPixel;
                chain += bytes;
                if (mip < firstMip) omitted += bytes;
            }
            int keptBytes = (chain - omitted) * layers;
            edits.Add(Ints(objectOffset + 40, side >> firstMip, side >> firstMip));
            edits.Add(Ints(objectOffset + 52, mips - firstMip, keptBytes));
            edits.Add(Ints(objectOffset + 88, keptBytes));
            for (int i = 0; i < layers; ++i)
                edits.Add(new Edit(objectOffset + pixelData + i * chain, omitted, Array.Empty<byte>()));
        }

        private static Edit Ints(int offset, params int[] values)
        {
            var result = new byte[values.Length * sizeof(int)];
            for (int i = 0; i < values.Length; ++i)
                WriteInt(result, i * sizeof(int), values[i]);
            return new Edit(offset, result.Length, result);
        }

        private static bool MatchesProjection(string path, int expectedSize)
        {
            if (!File.Exists(path)) return false;
            using (var stream = File.OpenRead(path))
                return stream.Length == expectedSize &&
                       Digest(stream) == (EpicPolicy ? EpicProjectionSha256 : MixedPolicy ? MixedProjectionSha256 : ProjectionSha256);
        }

        private static void VerifyHeader(byte[] header)
        {
            if (ReadBigEndian(header, 0) != HeaderBytes - 20 || ReadBigEndian(header, 4) != SourceBytes ||
                ReadBigEndian(header, 8) != 21 || ReadBigEndian(header, 12) != HeaderBytes ||
                header[16] != 0 || BitConverter.ToInt32(header, CountOffset) != TableCount)
                throw new InvalidDataException("Unreviewed stock serialized-file index");
        }

        private static int RewriteIndex(byte[] header, IList<Edit> edits)
        {
            int cut = 0, removed = 0, previousStart = HeaderBytes;
            for (int i = 0; i < TableCount; ++i)
            {
                int entry = TableStart + i * EntryBytes;
                int start = HeaderBytes + BitConverter.ToInt32(header, entry + 8);
                int bytes = BitConverter.ToInt32(header, entry + 12);
                if (start < previousStart || bytes <= 0 || (long)start + bytes > SourceBytes)
                    throw new InvalidDataException("Unexpected stock object extent");
                previousStart = start;
                WriteInt(header, entry + 8, start - HeaderBytes - removed);
                int oldEnd = start + bytes;
                int editEnd = start;
                int saved = 0;
                while (cut < edits.Count && edits[cut].Offset < oldEnd)
                {
                    var edit = edits[cut++];
                    if (edit.Offset < editEnd || (long)edit.Offset + edit.Before > oldEnd)
                        throw new InvalidDataException("Overlapping stock scene projection extents");
                    editEnd = edit.Offset + edit.Before;
                    saved += edit.Saved;
                }
                if (saved != 0)
                {
                    WriteInt(header, entry + 12, bytes - saved);
                    removed += saved;
                }
            }
            if (cut != edits.Count) throw new InvalidDataException("A stock scene edit has no serialized owner");
            int length = SourceBytes - removed;
            for (int i = 0; i < sizeof(int); ++i)
                header[4 + i] = (byte)(length >> ((3 - i) * 8));
            return length;
        }

        private static string Digest(Stream input)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        }

        private static int ReadBigEndian(byte[] source, int start)
        {
            return (source[start] << 24) | (source[start + 1] << 16) | (source[start + 2] << 8) | source[start + 3];
        }

        private static void WriteInt(byte[] target, int offset, int value)
        {
            for (int i = 0; i < sizeof(int); ++i)
                target[offset + i] = (byte)(value >> (i * 8));
        }

        private static void CopyBytes(Stream input, Stream output, long count, byte[] buffer)
        {
            if (count < 0) throw new InvalidDataException("Unexpected stock scene offset");
            while (count != 0)
            {
                int request = (int)Math.Min(count, buffer.Length);
                int actual = input.Read(buffer, 0, request);
                if (actual == 0) throw new EndOfStreamException();
                output.Write(buffer, 0, actual);
                count -= actual;
            }
        }

        private static void ReadFully(Stream input, byte[] destination, int size)
        {
            int count = 0;
            while (count != size)
            {
                int read = input.Read(destination, count, size - count);
                if (read == 0) throw new EndOfStreamException();
                count += read;
            }
        }
    }
}
