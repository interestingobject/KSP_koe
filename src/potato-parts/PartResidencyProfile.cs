using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace KoePartResidency
{
    [Serializable]
    internal sealed class PartResidencyProfile
    {
        static readonly HashSet<string> FileTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mu", ".dae", ".dds", ".png", ".tga", ".jpg", ".jpeg", ".mbm", ".cfg", ".dll",
            ".restockblacklist", ".restockwhitelist", ".truecolor"
        };

        public int schema;
        public string[] identity;
        public string[] part_ids;
        public string[] part_signatures;
        public string[] part_groups;
        public string[] category_assets;
        public string[] asset_claims;
        public string[] model_urls;
        public string[] dds_urls;
        public string[] texture_urls;
        public string[] prefetch;

        internal static PartResidencyProfile Load(string path, string gameData)
        {
            var profile = JsonUtility.FromJson<PartResidencyProfile>(File.ReadAllText(path));
            if (profile == null || profile.schema != 4 || profile.identity == null ||
                profile.part_ids == null || profile.part_ids.Length == 0 || profile.part_signatures == null ||
                profile.part_signatures.Length != profile.part_ids.Length)
                throw new InvalidDataException("Unsupported part residency index, schema=" + profile?.schema +
                                               " files=" + profile?.identity?.Length +
                                               " parts=" + profile?.part_ids?.Length);
            profile.model_urls = profile.model_urls ?? Array.Empty<string>();
            profile.dds_urls = profile.dds_urls ?? Array.Empty<string>();
            profile.texture_urls = profile.texture_urls ?? Array.Empty<string>();
            profile.prefetch = profile.prefetch ?? Array.Empty<string>();
            profile.part_groups = profile.part_groups ?? Array.Empty<string>();
            profile.category_assets = profile.category_assets ?? Array.Empty<string>();
            profile.asset_claims = profile.asset_claims ?? Array.Empty<string>();
            profile.ValidateIdentity(gameData);
            profile.identity = null;
            return profile;
        }

        void ValidateIdentity(string gameData)
        {
            foreach (var file in Directory.EnumerateFiles(gameData))
                if (FileTypes.Contains(Path.GetExtension(file)))
                    throw new InvalidDataException("A modified part catalog is installed: " + Path.GetFileName(file));
            foreach (var directory in Directory.EnumerateDirectories(gameData))
            {
                string name = Path.GetFileName(directory);
                if (!string.Equals(name, "Squad", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(name, "KerbalOverEngineering", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(name, "000_Harmony", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("A modified part catalog is installed: " + name);
            }

            var expected = new Dictionary<string, Tuple<long, string>>(identity.Length, StringComparer.Ordinal);
            foreach (var entry in identity)
            {
                var fields = entry.Split(new[] { '|' }, 3);
                if (fields.Length != 3 || !long.TryParse(fields[0], out long length) || fields[1].Length != 64)
                    throw new InvalidDataException("Malformed part residency file identity");
                expected.Add(fields[2], Tuple.Create(length, fields[1]));
            }

            var buffer = new byte[64 * 1024];
            using (var sha = SHA256.Create())
            foreach (var file in StockFiles(gameData))
            {
                string relative = file.Key;
                if (!expected.TryGetValue(relative, out var entry))
                    throw new InvalidDataException("File absent from part residency index: " + relative);
                var info = file.Value;
                if (info.Length != entry.Item1)
                    throw new InvalidDataException("File since changed: " + relative);
                using (var input = new FileStream(info.FullName, FileMode.Open, FileAccess.Read,
                                                 FileShare.Read, 1, FileOptions.SequentialScan))
                {
                    sha.Initialize();
                    int count;
                    while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                        sha.TransformBlock(buffer, 0, count, null, 0);
                    sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    if (!string.Equals(BitConverter.ToString(sha.Hash).Replace("-", ""),
                                       entry.Item2, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("File since changed: " + relative);
                }
                expected.Remove(relative);
            }
            if (expected.Count != 0)
                throw new InvalidDataException("Indexed GameData files are missing: " + expected.Count);
        }

        static IEnumerable<KeyValuePair<string, FileInfo>> StockFiles(string gameData)
        {
            string root = Path.GetFullPath(gameData).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "Squad"), "*", SearchOption.AllDirectories))
            {
                string extension = Path.GetExtension(file);
                if (!FileTypes.Contains(extension))
                    continue;
                string relative = file.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/');
                // PluginData cfg files are plugin state, outside the stock config database.
                if (string.Equals(extension, ".cfg", StringComparison.OrdinalIgnoreCase) &&
                    relative.IndexOf("/PluginData/", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                yield return new KeyValuePair<string, FileInfo>(relative, new FileInfo(file));
            }
        }
    }
}
