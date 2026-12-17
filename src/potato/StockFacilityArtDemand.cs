using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Koe.Potato
{
    internal sealed unsafe class StockFacilityArtDemand : IDisposable
    {
        private const int Width = 2048, Height = 1280;
        private const int OriginalBytes = Width * Height * 3, PlaceholderBytes = Width * Height / 2;
        private const string Archive = "sharedassets5.assets";
        private const string Alias = "koe_epic_facilityart.resS";
        private const string StockHash = "AEAA8BAE6C336DE5E761FA6FE4128C336EB63AECA4C3E9E13596E4DABDB50DD4";
        private const string ProjectedHash = "0FDE2CAE20CD070C72C2788A15CFBFB7DE2D219696A8ECDA82422BED163944E7";
        private static readonly Entry[] Entries = {
            new Entry("AC_lev2", 92784, 20, 92, 75136, "AEB528EE8FB07353D3E53255B4D31F2255326795C97C86A36DA386D57BEDA99A"),
            new Entry("AstroComplex_fullscale", 94560, 36, 108, 9022364, "D463EE55E54364C4D181E108BFED28813272C358596255988F3F0CC2CD052D8B"),
            new Entry("AC_lev1", 236384, 20, 92, 20766748, "6E964B75076F19689340BEC48F01A202A383F8EFCF575A63EF0EB11CE53F9CA5")
        };
        private static readonly Entry StartupArtwork = new Entry("AstroComplex", 0, 0, 0, 391819464,
            "672887FA1834FAE0E50C8078C4A70E32ACE5FD653D76DD2D9905D2A46B210486");

        private static StockFacilityArtDemand current;
        private static readonly byte[] BlackPixel = new byte[3];
        private readonly Harmony harmony = new Harmony("koe.potato.facility-art");
        private readonly MemoryMappedFile art;
        private readonly MemoryMappedFile startupArt;
        private readonly HashSet<Texture2D> resident = new HashSet<Texture2D>();
        private readonly HashSet<Texture2D> parked = new HashSet<Texture2D>();
        private readonly Dictionary<string, Entry> byName = Entries.ToDictionary(item => item.Name, StringComparer.Ordinal);

        private readonly struct Entry
        {
            internal readonly string Name, Hash;
            internal readonly int Offset, Dimensions, Stream, Payload;

            internal Entry(string name, int offset, int dimensions, int stream, int payload, string hash)
            {
                Name = name;
                Offset = offset;
                Dimensions = dimensions;
                Stream = stream;
                Payload = payload;
                Hash = hash;
            }
        }

        internal StockFacilityArtDemand(string data, string cache, Func<string, string, bool> redirect,
                                        bool hasStartupPlaceholder)
        {
            if (current != null || !SystemInfo.SupportsTextureFormat(TextureFormat.DXT1))
                throw new NotSupportedException("Facility art requires an available BC1 texture format");

            string source = Path.Combine(data, Archive);
            string projection = Path.Combine(cache, "epic-facility-" + Archive);
            string placeholder = Path.Combine(cache, Alias);
            Prepare(source, projection, placeholder);
            art = MemoryMappedFile.CreateFromFile(source + ".resS", FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            try
            {
                using (var sha = SHA256.Create())
                {
                    foreach (var entry in Entries)
                        Verify(sha, art, entry);
                    if (hasStartupPlaceholder)
                    {
                        startupArt = MemoryMappedFile.CreateFromFile(Path.Combine(data, "sharedassets0.assets.resS"),
                            FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
                        Verify(sha, startupArt, StartupArtwork);
                        byName.Add(StartupArtwork.Name, StartupArtwork);
                    }
                }
                harmony.Patch(AccessTools.PropertyGetter(typeof(Image), nameof(Image.mainTexture)),
                    postfix: new HarmonyMethod(typeof(StockFacilityArtDemand), nameof(UseArt)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Image), "OnPopulateMesh", new[] { typeof(VertexHelper) }),
                    prefix: new HarmonyMethod(typeof(StockFacilityArtDemand), nameof(BeforeMesh)));
                if (!redirect(Path.Combine(data, Alias), placeholder) || !redirect(source, projection))
                    throw new InvalidOperationException("Facility art routing unavailable");
                current = this;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static void Prepare(string source, string projection, string placeholder)
        {
            using (var sha = SHA256.Create())
            using (var file = File.OpenRead(source))
            {
                if (Digest(sha, file) != StockHash) throw new InvalidDataException("Unreviewed stock facility archive");
                if (!File.Exists(projection) || FileDigest(sha, projection) != ProjectedHash)
                {
                    string pending = projection + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.Copy(source, pending);
                        using (var writer = new BinaryWriter(File.Open(pending, FileMode.Open, FileAccess.Write)))
                        {
                            byte[] alias = Encoding.ASCII.GetBytes(Alias);
                            foreach (var entry in Entries)
                            {
                                writer.Seek(entry.Offset + entry.Dimensions + 8, SeekOrigin.Begin);
                                writer.Write(PlaceholderBytes);
                                writer.Write((int)TextureFormat.DXT1);
                                writer.Seek(entry.Offset + entry.Dimensions + 20, SeekOrigin.Begin);
                                writer.Write(true);
                                writer.Seek(entry.Offset + entry.Stream, SeekOrigin.Begin);
                                writer.Write(0);
                                writer.Write(PlaceholderBytes);
                                writer.Write(alias.Length);
                                writer.Write(alias);
                            }
                        }
                        if (FileDigest(sha, pending) != ProjectedHash)
                            throw new InvalidDataException("Unexpected facility texture projection");
                        if (File.Exists(projection)) File.Replace(pending, projection, null);
                        else File.Move(pending, projection);
                    }
                    finally { if (File.Exists(pending)) File.Delete(pending); }
                }
                using (var fileBlank = new FileStream(placeholder, FileMode.Create, FileAccess.Write, FileShare.None))
                    fileBlank.SetLength(PlaceholderBytes);
            }
        }

        private static string FileDigest(HashAlgorithm hash, string path)
        {
            using (var stream = File.OpenRead(path)) return Digest(hash, stream);
        }

        private static string Digest(HashAlgorithm hash, Stream bytes) =>
            BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");

        private static void Verify(HashAlgorithm hash, MemoryMappedFile bank, Entry entry)
        {
            using (var view = bank.CreateViewStream(entry.Payload, OriginalBytes, MemoryMappedFileAccess.Read))
                if (Digest(hash, view) != entry.Hash) throw new InvalidDataException(entry.Name);
        }

        private static void UseArt(Image __instance, Texture __result)
        {
            var bank = current;
            if (bank == null || !__instance.isActiveAndEnabled || !(__result is Texture2D texture) ||
                texture == null || !texture.isReadable)
                return;
            bool startupStub = texture.format == TextureFormat.DXT1 && texture.width == Width && texture.height == Height;
            if ((!startupStub && !bank.parked.Contains(texture)) || !bank.byName.TryGetValue(texture.name, out var entry))
                return;
            bank.Restore(texture, entry);
            bank.parked.Remove(texture);
            bank.resident.Add(texture);
        }

        private static void BeforeMesh(Image __instance) => UseArt(__instance, __instance.overrideSprite?.texture);

        internal IEnumerator RetireUnused()
        {
            var interval = new WaitForSecondsRealtime(3);
            while (current == this)
            {
                yield return interval;
                resident.RemoveWhere(texture => texture == null);
                parked.RemoveWhere(texture => texture == null);
                if (resident.Count == 0) continue;
                var visible = new HashSet<Texture2D>();
                foreach (var image in UnityEngine.Object.FindObjectsOfType<Image>())
                {
                    var sprite = image.overrideSprite;
                    if (image.isActiveAndEnabled && sprite != null && resident.Contains(sprite.texture))
                        visible.Add(sprite.texture);
                }
                foreach (var texture in resident.Where(texture => !visible.Contains(texture)).ToArray())
                {
                    resident.Remove(texture);
                    if (!texture.Resize(1, 1, TextureFormat.RGB24, false)) continue;
                    texture.LoadRawTextureData(BlackPixel);
                    texture.Apply(false, false);
                    parked.Add(texture);
                }
            }
        }

        private void Restore(Texture2D texture, Entry entry)
        {
            var bank = entry.Name == StartupArtwork.Name ? startupArt : art;
            using (var view = bank.CreateViewAccessor(entry.Payload, OriginalBytes, MemoryMappedFileAccess.Read))
            {
                byte* bytes = null;
                view.SafeMemoryMappedViewHandle.AcquirePointer(ref bytes);
                try
                {
                    if (!texture.Resize(Width, Height, TextureFormat.RGB24, false))
                        throw new InvalidOperationException("Unable to resize facility texture " + texture.name);
                    texture.LoadRawTextureData((IntPtr)(bytes + view.PointerOffset), OriginalBytes);
                    texture.Apply(false, false);
                }
                finally { view.SafeMemoryMappedViewHandle.ReleasePointer(); }
            }
        }

        public void Dispose()
        {
            if (current == this) current = null;
            harmony.UnpatchAll(harmony.Id);
            startupArt?.Dispose();
            art?.Dispose();
            resident.Clear();
            parked.Clear();
        }
    }
}
