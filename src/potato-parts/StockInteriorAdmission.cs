using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace KoePartResidency
{
    internal sealed class StockInteriorAdmission
    {
        private sealed class Interior
        {
            internal string Name, ConfigUrl, ModelUrl;
            internal string[] Textures;
            internal UrlDir.UrlConfig Recipe;
            internal InternalModel Prefab;
        }

        private static StockInteriorAdmission current;
        private readonly Func<PartLoader, UrlDir.UrlConfig, InternalModel> load;
        private readonly AccessTools.FieldRef<PartLoader, List<InternalModel>> internalParts;
        private readonly Dictionary<string, Interior> catalog;
        private readonly HashSet<string> compiling = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<Interior> releasedPrefabs = new HashSet<Interior>();
        internal bool HasResidentInteriors => releasedPrefabs.Count != 0 || catalog.Values.Any(item => item.Prefab != null);
        internal IEnumerable<string> ModelUrls => catalog.Values.Select(item => item.ModelUrl);
        internal IEnumerable<string> TextureUrls => catalog.Values.SelectMany(item => item.Textures);

        internal StockInteriorAdmission(Harmony harmony, string gameData)
        {
            if (current != null) throw new InvalidOperationException("Stock interior admission is already active");
            catalog = Index(gameData);
            var loader = typeof(PartLoader);
            var arguments = new[] { typeof(UrlDir.UrlConfig) };
            var compile = AccessTools.DeclaredMethod(loader, "CompileInternalSpaces", new[] { typeof(UrlDir.UrlConfig[]) });
            var loadSpace = AccessTools.DeclaredMethod(loader, "LoadInternalSpace", arguments);
            var lookup = AccessTools.DeclaredMethod(loader, "GetInternalPart", new[] { typeof(string) });
            var contract = loader.Assembly.GetType("Contracts.Templates.RecoverAsset");
            var seats = contract == null ? null : AccessTools.DeclaredMethod(contract, "PartHasSeats", new[] { typeof(string) });
            if (compile?.ReturnType != typeof(IEnumerator) || loadSpace?.ReturnType != typeof(InternalModel) ||
                lookup?.ReturnType != typeof(InternalModel) || seats?.ReturnType != typeof(bool))
                throw new NotSupportedException("Stock interior methods are unavailable");

            load = (Func<PartLoader, UrlDir.UrlConfig, InternalModel>)Delegate.CreateDelegate(
                typeof(Func<PartLoader, UrlDir.UrlConfig, InternalModel>), loadSpace);
            internalParts = AccessTools.FieldRefAccess<PartLoader, List<InternalModel>>("internalParts");
            harmony.Patch(compile, prefix: Hook(nameof(DeferStartupInterior)));
            harmony.Patch(lookup, prefix: Hook(nameof(ResolveModel)));
            harmony.Patch(seats, prefix: Hook(nameof(ResolveContractSeats)));
            current = this;
        }

        private static Dictionary<string, Interior> Index(string gameData)
        {
            string root = Path.Combine(gameData, "Squad", "Spaces");
            var result = new Dictionary<string, Interior>(StringComparer.Ordinal);
            foreach (string directory in Directory.EnumerateDirectories(root))
            {
                var models = Directory.GetFiles(directory, "*.mu");
                var configs = Directory.GetFiles(directory, "*.cfg");
                if (models.Length != 1 || configs.Length != 1) continue;
                var recipe = ConfigNode.Load(configs[0])?.GetNode("INTERNAL");
                var name = recipe?.GetValue("name");
                if (string.IsNullOrEmpty(name)) continue;
                string url = "Squad/Spaces/" + Path.GetFileName(directory) + "/";
                string model = url + Path.GetFileNameWithoutExtension(models[0]);
                var nodes = recipe.GetNodes("MODEL");
                if (nodes.Length != 0 && !nodes.Any(node => node.GetValue("model") == model)) continue;
                result.Add(name, new Interior
                {
                    Name = name, ModelUrl = model, ConfigUrl = url + Path.GetFileNameWithoutExtension(configs[0]),
                    Textures = Directory.EnumerateFiles(directory, "*.dds")
                        .Select(file => url + Path.GetFileNameWithoutExtension(file)).ToArray()
                });
            }
            return result;
        }

        private static HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(StockInteriorAdmission), method);

        private static void DeferStartupInterior(ref UrlDir.UrlConfig[] __0)
        {
            if (current == null || __0 == null) return;
            var eager = new List<UrlDir.UrlConfig>(__0.Length);
            foreach (var recipe in __0)
            {
                string name = recipe?.config?.GetValue("name");
                if (name != null && current.catalog.TryGetValue(name, out var interior) &&
                    recipe.parent?.url == interior.ConfigUrl)
                {
                    interior.Recipe = recipe;
                    interior.Prefab = null;
                }
                else
                    eager.Add(recipe);
            }
            int removed = __0.Length - eager.Count;
            __0 = eager.ToArray();
            Debug.Log("[KOE Part Residency] Deferred stock interiors=" + removed);
        }

        private static void ResolveModel(string __0)
        {
            if (__0 != null) current?.Resolve(__0);
        }

        private static void ResolveContractSeats(string __0)
        {
            if (current == null) return;
            var available = PartLoader.getPartInfoByName(__0);
            string name = available?.internalConfig?.GetValue("name");
            if (name != null) current.Resolve(name);
        }

        private void Resolve(string name)
        {
            if (!catalog.TryGetValue(name, out var interior) || interior.Recipe == null ||
                interior.Prefab != null || PartLoader.Instance == null || !compiling.Add(name)) return;
            try
            {
                var loader = PartLoader.Instance;
                var database = GameDatabase.Instance;
                foreach (string url in interior.Textures)
                {
                    var texture = database.GetTextureInfo(url);
                    if (texture?.texture == null)
                        throw new InvalidOperationException("Missing stock interior texture " + url);
                }
                var usable = load(loader, interior.Recipe);
                if (usable == null) return;
                internalParts(loader).Add(usable);
                interior.Prefab = usable;
                releasedPrefabs.Remove(interior);
                Debug.Log("[KOE Part Residency] Loaded stock interior " + name);
            }
            finally { compiling.Remove(name); }
        }

        internal int RetireUnusedPrefabs()
        {
            if (PartLoader.Instance == null || compiling.Count != 0) return 0;
            var loaded = Resources.FindObjectsOfTypeAll<InternalModel>()
                .Where(model => model != null).ToLookup(model => model.internalName);
            var prefabs = internalParts(PartLoader.Instance);
            int retired = 0;
            foreach (var interior in catalog.Values)
            {
                var prefab = interior.Prefab;
                if (prefab == null || loaded[interior.Name].Any(model => model != prefab) || !prefabs.Remove(prefab))
                    continue;
                interior.Prefab = null;
                releasedPrefabs.Add(interior);
                UnityEngine.Object.Destroy(prefab.gameObject);
                ++retired;
            }
            return retired;
        }

        internal int RearmModels(StockModelAdmission models, List<string> textures)
        {
            if (models == null) return 0;
            int retired = 0;
            foreach (var interior in releasedPrefabs.ToArray())
            {
                if (interior.Prefab != null) continue;
                if (!models.IsPending(interior.ModelUrl) && !models.TryRearm(interior.ModelUrl)) continue;
                retired++;
                textures.AddRange(interior.Textures);
                releasedPrefabs.Remove(interior);
            }
            return retired;
        }
    }
}
