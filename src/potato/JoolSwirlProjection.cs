using System;
using System.IO;
using System.Security.Cryptography;
using Soe.Menu;
using UnityEngine;

namespace Koe.Potato
{
    internal static class JoolSwirlProjection
    {
        internal const string Name = "koe_potato_jool_rgb8.resS";
        internal static bool HalfResolution => StartupOptions.ActivePotatoProfile == PotatoProfile.V512R2048;
        private static int Factor => HalfResolution ? 2 : 4;
        internal static int Width => 8192 / Factor;
        internal static int Height => 4096 / Factor;
        private static int RawSize => Width * Height * 3;
        internal static int Size => HalfResolution ? Width * Height / 2 : RawSize;
        internal static int Format => HalfResolution ? (int)TextureFormat.DXT1 : (int)TextureFormat.RGB24;
        private const int SourceOffset = 137354344;
        private const string SourceSha256 = "3264D0B8737175104E28BFEAF23DFAEFDDC72B6613CB4EFF76AE7C2B1123342E";
        private static string OutputSha256 => HalfResolution
            ? "E4BBF13AAF550A064277522DA9BE228FDE3EACFBA786A07621142B3A5641BC9C"
            : "96559B870DE8444DC538A24028C8C4C4D2C6EBE483316F27035ACE6296FC224C";

        internal static void Prepare(string sourcePath, string destination)
        {
            bool cached = Matches(destination);
            byte[] result = cached ? null : new byte[RawSize];
            int factor = Factor;
            var rows = new byte[Width * factor * 3 * factor];
            using (var source = File.OpenRead(sourcePath))
            using (var sha = SHA256.Create())
            {
                source.Position = SourceOffset;
                for (int outRow = 0; outRow < Height; ++outRow)
                {
                    ReadFully(source, rows);
                    sha.TransformBlock(rows, 0, rows.Length, rows, 0);
                    if (!cached) ReduceRow(rows, result, outRow * Width * 3, factor);
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                if (Hex(sha.Hash) != SourceSha256)
                    throw new InvalidDataException("Unreviewed Jool texture bytes");
            }
            if (cached) return;
            using (var sha = SHA256.Create())
                if (Hex(sha.ComputeHash(result)) != OutputSha256)
                    throw new InvalidDataException("Unexpected reduced Jool RGB data");
            if (HalfResolution) result = CompressColor(result);

            string staging = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(staging, result);
                if (result.Length != Size) throw new InvalidDataException("Unexpected Jool texture projection");
                if (File.Exists(destination))
                    File.Replace(staging, destination, null);
                else
                    File.Move(staging, destination);
                if (HalfResolution)
                    using (var sha = SHA256.Create())
                        File.WriteAllText(destination + ".sha256", Hex(sha.ComputeHash(result)));
            }
            finally
            {
                if (File.Exists(staging)) File.Delete(staging);
            }
        }

        private static bool Matches(string path)
        {
            if (!File.Exists(path)) return false;
            string expected = OutputSha256;
            if (HalfResolution)
            {
                if (!File.Exists(path + ".sha256")) return false;
                expected = File.ReadAllText(path + ".sha256").Trim();
            }
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return stream.Length == Size && Hex(sha.ComputeHash(stream)) == expected;
        }

        private static byte[] CompressColor(byte[] rgb)
        {
            if (!SystemInfo.SupportsTextureFormat(TextureFormat.DXT1))
                throw new NotSupportedException("BC1 unavailable for detailed Jool color map");
            var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false, false);
            try
            {
                texture.LoadRawTextureData(rgb);
                texture.Compress(true);
                if (texture.format != TextureFormat.DXT1)
                    throw new InvalidDataException("Jool color compression did not return BC1");
                return texture.GetRawTextureData();
            }
            finally { UnityEngine.Object.Destroy(texture); }
        }

        private static void ReadFully(Stream source, byte[] rows)
        {
            int position = 0;
            while (position < rows.Length)
            {
                int count = source.Read(rows, position, rows.Length - position);
                if (count == 0) throw new EndOfStreamException("Truncated stock Jool texture");
                position += count;
            }
        }

        private static void ReduceRow(byte[] source, byte[] result, int next, int factor)
        {
            const int stride = 8192 * 3;
            int samples = factor * factor;
            for (int x = 0; x < stride; x += factor * 3)
            {
                for (int c = 0; c < 3; ++c)
                {
                    int sum = 0;
                    for (int y = 0; y < factor; ++y)
                    {
                        int index = y * stride + x + c;
                        for (int i = 0; i < factor; ++i)
                            sum += source[index + i * 3];
                    }
                    result[next++] = (byte)((sum + samples / 2) / samples);
                }
            }
        }

        private static string Hex(byte[] value)
        {
            return BitConverter.ToString(value).Replace("-", "");
        }
    }
}
