using System;
using System.IO;
using System.Security.Cryptography;

namespace Koe.Potato
{
    internal static class JoolSwirlProjection
    {
        internal const string Name = "koe_potato_jool_rgb8.resS";
        internal const int Width = 2048, Height = 1024, Size = Width * Height * 3;
        private const int SourceOffset = 137354344;
        private const int Factor = 4;
        private const string SourceSha256 = "3264D0B8737175104E28BFEAF23DFAEFDDC72B6613CB4EFF76AE7C2B1123342E";
        private const string OutputSha256 = "96559B870DE8444DC538A24028C8C4C4D2C6EBE483316F27035ACE6296FC224C";

        internal static void Prepare(string sourcePath, string destination)
        {
            bool cached = Matches(destination);
            byte[] result = cached ? null : new byte[Size];
            var rows = new byte[Width * Factor * 3 * Factor];
            using (var source = File.OpenRead(sourcePath))
            using (var sha = SHA256.Create())
            {
                source.Position = SourceOffset;
                for (int outRow = 0; outRow < Height; ++outRow)
                {
                    ReadFully(source, rows);
                    sha.TransformBlock(rows, 0, rows.Length, rows, 0);
                    if (!cached) ReduceRow(rows, result, outRow * Width * 3);
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                if (Hex(sha.Hash) != SourceSha256)
                    throw new InvalidDataException("Unreviewed Jool texture bytes");
            }
            if (cached) return;

            string staging = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(staging, result);
                if (!Matches(staging)) throw new InvalidDataException("Unexpected Jool texture projection");
                if (File.Exists(destination))
                    File.Replace(staging, destination, null);
                else
                    File.Move(staging, destination);
            }
            finally
            {
                if (File.Exists(staging)) File.Delete(staging);
            }
        }

        private static bool Matches(string path)
        {
            if (!File.Exists(path)) return false;
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return stream.Length == Size && Hex(sha.ComputeHash(stream)) == OutputSha256;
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

        private static void ReduceRow(byte[] source, byte[] result, int next)
        {
            const int stride = Width * Factor * 3;
            const int samples = Factor * Factor;
            for (int x = 0; x < stride; x += Factor * 3)
            {
                for (int c = 0; c < 3; ++c)
                {
                    int sum = 0;
                    for (int y = 0; y < Factor; ++y)
                    {
                        int index = y * stride + x + c;
                        for (int i = 0; i < Factor; ++i)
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
