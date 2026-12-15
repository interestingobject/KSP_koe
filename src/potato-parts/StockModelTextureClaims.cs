using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KoePartResidency
{
    internal static class StockModelTextureClaims
    {
        internal static Dictionary<string, string[]> Scan(HashSet<string> deferred,
                                                           Dictionary<string, string> deferredParts)
        {
            var source = GameDatabase.Instance;
            var candidates = source.databaseTexture.Where(entry => entry != null && entry.texture != null &&
                entry.file != null && entry.file.fileExtension == "dds" &&
                entry.file.url.StartsWith("Squad/Parts/", StringComparison.Ordinal))
                .GroupBy(entry => entry.texture)
                .Where(group => group.Count() == 1)
                .ToDictionary(group => group.Key, group => group.First().file.url);
            var modelSlots = new Dictionary<Material, HashSet<string>>();
            var modelClaims = new Dictionary<string, HashSet<Texture2D>>(StringComparer.Ordinal);
            var protectedTextures = new HashSet<Texture2D>();
            var properties = new List<int>();
            if (source.databaseModel.Count != source.databaseModelFiles.Count)
                throw new InvalidOperationException("Database model identity changed during the catalog scan");

            for (int i = 0; i < source.databaseModel.Count; ++i)
            {
                var model = source.databaseModel[i];
                var file = source.databaseModelFiles[i];
                if (model == null || file == null) continue;
                AddMaterials(model, file.url, modelSlots);
            }

            // PartLoader can instantiate new materials for the compiled part and its icon.
            // Both are deferred along with their model, so record their actual ownership.
            foreach (var slot in deferredParts)
            {
                var part = PartLoader.getPartInfoByName(slot.Key);
                AddMaterials(part?.partPrefab?.gameObject, slot.Value, modelSlots);
                AddMaterials(part?.iconPrefab, slot.Value, modelSlots);
            }

            foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (material == null || material.shader == null) continue;
                properties.Clear();
                material.GetTexturePropertyNameIDs(properties);
                bool modelOnly = modelSlots.TryGetValue(material, out var models) &&
                                 models.All(deferred.Contains);
                foreach (int property in properties)
                {
                    if (!(material.GetTexture(property) is Texture2D texture) || !candidates.ContainsKey(texture))
                        continue;
                    if (!modelOnly)
                    {
                        protectedTextures.Add(texture);
                        continue;
                    }
                    foreach (string model in models)
                    {
                        if (!modelClaims.TryGetValue(model, out var textures))
                            modelClaims.Add(model, textures = new HashSet<Texture2D>());
                        textures.Add(texture);
                    }
                }
            }

            foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>())
                if (sprite != null && sprite.texture != null && candidates.ContainsKey(sprite.texture))
                    protectedTextures.Add(sprite.texture);

            var claims = modelClaims.ToDictionary(pair => pair.Key,
                pair => pair.Value.Where(texture => !protectedTextures.Contains(texture))
                    .Select(texture => candidates[texture]).OrderBy(url => url, StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);
            Debug.Log("[KOE Part Residency] Texture owners: candidates=" + candidates.Count +
                " materialModels=" + modelSlots.Count + " protected=" + protectedTextures.Count +
                " admitted=" + claims.Values.SelectMany(urls => urls).Distinct(StringComparer.Ordinal).Count());
            return claims;
        }

        private static void AddMaterials(GameObject root, string model,
                                         Dictionary<Material, HashSet<string>> modelSlots)
        {
            if (root == null) return;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            foreach (var material in renderer.sharedMaterials)
            {
                if (material == null) continue;
                if (!modelSlots.TryGetValue(material, out var models))
                    modelSlots.Add(material, models = new HashSet<string>(StringComparer.Ordinal));
                models.Add(model);
            }
        }
    }
}
