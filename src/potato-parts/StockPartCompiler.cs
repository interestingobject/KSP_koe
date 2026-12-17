using System;
using System.Collections;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace KoePartResidency
{
    // Access to delayed recipes is asynchronous because the stock compiler can yield for drag cubes.
    internal sealed class StockPartCompiler
    {
        static StockPartCompiler current;

        HashSet<string> allowed;
        Dictionary<string, string> signatures;
        readonly Dictionary<string, UrlDir.UrlConfig> pending =
            new Dictionary<string, UrlDir.UrlConfig>(StringComparer.Ordinal);
        readonly Dictionary<string, UrlDir.UrlConfig> compiled =
            new Dictionary<string, UrlDir.UrlConfig>(StringComparer.Ordinal);
        readonly Func<PartLoader, UrlDir.UrlConfig[], IEnumerator> compile;
        bool captured;
        bool compiling;
        internal event Action<string> PartCompiled;

        internal StockPartCompiler(Harmony harmony, IEnumerable<string> auditedIds,
                                   IEnumerable<string> auditedSignatures = null)
        {
            if (current != null)
                throw new InvalidOperationException("Part compilation is already installed");
            allowed = new HashSet<string>(auditedIds, StringComparer.Ordinal);
            if (auditedSignatures != null)
            {
                signatures = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string row in auditedSignatures)
                {
                    string[] fields = row.Split(new[] { '|' }, 2);
                    if (fields.Length != 2 || fields[1].Length != 64 || !allowed.Contains(fields[0]))
                        throw new InvalidOperationException("Invalid part recipe signature");
                    signatures.Add(fields[0], fields[1]);
                }
            }
            var method = AccessTools.DeclaredMethod(typeof(PartLoader), "CompileParts",
                                                    new[] { typeof(UrlDir.UrlConfig[]) });
            if (method == null || method.ReturnType != typeof(IEnumerator))
                throw new MissingMethodException("PartLoader.CompileParts(UrlDir.UrlConfig[])");
            compile = (Func<PartLoader, UrlDir.UrlConfig[], IEnumerator>)Delegate.CreateDelegate(
                typeof(Func<PartLoader, UrlDir.UrlConfig[], IEnumerator>), method);
            try
            {
                // The upgrade pipeline can check IDs before the save-loading coroutine gets the node.
                StockLoaderHooks.Patch<StockPartCompiler>(harmony, typeof(PartLoader), "DoesPartExist",
                                                           nameof(BeforeExists), typeof(string));
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(StockPartCompiler), nameof(BeforeCompile)));
            }
            catch
            {
                harmony.UnpatchAll(harmony.Id);
                throw;
            }
            current = this;
        }

        static bool BeforeExists(string __0, ref bool __result)
        {
            if (current == null || __0 == null || !current.IsPending(__0))
                return true;
            __result = true;
            return false;
        }

        static void BeforeCompile(ref UrlDir.UrlConfig[] __0)
        {
            if (current == null || current.captured)
                return;
            __0 = current.Partition(__0);
            current.captured = true;
            current.allowed = null;
            current.signatures = null;
        }

        UrlDir.UrlConfig[] Partition(UrlDir.UrlConfig[] recipes)
        {
            var accepted = new Dictionary<string, UrlDir.UrlConfig>(StringComparer.Ordinal);
            var ambiguous = new HashSet<string>(StringComparer.Ordinal);
            foreach (var recipe in recipes)
            {
                string id = RecipeId(recipe);
                if (!allowed.Contains(id))
                    continue;
                if (signatures != null &&
                    (!signatures.TryGetValue(id, out string expected) || expected != Signature(recipe, id)))
                {
                    Debug.LogWarning("[KOE Part Residency] Prefab kept for changed recipe " + id);
                    ambiguous.Add(id);
                    continue;
                }
                if (accepted.ContainsKey(id))
                    ambiguous.Add(id);
                else
                    accepted.Add(id, recipe);
            }
            foreach (string id in ambiguous)
                accepted.Remove(id);
            if (accepted.Count == 0)
                return recipes;

            var eager = new List<UrlDir.UrlConfig>(recipes.Length - accepted.Count);
            foreach (var recipe in recipes)
            {
                string id = RecipeId(recipe);
                if (accepted.ContainsKey(id))
                    pending.Add(id, recipe);
                else
                    eager.Add(recipe);
            }
            return eager.ToArray();
        }

        internal static string RecipeId(UrlDir.UrlConfig recipe)
        {
            return (recipe.config.GetValue("name") ?? recipe.name ?? "").Replace('_', '.');
        }

        internal static string Signature(UrlDir.UrlConfig recipe, string id)
        {
            var config = recipe.config;
            var file = recipe.parent;
            var fields = new List<string>
            {
                file.url + "." + file.fileExtension.TrimStart('.'), id, config.GetValue("category")?.Trim() ?? ""
            };
            foreach (string mesh in config.GetValues("mesh"))
                fields.Add("mesh:" + mesh.Trim());
            foreach (var model in config.GetNodes("MODEL"))
            {
                fields.Add("model:" + (model.GetValue("model")?.Trim() ?? ""));
                foreach (string texture in model.GetValues("texture"))
                    fields.Add("texture:" + texture.Trim());
            }
            foreach (var module in config.GetNodes("MODULE"))
            {
                var name = module.GetValue("name")?.Trim() ?? "";
                fields.Add("module:" + name);
                if (name != "ModulePartVariants")
                    continue;
                foreach (var variant in module.GetNodes("VARIANT"))
                {
                    fields.Add("variant");
                    foreach (ConfigNode node in variant.nodes)
                    {
                        fields.Add("variant-node:" + node.name);
                        if (node.name == "TEXTURE")
                            foreach (ConfigNode.Value value in node.values)
                                fields.Add("variant-value:" + value.name.Trim() + "=" + value.value.Trim());
                    }
                }
            }
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", fields)));
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }

        internal bool IsPending(string partId)
        {
            return pending.ContainsKey(partId);
        }

        internal bool HasPending => pending.Count != 0;
        internal int PendingCount => pending.Count;

        internal IEnumerable<KeyValuePair<string, UrlDir.UrlConfig>> CatalogEntries()
        {
            return pending;
        }

        internal string[] PendingInCraft(ConfigNode craft)
        {
            if (craft == null || pending.Count == 0)
                return Array.Empty<string>();
            var required = CraftPartIds(craft);
            required.IntersectWith(pending.Keys);
            return Sorted(required);
        }

        internal static HashSet<string> CraftPartIds(ConfigNode craft)
        {
            var required = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in craft.GetNodes("PART"))
            {
                string serialized = node.GetValue("part");
                int split = serialized == null ? -1 : serialized.LastIndexOf('_');
                if (split <= 0 || !uint.TryParse(serialized.Substring(split + 1), out _))
                    continue;
                required.Add(serialized.Substring(0, split).Replace('_', '.'));
                AddInventoryRoots(node, required);
            }
            return required;
        }

        internal string[] PendingInSave(ConfigNode save)
        {
            var flight = (save?.GetNode("GAME") ?? save)?.GetNode("FLIGHTSTATE");
            if (flight == null || !HasPending)
                return Array.Empty<string>();
            var required = new HashSet<string>(StringComparer.Ordinal);
            foreach (var vessel in flight.GetNodes("VESSEL"))
            foreach (var node in vessel.GetNodes("PART"))
            {
                string id = node.GetValue("name")?.Replace('_', '.');
                if (!string.IsNullOrEmpty(id)) required.Add(id);
                AddInventoryRoots(node, required);
            }
            required.IntersectWith(pending.Keys);
            return Sorted(required);
        }

        internal static void AddInventoryRoots(ConfigNode part, HashSet<string> required)
        {
            foreach (ConfigNode module in part.nodes)
                if (module.name == "MODULE") AddStoredParts(module, required);
        }

        internal static void AddStoredParts(ConfigNode module, HashSet<string> required)
        {
            var contents = module?.GetNode("STOREDPARTS");
            if (contents == null) return;
            foreach (ConfigNode cargo in contents.nodes)
            {
                if (cargo.name != "STOREDPART") continue;
                var name = cargo.GetValue("partName");
                if (!string.IsNullOrEmpty(name)) required.Add(name.Replace('_', '.'));
                var snapshot = cargo.GetNode("PART");
                if (snapshot != null) AddInventoryRoots(snapshot, required);
            }
        }

        static string[] Sorted(HashSet<string> required)
        {
            var result = new string[required.Count];
            required.CopyTo(result);
            Array.Sort(result, StringComparer.Ordinal);
            return result;
        }

        internal IEnumerator EnsureCompiled(string partId)
        {
            while (compiling)
                yield return null;
            if (!pending.TryGetValue(partId, out var recipe))
                yield break;
            compiling = true;
            try
            {
                var input = new UrlDir.UrlConfig(recipe.parent, recipe.config.CreateCopy());
                yield return compile(PartLoader.Instance, new[] { input });
                if (PartLoader.getPartInfoByName(partId)?.partPrefab == null)
                    throw new InvalidOperationException("Deferred part did not compile: " + partId);
                pending.Remove(partId);
                compiled[partId] = recipe;
                PartCompiled?.Invoke(partId);
            }
            finally
            {
                compiling = false;
            }
        }

        internal string[] PendingParts()
        {
            var result = new string[pending.Count];
            pending.Keys.CopyTo(result, 0);
            return result;
        }

        internal bool TryRetire(string partId)
        {
            return RetireUnused(new[] { partId }).Count == 1;
        }

        internal List<string> RetireUnused(IEnumerable<string> parts, HashSet<string> flightRoots = null)
        {
            var retired = new List<string>();
            if (compiling || HighLogic.LoadedScene != (flightRoots == null ? GameScenes.MAINMENU : GameScenes.FLIGHT))
                return retired;
            var live = new HashSet<AvailablePart>();
            foreach (var instance in Resources.FindObjectsOfTypeAll<Part>())
            {
                var owner = instance.partInfo;
                if (owner != null && instance != owner.partPrefab &&
                    (owner.iconPrefab == null || !instance.transform.IsChildOf(owner.iconPrefab.transform)))
                    live.Add(owner);
            }
            foreach (string id in parts)
                if ((flightRoots == null || !flightRoots.Contains(id)) && TryRetire(id, live))
                    retired.Add(id);
            return retired;
        }

        bool TryRetire(string partId, HashSet<AvailablePart> live)
        {
            if (!compiled.TryGetValue(partId, out var recipe))
                return false;
            var loader = PartLoader.Instance;
            var available = PartLoader.getPartInfoByName(partId);
            if (available?.partPrefab == null || live.Contains(available) || !loader.loadedParts.Contains(available))
                return false;
            var icon = available.iconPrefab;

            var nameField = AccessTools.DeclaredField(typeof(PartLoader), "APFinderByName");
            var iconField = AccessTools.DeclaredField(typeof(PartLoader), "APFinderByIcon");
            var names = nameField?.GetValue(loader) as Dictionary<string, AvailablePart>;
            var icons = iconField?.GetValue(loader) as Dictionary<GameObject, AvailablePart>;
            if (names == null || icons == null || !names.TryGetValue(partId, out var indexed) ||
                !ReferenceEquals(indexed, available))
                return false;
            pending.Add(partId, recipe);
            compiled.Remove(partId);
            names.Remove(partId);
            loader.loadedParts.Remove(available);
            loader.parts?.Remove(available);
            if (icon != null)
            {
                icons.Remove(icon);
                UnityEngine.Object.Destroy(icon);
            }
            UnityEngine.Object.Destroy(available.partPrefab.gameObject);
            return true;
        }
    }
}
