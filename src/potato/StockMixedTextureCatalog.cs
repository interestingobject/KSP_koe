using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace Koe.Potato
{
    internal sealed class StockMixedTextureCatalog
    {
        internal sealed class Patch
        {
            internal int Offset;
            internal byte[] Before, After;
        }

        private sealed class Archive
        {
            internal int Length;
            internal string Hash;
            internal readonly List<Patch> Patches = new List<Patch>();
        }

        private readonly Dictionary<string, Archive> archives = new Dictionary<string, Archive>(StringComparer.Ordinal);
        private readonly HashSet<string> projected = new HashSet<string>(StringComparer.Ordinal);
        private static StockMixedTextureCatalog active;
        private readonly string revision;
        internal IEnumerable<string> Names => archives.Keys;

        internal StockMixedTextureCatalog(string path)
        {
            revision = Digest(path).Substring(0, 12);
            Archive current = null;
            foreach (string line in File.ReadLines(path))
            {
                var row = line.Split('	');
                if (row.Length != 4) throw new InvalidDataException("Invalid stock texture edit");
                if (row[0] == "archive" && Path.GetFileName(row[1]) == row[1] && row[1].EndsWith(".assets", StringComparison.Ordinal))
                {
                    current = new Archive { Length = Number(row[2]), Hash = row[3] };
                    archives.Add(row[1], current);
                    continue;
                }
                if (current == null || row[0] != "patch") throw new InvalidDataException("Invalid stock texture archive");
                var patch = new Patch { Offset = Number(row[1]), Before = Hex(row[2]), After = Hex(row[3]) };
                int previous = current.Patches.Count - 1;
                int end = previous < 0 ? 0 : current.Patches[previous].Offset + current.Patches[previous].Before.Length;
                if (patch.Offset < end || patch.Offset > current.Length - patch.Before.Length ||
                    patch.Before.Length != patch.After.Length || patch.Before.Length == 0)
                    throw new InvalidDataException("Overlapping stock texture edits");
                current.Patches.Add(patch);
                int nameLength = BitConverter.ToInt32(patch.After, 0);
                int dimensions = ((nameLength + 3) & ~3) + 12;
                if (nameLength <= 0 || dimensions > patch.After.Length - 8)
                    throw new InvalidDataException("Invalid stock texture identity");
                projected.Add(Encoding.UTF8.GetString(patch.After, 4, nameLength));
            }
            if (!archives.ContainsKey("sharedassets9.assets")) throw new InvalidDataException("Missing stock scene edits");
        }

        internal void ProtectProjectedTextures(Harmony harmony)
        {
            var state = AccessTools.TypeByName("StockScaledTextureResidency+Retired");
            if (state == null) return;
            projected.Add("swirlsMap");
            var retire = AccessTools.DeclaredMethod(state, "CanRetire");
            if (retire == null) throw new MissingMethodException(state.FullName, "CanRetire");
            harmony.Patch(retire, postfix: new HarmonyMethod(typeof(StockMixedTextureCatalog), nameof(CheckRetirement)));
            active = this;
            Debug.Log("[KOE Potato Mode] Protected projected scenery texture identities=" + projected.Count);
        }

        private static void CheckRetirement(Texture ___Original, ref bool __result)
        {
            if (__result && ___Original != null && active != null &&
                active.projected.Contains(___Original.name))
                __result = false;
        }

        internal IReadOnlyList<Patch> SceneEdits(string original)
        {
            var scene = archives["sharedassets9.assets"];
            ValidateOriginal(original, scene);
            return scene.Patches;
        }

        internal string Prepare(string original, string source, string cache)
        {
            string leaf = Path.GetFileName(original);
            if (!archives.TryGetValue(leaf, out var archive)) return source;
            ValidateOriginal(original, archive);
            string digest = string.Equals(original, source, StringComparison.OrdinalIgnoreCase)
                ? archive.Hash : Digest(source);
            string target = Path.Combine(cache, "mixed-" + revision + "-" + digest.Substring(0, 12) + "-" + leaf);
            if (Matches(target, archive)) return target;
            string staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(source, staged);
                using (var output = new FileStream(staged, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    if (output.Length != archive.Length) throw new InvalidDataException("Unexpected stock archive length");
                    foreach (Patch patch in archive.Patches)
                    {
                        output.Position = patch.Offset;
                        if (!ReadMatches(output, patch.Before))
                            throw new InvalidDataException("Unexpected stock texture metadata in " + leaf);
                        output.Position = patch.Offset;
                        output.Write(patch.After, 0, patch.After.Length);
                    }
                }
                if (File.Exists(target)) File.Replace(staged, target, null);
                else File.Move(staged, target);
                return target;
            }
            finally
            {
                if (File.Exists(staged)) File.Delete(staged);
            }
        }

        private static bool Matches(string file, Archive archive)
        {
            if (!File.Exists(file)) return false;
            using (var stream = File.OpenRead(file))
            {
                if (stream.Length != archive.Length) return false;
                foreach (Patch patch in archive.Patches)
                {
                    stream.Position = patch.Offset;
                    if (!ReadMatches(stream, patch.After)) return false;
                }
                return true;
            }
        }

        private static void ValidateOriginal(string path, Archive archive)
        {
            if (new FileInfo(path).Length != archive.Length || Digest(path) != archive.Hash)
                throw new InvalidDataException("Unreviewed stock texture archive " + Path.GetFileName(path));
        }

        private static bool ReadMatches(Stream stream, byte[] bytes)
        {
            foreach (byte value in bytes)
                if (stream.ReadByte() != value) return false;
            return true;
        }

        private static int Number(string value) => int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);

        private static byte[] Hex(string value)
        {
            if ((value.Length & 1) != 0) throw new InvalidDataException("Invalid stock texture bytes");
            var bytes = new byte[value.Length / 2];
            for (int i = 0; i < bytes.Length; ++i)
                bytes[i] = byte.Parse(value.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return bytes;
        }

        private static string Digest(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }
    }
}
