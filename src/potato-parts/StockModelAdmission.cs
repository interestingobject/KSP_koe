using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace KoePartResidency
{
    // Only URLs supplied by the validated part plan are eligible for omission.
    internal sealed class StockModelAdmission
    {
        static StockModelAdmission current;

        readonly HashSet<string> admitted;
        readonly HashSet<string> affectedDirectories = new HashSet<string>(StringComparer.Ordinal);
        readonly Dictionary<string, UrlDir.UrlFile> pending =
            new Dictionary<string, UrlDir.UrlFile>(StringComparer.Ordinal);
        readonly Dictionary<string, UrlDir.UrlFile> imported =
            new Dictionary<string, UrlDir.UrlFile>(StringComparer.Ordinal);
        readonly Dictionary<string, List<string>> loadOrderByDirectory =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);
        readonly Dictionary<string, int> ordinal = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly Action<DatabaseLoader<GameObject>, bool> setSuccessful;
        readonly Action<DatabaseLoader<GameObject>, GameObject> setObject;
        StockModelStorage storage;
        bool importing;

        internal StockModelAdmission(Harmony harmony, IEnumerable<string> modelUrls)
        {
            if (current != null)
                throw new InvalidOperationException("Model admission is already installed");
            admitted = new HashSet<string>(modelUrls, StringComparer.Ordinal);
            if (admitted.Count == 0)
                throw new ArgumentException("No model URLs were admitted", nameof(modelUrls));
            foreach (string url in admitted)
            {
                int slash = url.LastIndexOf('/');
                affectedDirectories.Add(slash < 0 ? "" : url.Substring(0, slash));
            }
            setSuccessful = StockLoaderHooks.Bind<GameObject, bool>("set_successful");
            setObject = StockLoaderHooks.Bind<GameObject, GameObject>("set_obj");
            try
            {
                Patch(harmony, typeof(DatabaseLoaderModel_MU), "Load", nameof(BeforeImport),
                      typeof(UrlDir.UrlFile), typeof(FileInfo));
                Patch(harmony, typeof(GameDatabase), "GetModel", nameof(BeforeGet), typeof(string));
                Patch(harmony, typeof(GameDatabase), "GetModelPrefab", nameof(BeforeGet), typeof(string));
                Patch(harmony, typeof(GameDatabase), "GetModelIn", nameof(BeforeGetIn), typeof(string));
                Patch(harmony, typeof(GameDatabase), "GetModelPrefabIn", nameof(BeforeGetIn), typeof(string));
                Patch(harmony, typeof(GameDatabase), "ExistsModel", nameof(BeforeExists), typeof(string));
                Patch(harmony, typeof(GameDatabase), "GetModelFile", nameof(BeforeGetFile), typeof(string));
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
            StockLoaderHooks.Patch<StockModelAdmission>(harmony, owner, methodName, hook, parameters);
        }

        internal bool IsPending(string modelUrl)
        {
            return pending.ContainsKey(modelUrl);
        }
        internal int PendingCount => pending.Count;

        static bool BeforeImport(DatabaseLoaderModel_MU __instance, UrlDir.UrlFile __0, ref IEnumerator __result)
        {
            if (current == null || __0 == null)
                return true;
            current.RememberLoadOrder(__0);
            if (!current.admitted.Contains(__0.url))
                return true;

            current.setSuccessful(__instance, false);
            current.setObject(__instance, null);
            current.pending[__0.url] = __0;
            __result = Array.Empty<object>().GetEnumerator();
            return false;
        }

        void RememberLoadOrder(UrlDir.UrlFile file)
        {
            string directory = file.parent.url;
            if (!affectedDirectories.Contains(directory) || ordinal.ContainsKey(file.url))
                return;
            if (!loadOrderByDirectory.TryGetValue(directory, out var urls))
                loadOrderByDirectory.Add(directory, urls = new List<string>());
            ordinal.Add(file.url, urls.Count);
            urls.Add(file.url);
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

        static void BeforeGetIn(GameDatabase __instance, string __0)
        {
            if (current == null || __0 == null || !current.loadOrderByDirectory.TryGetValue(__0, out var urls))
                return;
            foreach (string url in urls)
            {
                if (current.IsPending(url))
                {
                    current.Resolve(__instance, url);
                    return;
                }
                if (__instance.ExistsModel(url))
                    return;
            }
        }

        void Resolve(GameDatabase database, string url)
        {
            if (importing || !pending.TryGetValue(url, out var file))
                return;

            importing = true;
            try
            {
                if (storage == null)
                    storage = new StockModelStorage(database);
                var model = storage.GetOrLoad(file);
                RestoreDirectoryOrder(database, file, model);
                pending.Remove(url);
                imported[url] = file;
            }
            finally
            {
                importing = false;
            }
        }

        internal bool TryRearm(string url)
        {
            if (importing || !imported.TryGetValue(url, out var file) || !storage.Release(url))
                return false;
            imported.Remove(url);
            pending.Add(url, file);
            return true;
        }

        void RestoreDirectoryOrder(GameDatabase database, UrlDir.UrlFile file, GameObject model)
        {
            int existing = database.databaseModel.IndexOf(model);
            if (existing < 0 || !ordinal.TryGetValue(file.url, out int ownOrder))
                return;
            string directory = file.parent.url;
            for (int index = 0; index < existing; index++)
            {
                var sibling = database.databaseModelFiles[index];
                if (sibling?.parent == null || sibling.parent.url != directory ||
                    !ordinal.TryGetValue(sibling.url, out int siblingOrder) ||
                    siblingOrder <= ownOrder)
                    continue;
                database.databaseModel.RemoveAt(existing);
                database.databaseModelFiles.RemoveAt(existing);
                database.databaseModel.Insert(index, model);
                database.databaseModelFiles.Insert(index, file);
                return;
            }
        }
    }
}
