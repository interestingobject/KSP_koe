using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace KoePartResidency
{
    internal sealed class StockTextureAdmission
    {
        static StockTextureAdmission current;
        const string ThumbnailPrefix = "Squad/Parts/@thumbs/";

        readonly HashSet<string> admitted;
        readonly bool deferThumbnails;
        readonly Dictionary<string, UrlDir.UrlFile> pending =
            new Dictionary<string, UrlDir.UrlFile>(StringComparer.Ordinal);
        readonly Dictionary<string, GameDatabase.TextureInfo> imported =
            new Dictionary<string, GameDatabase.TextureInfo>(StringComparer.Ordinal);
        readonly Dictionary<string, GameDatabase.TextureInfo> identicalDds;
        readonly HashSet<string> repeatedDdsNames;
        readonly Action<DatabaseLoader<GameDatabase.TextureInfo>, bool> setSuccessful;
        readonly Action<DatabaseLoader<GameDatabase.TextureInfo>, GameDatabase.TextureInfo> setObject;
        bool importing;

        internal StockTextureAdmission(Harmony harmony, IEnumerable<string> textureUrls, bool deferThumbnails)
        {
            if (current != null)
                throw new InvalidOperationException("Texture admission is already installed");
            admitted = new HashSet<string>(textureUrls, StringComparer.Ordinal);
            this.deferThumbnails = deferThumbnails;
            if (Environment.GetEnvironmentVariable("KOE_POTATO_EXACT_DDS") == "1")
            {
                identicalDds = new Dictionary<string, GameDatabase.TextureInfo>(StringComparer.Ordinal);
                repeatedDdsNames = new HashSet<string>(StringComparer.Ordinal);
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (string url in admitted)
                {
                    string name = DdsAdmissionName(url);
                    if (name != null && !names.Add(name)) repeatedDdsNames.Add(name);
                }
            }
            setSuccessful = StockLoaderHooks.Bind<GameDatabase.TextureInfo, bool>("set_successful");
            setObject = StockLoaderHooks.Bind<GameDatabase.TextureInfo, GameDatabase.TextureInfo>("set_obj");
            try
            {
                Patch(harmony, typeof(DatabaseLoaderTexture_DDS), "Load", nameof(BeforeImport),
                      typeof(UrlDir.UrlFile), typeof(FileInfo));
                Patch(harmony, typeof(DatabaseLoaderTexture_MBM), "Load", nameof(BeforeImport),
                      typeof(UrlDir.UrlFile), typeof(FileInfo));
                Patch(harmony, typeof(DatabaseLoaderTexture_TGA), "Load", nameof(BeforeImport),
                      typeof(UrlDir.UrlFile), typeof(FileInfo));
                Patch(harmony, typeof(DatabaseLoaderTexture_TRUECOLOR), "Load", nameof(BeforeImport),
                      typeof(UrlDir.UrlFile), typeof(FileInfo));
                if (deferThumbnails)
                    Patch(harmony, typeof(DatabaseLoaderTexture_PNG), "Load", nameof(BeforeImport),
                          typeof(UrlDir.UrlFile), typeof(FileInfo));
                var database = typeof(GameDatabase);
                Patch(harmony, database, "GetTexture", nameof(BeforeGet), typeof(string), typeof(bool));
                Patch(harmony, database, "GetTextureInfo", nameof(BeforeGet), typeof(string));
                Patch(harmony, database, "GetTextureIn", nameof(BeforeGetIn), typeof(string), typeof(string), typeof(bool));
                Patch(harmony, database, "GetTextureInfoIn", nameof(BeforeGetIn), typeof(string), typeof(string));
                Patch(harmony, database, "ExistsTexture", nameof(BeforeExists), typeof(string));
                Patch(harmony, database, "GetTextureFile", nameof(BeforeGetFile), typeof(string));
                current = this;
            }
            catch
            {
                harmony.UnpatchAll(harmony.Id);
                throw;
            }
        }

        static void Patch(Harmony harmony, Type owner, string methodName, string hook, params Type[] parameters)
        {
            StockLoaderHooks.Patch<StockTextureAdmission>(harmony, owner, methodName, hook, parameters);
        }

        internal bool IsPending(string url)
        {
            return pending.ContainsKey(url);
        }
        internal int PendingCount => pending.Count;

        static bool BeforeImport(DatabaseLoader<GameDatabase.TextureInfo> __instance, UrlDir.UrlFile __0,
                                 ref IEnumerator __result)
        {
            if (current == null || current.importing || __0 == null ||
                !current.admitted.Contains(__0.url) &&
                !(current.deferThumbnails && __0.url.StartsWith(ThumbnailPrefix, StringComparison.Ordinal) &&
                  string.Equals(__0.fileExtension, "png", StringComparison.OrdinalIgnoreCase)))
                return true;

            current.setSuccessful(__instance, false);
            current.setObject(__instance, null);
            current.pending[__0.url] = __0;
            __result = Array.Empty<object>().GetEnumerator();
            return false;
        }

        static bool BeforeExists(string __0, ref bool __result)
        {
            if (current == null || __0 == null || !current.IsPending(__0))
                return true;
            __result = true;
            return false;
        }

        static bool BeforeGetFile(string __0, ref UrlDir.UrlFile __result)
        {
            if (current == null || __0 == null || !current.pending.TryGetValue(__0, out var file))
                return true;
            __result = file;
            return false;
        }

        static void BeforeGet(GameDatabase __instance, string __0)
        {
            if (current != null && __0 != null)
                current.Resolve(__instance, __0);
        }

        static void BeforeGetIn(GameDatabase __instance, string __0, string __1)
        {
            if (current == null || __0 == null || __1 == null)
                return;
            int slash = __0.LastIndexOf('/');
            BeforeGet(__instance, __0.Substring(0, slash + 1) + __1);
        }

        void Resolve(GameDatabase database, string url)
        {
            if (importing || !pending.TryGetValue(url, out var file))
                return;
            importing = true;
            try
            {
                var info = url.StartsWith(ThumbnailPrefix, StringComparison.Ordinal) &&
                    string.Equals(file.fileExtension, "png", StringComparison.OrdinalIgnoreCase)
                    ? LoadThumbnail(file) : LoadExactStockTexture(file);
                // The stock database sets this key after import, outside the loader coroutine.
                info.name = url;
                database.databaseTexture.Add(info);
                pending.Remove(url);
                imported[url] = info;
            }
            finally
            {
                importing = false;
            }
        }

        static string DdsAdmissionName(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            var name = Path.GetFileName(url);
            // These files use a path-specific detail policy in the DDS loader.
            if (name.StartsWith("125Tanks_", StringComparison.Ordinal) ||
                name.StartsWith("EAS-4 Strut Connector", StringComparison.Ordinal) ||
                name == "SSME" || name == "SSME_NRM")
                return null;
            if (url.StartsWith("Squad/Parts/", StringComparison.Ordinal))
                return "parts/" + name;
            if (url.StartsWith("Squad/Spaces/", StringComparison.Ordinal) ||
                url.StartsWith("Squad/Props/", StringComparison.Ordinal))
                return "interiors/" + name;
            return null;
        }

        GameDatabase.TextureInfo LoadExactStockTexture(UrlDir.UrlFile file)
        {
            // Scope aliases to the same stock import policy and logical texture name.
            // TextureInfo still carries each source URL.
            if (identicalDds == null || !string.Equals(file.fileExtension, "dds", StringComparison.OrdinalIgnoreCase))
                return LoadStockTexture(file);
            string admission = DdsAdmissionName(file.url);
            if (admission == null || !repeatedDdsNames.Contains(admission))
                return LoadStockTexture(file);

            string key;
            using (var source = File.OpenRead(file.fullPath))
            using (var sha = SHA256.Create())
                key = admission + ":" + Convert.ToBase64String(sha.ComputeHash(source));
            if (identicalDds.TryGetValue(key, out var existing) && existing.texture != null)
            {
                Debug.Log("[KOE exact DDS] alias " + file.url + " -> " + existing.file.url);
                return new GameDatabase.TextureInfo(file, existing.texture, existing.isNormalMap,
                                                    existing.isReadable, existing.isCompressed);
            }

            var result = LoadStockTexture(file);
            if (result.texture != null && !result.texture.isReadable && !result.isReadable && result.isCompressed)
                identicalDds[key] = result;
            return result;
        }

        static GameDatabase.TextureInfo LoadStockTexture(UrlDir.UrlFile file)
        {
            var loader = CreateLoader(file.fileExtension);
            var operation = loader.Load(file, new FileInfo(file.fullPath));
            try
            {
                if (operation.MoveNext())
                    throw new InvalidOperationException("Texture importer yielded unexpectedly: " + file.url);
                if (!loader.successful || loader.obj == null)
                    throw new IOException("Stock texture import failed: " + file.url);
                return loader.obj;
            }
            finally { (operation as IDisposable)?.Dispose(); }
        }

        static GameDatabase.TextureInfo LoadThumbnail(UrlDir.UrlFile file)
        {
            // Match the stock PNG loader for the verified icons: sRGB, one mip, low-quality BC compression.
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(file.fullPath)))
                    throw new IOException("Stock thumbnail import failed: " + file.url);
                texture.name = file.url;
                texture.Compress(false);
                texture.Apply(true);
                return new GameDatabase.TextureInfo(file, texture, false, true, true);
            }
            catch
            {
                UnityEngine.Object.Destroy(texture);
                throw;
            }
        }

        internal bool TryRearm(GameDatabase database, string url)
        {
            return RearmUnbound(database, new[] { url }) == 1;
        }

        internal int RearmUnusedThumbnails(GameDatabase database)
        {
            var thumbnails = new List<string>();
            foreach (string url in imported.Keys)
                if (url.StartsWith(ThumbnailPrefix, StringComparison.Ordinal)) thumbnails.Add(url);
            if (thumbnails.Count == 0) return 0;

            var used = new HashSet<Texture>();
            foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>())
                if (sprite != null && sprite.texture != null) used.Add(sprite.texture);
            foreach (var rawImage in Resources.FindObjectsOfTypeAll<RawImage>())
                if (rawImage != null && rawImage.texture != null) used.Add(rawImage.texture);
            return RearmUnbound(database, thumbnails, used);
        }

        internal int RearmUnbound(GameDatabase database, IEnumerable<string> urls, HashSet<Texture> used = null)
        {
            if (importing)
                return 0;
            var candidates = new HashSet<Texture>();
            var retiring = new List<GameDatabase.TextureInfo>();
            foreach (string url in urls)
                if (imported.TryGetValue(url, out var entry) && entry.texture != null &&
                    (used == null || !used.Contains(entry.texture)))
                {
                    retiring.Add(entry);
                    candidates.Add(entry.texture);
                }
            if (candidates.Count == 0)
                return 0;
            var properties = new List<int>();
            foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (material == null || material.shader == null)
                    continue;
                properties.Clear();
                material.GetTexturePropertyNameIDs(properties);
                foreach (int property in properties)
                {
                    var texture = material.GetTexture(property);
                    if (texture != null)
                        candidates.Remove(texture);
                }
                if (candidates.Count == 0)
                    return 0;
            }
            int retired = 0;
            var unused = new HashSet<Texture>();
            foreach (var entry in retiring)
            {
                if (!candidates.Contains(entry.texture))
                    continue;
                string url = entry.file.url;
                if (!database.databaseTexture.Remove(entry))
                    continue;
                imported.Remove(url);
                pending.Add(url, entry.file);
                unused.Add(entry.texture);
                retired++;
            }
            foreach (var entry in imported.Values)
                unused.Remove(entry.texture);
            if (identicalDds != null && unused.Count != 0)
            {
                var expired = new List<string>();
                foreach (var item in identicalDds)
                    if (unused.Contains(item.Value.texture)) expired.Add(item.Key);
                foreach (string key in expired)
                    identicalDds.Remove(key);
            }
            foreach (var texture in unused)
                UnityEngine.Object.Destroy(texture);
            return retired;
        }

        static DatabaseLoader<GameDatabase.TextureInfo> CreateLoader(string extension)
        {
            switch (extension.ToLowerInvariant())
            {
                case "dds": return new DatabaseLoaderTexture_DDS();
                case "mbm": return new DatabaseLoaderTexture_MBM();
                case "tga": return new DatabaseLoaderTexture_TGA();
                case "truecolor": return new DatabaseLoaderTexture_TRUECOLOR();
                default: throw new NotSupportedException("Unsupported deferred texture extension: " + extension);
            }
        }
    }
}
