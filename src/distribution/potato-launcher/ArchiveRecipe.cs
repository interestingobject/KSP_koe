using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Koe.PotatoLauncher
{
    internal static class ArchiveRecipe
    {
        private const int Copy = 1;
        private const int Delta = 2;
        private const int Zero = 3;
        private const int PackVertices = 4;
        private const int MaxSegment = 64 * 1024 * 1024;
        private static readonly int[] ChannelSize = { 4, 2, 0, 1, 0, 2 };

        internal static void Prepare(string sourcePath, string recipePath, string target)
        {
            using (var recipeFile = File.OpenRead(recipePath))
            using (var gzip = new GZipStream(recipeFile, CompressionMode.Decompress))
            using (var recipe = new BinaryReader(gzip))
            {
                if (recipe.ReadUInt32() != 0x3141504b)
                    throw new InvalidDataException("Unknown Potato archive recipe");
                var sourceHash = ReadBytes(recipe, 32);
                var targetHash = ReadBytes(recipe, 32);
                long finalLength = recipe.ReadInt64();
                if (finalLength < 0 || finalLength > int.MaxValue)
                    throw new InvalidDataException("Invalid Potato archive size");
                if (File.Exists(target))
                {
                    using (var existing = File.OpenRead(target))
                        if (existing.Length == finalLength && Matches(existing, targetHash)) return;
                }

                using (var source = File.OpenRead(sourcePath))
                {
                    if (!Matches(source, sourceHash))
                        throw new InvalidDataException("Stock asset archive differs: " + sourcePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        using (Stream output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite))
                        {
                            CopyArchive(source, recipe, output, finalLength);
                            output.Position = 0;
                            if (!Matches(output, targetHash))
                                throw new InvalidDataException("Generated asset archive checksum differs: " + target);
                        }
                        if (File.Exists(target)) File.Replace(temporary, target, null);
                        else File.Move(temporary, target);
                    }
                    finally
                    {
                        File.Delete(temporary);
                    }
                }
            }
        }

        private static void CopyArchive(Stream source, BinaryReader recipe, Stream output, long finalLength)
        {
            var buffer = new byte[128 * 1024];
            var delta = new byte[buffer.Length];
            while (output.Position < finalLength)
            {
                byte operation = recipe.ReadByte();
                int length = recipe.ReadInt32();
                if (length <= 0 || length > finalLength - output.Position)
                    throw new InvalidDataException("Invalid archive recipe segment");
                switch (operation)
                {
                    case Copy:
                        Seek(source, recipe.ReadInt64(), length);
                        Transfer(source, output, buffer, length);
                        break;
                    case Delta:
                        ApplyDelta(source, recipe, output, buffer, delta, length);
                        break;
                    case Zero:
                        output.SetLength(output.Position + length);
                        output.Position += length;
                        break;
                    case PackVertices:
                        WriteVertices(source, recipe, output, length);
                        break;
                    default:
                        throw new InvalidDataException("Unknown archive recipe instruction");
                }
            }
            if (recipe.BaseStream.ReadByte() != -1) throw new InvalidDataException("Unexpected archive recipe data");
        }

        private static void ApplyDelta(Stream source, BinaryReader recipe, Stream destination, byte[] buffer,
            byte[] delta, int remaining)
        {
            long start = recipe.ReadInt64();
            if (start < 0 || start >= source.Length)
                throw new InvalidDataException("Invalid stock delta offset");
            source.Position = start;
            while (remaining > 0)
            {
                if (source.Position == source.Length) source.Position = 0;
                int count = (int)Math.Min(Math.Min(remaining, buffer.Length), source.Length - source.Position);
                Read(source, buffer, count);
                Read(recipe.BaseStream, delta, count);
                for (int i = 0; i < count; ++i) delta[i] ^= buffer[i];
                destination.Write(delta, 0, count);
                remaining -= count;
            }
        }

        private static void WriteVertices(Stream source, BinaryReader recipe, Stream output, int length)
        {
            long start = recipe.ReadInt64();
            int vertices = recipe.ReadInt32();
            int inputStride = recipe.ReadByte();
            int outputStride = recipe.ReadByte();
            int count = recipe.ReadByte();
            if (vertices <= 0 || inputStride == 0 || outputStride == 0 || count > 12 ||
                (long)vertices * outputStride != length || (long)vertices * inputStride > MaxSegment)
                throw new InvalidDataException("Invalid vertex recipe");
            var channels = new byte[count][];
            for (int i = 0; i < count; ++i)
            {
                var field = ReadBytes(recipe, 6);
                if (field[2] == 0 || field[2] > 4 || field[3] < field[2] || field[3] > 4 ||
                    field[4] > 1 || field[5] >= ChannelSize.Length || ChannelSize[field[5]] == 0 ||
                    field[0] + field[2] * ChannelSize[field[4]] > inputStride ||
                    field[1] + field[3] * ChannelSize[field[5]] > outputStride ||
                    (field[4] != 0 && field[4] != field[5]))
                    throw new InvalidDataException("Invalid vertex channel");
                channels[i] = field;
            }
            var originals = new byte[vertices * inputStride];
            Seek(source, start, originals.Length);
            Read(source, originals, originals.Length);
            var packed = new byte[length];
            for (int i = 0; i < vertices; ++i)
            {
                foreach (var channel in channels)
                {
                    int from = i * inputStride + channel[0];
                    int to = i * outputStride + channel[1];
                    int components = channel[2];
                    if (channel[4] == channel[5])
                    {
                        Buffer.BlockCopy(originals, from, packed, to, components * ChannelSize[channel[4]]);
                        continue;
                    }
                    int step = ChannelSize[channel[5]];
                    for (int component = 0; component < components; ++component)
                    {
                        float value = BitConverter.ToSingle(originals, from + 4 * component);
                        int converted;
                        switch (channel[5])
                        {
                            case 1:
                                converted = FloatToExactHalf(BitConverter.ToUInt32(originals, from + 4 * component));
                                break;
                            case 3:
                                converted = (int)Math.Round(value * 127f);
                                break;
                            default:
                                converted = (int)Math.Round(value * 32767f);
                                break;
                        }
                        packed[to] = unchecked((byte)converted);
                        if (step == 2) packed[to + 1] = unchecked((byte)(converted >> 8));
                        to += step;
                    }
                }
            }
            output.Write(packed, 0, packed.Length);
        }

        private static int FloatToExactHalf(uint bits)
        {
            int sign = (int)((bits >> 16) & 0x8000);
            uint magnitude = bits & 0x7fffffffu;
            if (magnitude == 0) return sign;
            int exponent = (int)(magnitude >> 23) - 112;
            uint fraction = magnitude & 0x7fffffu;
            if (exponent >= 1 && exponent <= 30 && (fraction & 8191) == 0)
                return sign | (exponent << 10) | (int)(fraction >> 13);
            if (exponent > 0 || exponent < -9) throw new InvalidDataException("Inexact half-float vertex channel");
            int shift = 14 - exponent;
            uint significand = fraction | 0x800000;
            if ((significand & ((1u << shift) - 1)) != 0)
                throw new InvalidDataException("Inexact subnormal half-float vertex channel");
            return sign | (int)(significand >> shift);
        }

        private static void Seek(Stream source, long position, int length)
        {
            if (position < 0 || position > source.Length - length)
                throw new InvalidDataException("Recipe reads beyond the verified stock archive");
            source.Position = position;
        }

        private static void Transfer(Stream source, Stream destination, byte[] buffer, int remaining)
        {
            while (remaining > 0)
            {
                int count = Math.Min(remaining, buffer.Length);
                Read(source, buffer, count);
                destination.Write(buffer, 0, count);
                remaining -= count;
            }
        }

        private static void Read(Stream source, byte[] buffer, int count)
        {
            int remaining = count;
            while (remaining > 0)
            {
                int read = source.Read(buffer, count - remaining, remaining);
                if (read == 0) throw new EndOfStreamException();
                remaining -= read;
            }
        }

        private static byte[] ReadBytes(BinaryReader recipe, int count)
        {
            var bytes = recipe.ReadBytes(count);
            if (bytes.Length != count) throw new EndOfStreamException();
            return bytes;
        }

        private static bool Matches(Stream source, byte[] expected)
        {
            using (var hash = SHA256.Create())
                return StructuralComparisons.StructuralEqualityComparer.Equals(hash.ComputeHash(source), expected);
        }
    }
}
