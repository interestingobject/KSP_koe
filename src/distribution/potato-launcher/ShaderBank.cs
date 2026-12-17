using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;

namespace Koe.PotatoLauncher
{
    internal static class ShaderBank
    {
        private const int MaxBlockBytes = 64 * 1024 * 1024;
        private const int MaxBankBytes = 128 * 1024 * 1024;

        internal static void Prepare(string stockData, string recipe, string destination)
        {
            using (var rows = File.ReadLines(recipe).GetEnumerator())
            {
                if (!rows.MoveNext()) throw new InvalidDataException("Missing shader bank header");
                var header = rows.Current.Split('\t');
                if (header.Length != 2) throw new InvalidDataException("Invalid shader bank header");
                int size = ParseInt(header[0], MaxBankBytes);
                string hash = header[1];
                if (Matches(destination, hash)) return;

                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                    {
                        output.SetLength(size);
                        while (rows.MoveNext())
                        {
                            var source = rows.Current.Split('\t');
                            if (source.Length != 3 || source[0] != Path.GetFileName(source[0]))
                                throw new InvalidDataException("Invalid shader archive");
                            var archive = Path.Combine(stockData, source[0]);
                            using (var input = File.OpenRead(archive))
                            {
                                if (Digest(input) != source[1])
                                    throw new InvalidDataException("Stock shader archive differs: " + source[0]);
                                int blocks = ParseInt(source[2], 10000);
                                for (int i = 0; i < blocks; ++i)
                                {
                                    if (!rows.MoveNext()) throw new InvalidDataException("Missing shader block");
                                    WriteBlock(input, output, size, rows.Current);
                                }
                            }
                        }
                    }
                    if (!Matches(temporary, hash)) throw new InvalidDataException("Shader bank checksum differs");
                    if (File.Exists(destination)) File.Replace(temporary, destination, null);
                    else File.Move(temporary, destination);
                }
                finally
                {
                    File.Delete(temporary);
                }
            }
        }

        private static void WriteBlock(Stream source, Stream output, int size, string row)
        {
            var fields = row.Split('\t');
            if (fields.Length != 4) throw new InvalidDataException("Invalid shader block");
            int offset = ParseInt(fields[0], int.MaxValue);
            int compressedLength = ParseInt(fields[1], MaxBlockBytes);
            int decodedLength = ParseInt(fields[2], MaxBlockBytes);
            if ((long)offset + compressedLength > source.Length)
                throw new InvalidDataException("Stock shader block extends past end of archive");
            var compressed = new byte[compressedLength];
            source.Position = offset;
            int read;
            for (int next = 0; next < compressed.Length; next += read)
            {
                read = source.Read(compressed, next, compressed.Length - next);
                if (read == 0) throw new EndOfStreamException();
            }
            var decoded = Decode(compressed, decodedLength);
            foreach (string record in fields[3].Split(';'))
            {
                var info = record.Split(',');
                if (info.Length != 3) throw new InvalidDataException("Invalid shader record");
                int start = ParseInt(info[0], decoded.Length);
                int length = ParseInt(info[1], decoded.Length - start);
                int target = ParseInt(info[2], size - length);
                output.Position = target;
                output.Write(decoded, start, length);
            }
        }

        private static byte[] Decode(byte[] source, int length)
        {
            var output = new byte[length];
            int read = 0;
            int write = 0;
            while (read < source.Length)
            {
                int token = source[read++];
                int literal = Length(source, ref read, token >> 4);
                if (literal > source.Length - read || literal > output.Length - write)
                    throw new InvalidDataException("Invalid LZ4 literals");
                Buffer.BlockCopy(source, read, output, write, literal);
                read += literal;
                write += literal;
                if (read == source.Length) break;
                if (source.Length - read < 2) throw new InvalidDataException("Invalid LZ4 offset");
                int offset = source[read] | (source[read + 1] << 8);
                read += 2;
                int match = checked(Length(source, ref read, token & 15) + 4);
                if (offset == 0 || offset > write || match > output.Length - write)
                    throw new InvalidDataException("Invalid LZ4 match");
                for (int i = 0; i < match; ++i)
                {
                    output[write] = output[write - offset];
                    ++write;
                }
            }
            if (write != output.Length) throw new InvalidDataException("Invalid decoded LZ4 length");
            return output;
        }

        private static int Length(byte[] source, ref int index, int nibble)
        {
            if (nibble != 15) return nibble;
            int length = nibble;
            int add;
            do
            {
                if (index >= source.Length) throw new InvalidDataException("Invalid LZ4 length");
                add = source[index++];
                length = checked(length + add);
            } while (add == 255);
            return length;
        }

        private static int ParseInt(string value, int maximum)
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int result) ||
                result > maximum)
                throw new InvalidDataException("Invalid shader recipe size");
            return result;
        }

        private static bool Matches(string path, string expected)
        {
            if (!File.Exists(path)) return false;
            using (var stream = File.OpenRead(path)) return Digest(stream) == expected;
        }

        private static string Digest(Stream stream)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
    }
}
