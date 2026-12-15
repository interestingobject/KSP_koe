using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace KoePartResidency
{
    internal sealed class StockTextureAdmission
    {
        static StockTextureAdmission current;

        readonly HashSet<string> admitted;
        readonly Dictionary<string, UrlDir.UrlFile> pending =
            new Dictionary<string, UrlDir.UrlFile>(StringComparer.Ordinal);
        readonly Dictionary<string, GameDatabase.TextureInfo> imported =
            new Dictionary<string, GameDatabase.TextureInfo>(StringComparer.Ordinal);
        readonly Action<DatabaseLoader<GameDatabase.TextureInfo>, bool> setSuccessful;
        readonly Action<DatabaseLoader<GameDatabase.TextureInfo>, GameDatabase.TextureInfo> setObject;
        bool importing;

        internal StockTextureAdmission(Harmony harmony, IEnumerable<string> textureUrls)
        {
            if (current != null)
                throw new InvalidOperationException("Texture admission is already installed");
            admitted = new HashSet<string>(textureUrls, StringComparer.Ordinal);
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
            if (current == null || current.importing || __0 == null || !current.admitted.Contains(__0.url))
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
                var loader = CreateLoader(file.fileExtension);
                var operation = loader.Load(file, new FileInfo(file.fullPath));
                try
                {
                    if (operation.MoveNext())
                        throw new InvalidOperationException("Texture importer yielded unexpectedly: " + url);
                    if (!loader.successful || loader.obj == null)
                        throw new IOException("Stock texture import failed: " + url);
                    database.databaseTexture.Add(loader.obj);
                    pending.Remove(url);
                    imported[url] = loader.obj;
                }
                finally
                {
                    (operation as IDisposable)?.Dispose();
                }
            }
            finally
            {
                importing = false;
            }
        }

        internal bool TryRearm(GameDatabase database, string url)
        {
            return RearmUnbound(database, new[] { url }) == 1;
        }

        internal int RearmUnbound(GameDatabase database, IEnumerable<string> urls)
        {
            if (importing)
                return 0;
            var candidates = new Dictionary<Texture, GameDatabase.TextureInfo>();
            foreach (string url in urls)
                if (imported.TryGetValue(url, out var entry) && entry.texture != null)
                    candidates[entry.texture] = entry;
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
            foreach (var entry in candidates.Values)
            {
                string url = entry.file.url;
                if (!database.databaseTexture.Remove(entry))
                    continue;
                imported.Remove(url);
                pending.Add(url, entry.file);
                UnityEngine.Object.Destroy(entry.texture);
                retired++;
            }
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
