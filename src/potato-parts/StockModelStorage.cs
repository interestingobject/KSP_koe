using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace KoePartResidency
{
    // Unity object creation and publication are main-thread operations. Disk prefetch can happen
    // independently, but GameDatabase must see the model and its file added or removed together.
    internal sealed class StockModelStorage
    {
        [ThreadStatic] static int imports;
        readonly GameDatabase database;
        readonly Func<UrlDir.UrlFile, GameObject> importModel;
        readonly int mainThread = Thread.CurrentThread.ManagedThreadId;
        readonly Dictionary<string, GameObject> managed = new Dictionary<string, GameObject>(StringComparer.Ordinal);

        internal StockModelStorage(GameDatabase database)
        {
            this.database = database;
            var reader = typeof(GameDatabase).Assembly.GetType("PartReader", true);
            var read = reader.GetMethod("Read", BindingFlags.Static | BindingFlags.Public, null,
                                        new[] { typeof(UrlDir.UrlFile) }, null);
            if (read == null || read.ReturnType != typeof(GameObject))
                throw new MissingMethodException("PartReader.Read(UrlDir.UrlFile)");
            importModel = (Func<UrlDir.UrlFile, GameObject>)Delegate.CreateDelegate(
                typeof(Func<UrlDir.UrlFile, GameObject>), read);
        }

        internal static void ScopeStockImport(Harmony harmony)
        {
            var reader = typeof(GameDatabase).Assembly.GetType("PartReader", true);
            var read = AccessTools.DeclaredMethod(reader, "Read", new[] { typeof(UrlDir.UrlFile) });
            var file = AccessTools.DeclaredField(reader, "file");
            if (read?.ReturnType != typeof(GameObject) || file?.FieldType != typeof(UrlDir.UrlFile) || !file.IsStatic)
                throw new MissingMemberException("Stock model reader file context");
            harmony.Patch(read,
                prefix: new HarmonyMethod(typeof(StockModelStorage), nameof(BeginImport)),
                finalizer: new HarmonyMethod(typeof(StockModelStorage), nameof(EndImport)));
        }

        static void BeginImport(UrlDir.UrlFile ___file, out UrlDir.UrlFile __state)
        {
            // ReadTextures needs the current file during import. A nested import must restore its outer file.
            __state = imports++ == 0 ? null : ___file;
        }

        static void EndImport(ref UrlDir.UrlFile ___file, UrlDir.UrlFile __state)
        {
            if (imports == 0) return;
            --imports;
            ___file = __state;
        }

        internal GameObject GetOrLoad(UrlDir.UrlFile file)
        {
            RequireMainThread();
            if (!string.Equals(file.fileExtension, "mu", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException("Expected a stock .mu model: " + file.url);

            var existing = database.GetModelPrefab(file.url);
            if (existing != null)
                return existing;

            var model = importModel(file);
            if (model == null)
                throw new InvalidOperationException("Stock model import failed: " + file.url);
            try
            {
                model.name = file.url;
                model.transform.SetParent(database.transform, false);
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                model.SetActive(false);

                managed.Add(file.url, model);
                try
                {
                    database.databaseModel.Add(model);
                    try
                    {
                        database.databaseModelFiles.Add(file);
                    }
                    catch
                    {
                        database.databaseModel.RemoveAt(database.databaseModel.Count - 1);
                        throw;
                    }
                }
                catch
                {
                    managed.Remove(file.url);
                    throw;
                }
                return model;
            }
            catch
            {
                UnityEngine.Object.Destroy(model);
                throw;
            }
        }

        // Only call after all references outside the database have been released.
        internal bool Release(string url)
        {
            RequireMainThread();
            if (!managed.TryGetValue(url, out var model))
                return false;
            int index = database.databaseModel.IndexOf(model);
            if (index < 0 || index >= database.databaseModelFiles.Count ||
                database.databaseModelFiles[index].url != url)
                return false;
            if (HasOtherMeshOwners(model))
                return false;

            database.databaseModel.RemoveAt(index);
            database.databaseModelFiles.RemoveAt(index);
            managed.Remove(url);
            UnityEngine.Object.Destroy(model);
            return true;
        }

        static bool HasOtherMeshOwners(GameObject model)
        {
            var meshes = new HashSet<Mesh>();
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh != null)
                    meshes.Add(filter.sharedMesh);
            foreach (var renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (renderer.sharedMesh != null)
                    meshes.Add(renderer.sharedMesh);
            foreach (var collider in model.GetComponentsInChildren<MeshCollider>(true))
                if (collider.sharedMesh != null)
                    meshes.Add(collider.sharedMesh);
            if (meshes.Count == 0)
                return false;
            foreach (var filter in Resources.FindObjectsOfTypeAll<MeshFilter>())
                if (meshes.Contains(filter.sharedMesh) && !filter.transform.IsChildOf(model.transform))
                    return true;
            foreach (var renderer in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
                if (meshes.Contains(renderer.sharedMesh) && !renderer.transform.IsChildOf(model.transform))
                    return true;
            foreach (var collider in Resources.FindObjectsOfTypeAll<MeshCollider>())
                if (meshes.Contains(collider.sharedMesh) && !collider.transform.IsChildOf(model.transform))
                    return true;
            return false;
        }

        void RequireMainThread()
        {
            if (Thread.CurrentThread.ManagedThreadId != mainThread)
                throw new InvalidOperationException("Model storage requires the Unity main thread");
        }
    }
}
