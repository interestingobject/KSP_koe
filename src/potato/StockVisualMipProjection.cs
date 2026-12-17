using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace Koe.Potato
{
    internal sealed class StockVisualMipProjection
    {
        private readonly Catalog catalog;

#pragma warning disable 0649 // Unity populates these fields from the shipped catalog.
        [Serializable]
        private sealed class Catalog { public Archive[] archives; }

        [Serializable]
        private sealed class Archive
        {
            public string role, originalHash, projectedHash;
            public int length;
            public Patch[] patches;
        }

        [Serializable]
        private sealed class Patch
        {
            public int offset;
            public string before, after;
        }
#pragma warning restore 0649

        internal StockVisualMipProjection(string path)
        {
            catalog = JsonUtility.FromJson<Catalog>(File.ReadAllText(path));
            if (catalog?.archives == null) throw new InvalidDataException("Missing reviewed stock visual mip catalog.");
        }

        internal string Prepare(string role, string source, string cache)
        {
            var archive = Array.Find(catalog.archives, entry => entry.role == role);
            if (archive?.patches == null || archive.projectedHash?.Length != 64)
                throw new InvalidDataException("Unsupported stock visual archive: " + role);
            string projection = Path.Combine(cache, "stock-lower-mips-" + role + "-" + archive.projectedHash.Substring(0, 12) + ".assets");
            if (Matches(projection, archive.length, archive.projectedHash)) return projection;
            if (!Matches(source, archive.length, archive.originalHash))
                throw new InvalidDataException("Unreviewed source for lower stock visual mips: " + role);

            string temporary = projection + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var input = File.OpenRead(source))
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[128 * 1024];
                    foreach (var patch in archive.patches)
                    {
                        byte[] before = Bytes(patch.before), after = Bytes(patch.after);
                        if (before.Length != after.Length || before.Length > buffer.Length ||
                            patch.offset < input.Position || patch.offset > archive.length - before.Length)
                            throw new InvalidDataException("Invalid lower mip edit: " + role);
                        Copy(input, output, buffer, patch.offset - input.Position);
                        Read(input, buffer, before.Length);
                        for (int i = 0; i < before.Length; ++i)
                            if (buffer[i] != before[i])
                                throw new InvalidDataException("Unexpected texture metadata at " + patch.offset);
                        output.Write(after, 0, after.Length);
                    }
                    Copy(input, output, buffer, archive.length - input.Position);
                }
                if (!Matches(temporary, archive.length, archive.projectedHash))
                    throw new InvalidDataException("Unexpected lower mip archive: " + role);
                if (File.Exists(projection)) File.Replace(temporary, projection, null);
                else File.Move(temporary, projection);
                Debug.Log("[KOE Potato Mode] Prepared stock lower mip archive " + role + " textures=" + archive.patches.Length);
                return projection;
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private static bool Matches(string path, int length, string digest)
        {
            if (!File.Exists(path) || new FileInfo(path).Length != length) return false;
            using (var input = File.OpenRead(path))
            using (var hash = SHA256.Create())
                return string.Equals(BitConverter.ToString(hash.ComputeHash(input)).Replace("-", ""),
                                     digest, StringComparison.OrdinalIgnoreCase);
        }

        private static byte[] Bytes(string hex)
        {
            if (string.IsNullOrEmpty(hex) || (hex.Length & 1) != 0)
                throw new InvalidDataException("Invalid stock texture metadata encoding.");
            var result = new byte[hex.Length / 2];
            for (int i = 0; i < result.Length; ++i)
                result[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return result;
        }

        private static void Copy(Stream input, Stream output, byte[] buffer, long count)
        {
            while (count != 0)
            {
                int block = (int)Math.Min(count, buffer.Length);
                Read(input, buffer, block);
                output.Write(buffer, 0, block);
                count -= block;
            }
        }

        private static void Read(Stream input, byte[] buffer, int count)
        {
            for (int offset = 0; offset < count;)
            {
                int read = input.Read(buffer, offset, count - offset);
                if (read == 0) throw new EndOfStreamException();
                offset += read;
            }
        }
    }
}
