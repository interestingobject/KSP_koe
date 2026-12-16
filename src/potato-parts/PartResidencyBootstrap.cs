using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

namespace KoePartResidency
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class PartResidencyBootstrap : MonoBehaviour
    {
        const string Owner = "koe.stock.part-residency";
        CategoryPrefetch warmup;
        string[] warmFiles;
        PartResidencySession session;
        EditorDeferredPalette palette;
        bool enteredEditor;
        readonly Dictionary<string, List<string>> assetsByCategory = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        void Start()
        {
            if (!StartupOptions.PotatoModeEnabled || Application.platform != RuntimePlatform.WindowsPlayer ||
                typeof(PartLoader).Module.ModuleVersionId != new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
            {
                Destroy(this);
                return;
            }
            var gameData = Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
            string runtime = Path.GetDirectoryName(Path.GetDirectoryName(typeof(PartResidencyBootstrap).Assembly.Location));
            var harmony = new Harmony(Owner);
            try
            {
                var profile = PartResidencyProfile.Load(Path.Combine(runtime, "PluginData/Potato/stock-1125-parts.json"), gameData);
                session = new PartResidencySession(harmony, profile, gameData, this);
                palette = gameObject.AddComponent<EditorDeferredPalette>();
                palette.Compiler = session.Parts;
                palette.SetGroups(profile.part_groups);
                palette.WarmCategory = WarmCategory;
                DontDestroyOnLoad(gameObject);
                GameEvents.onLevelWasLoadedGUIReady.Add(WarmAtMenu);
                GameEvents.onLevelWasLoadedGUIReady.Add(RetireEditorThumbnails);
                if (profile.prefetch.Length != 0 || profile.category_assets.Length != 0)
                {
                    warmup = new CategoryPrefetch(gameData);
                    if (StartupOptions.ActivePotatoProfile != PotatoProfile.V256R1024)
                        warmFiles = profile.prefetch;
                    foreach (string row in profile.category_assets)
                    {
                        int separator = row.IndexOf('|');
                        if (separator <= 0)
                            continue;
                        string group = row.Substring(0, separator);
                        if (!assetsByCategory.TryGetValue(group, out var assets))
                            assetsByCategory.Add(group, assets = new List<string>());
                        assets.Add(row.Substring(separator + 1));
                    }
                }
                Debug.Log("[KOE Part Residency] Armed parts=" + profile.part_ids.Length +
                          " models=" + profile.model_urls.Length + " DDS=" + profile.dds_urls.Length);
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                Debug.LogWarning("[KOE Part Residency] Stock loading retained. " + error.GetBaseException().Message);
                Destroy(this);
            }
        }

        void WarmCategory(string group)
        {
            if (warmup != null && assetsByCategory.TryGetValue(group, out var assets))
                warmup.Request(assets, 32L * 1024 * 1024);
        }

        void WarmAtMenu(GameScenes scene)
        {
            if (scene != GameScenes.MAINMENU)
                return;
            GameEvents.onLevelWasLoadedGUIReady.Remove(WarmAtMenu);
            Debug.Log("[KOE Part Residency] Menu ready deferred parts=" + session.Parts.PendingCount +
                      " models=" + (session.Models?.PendingCount ?? 0) +
                      " DDS=" + (session.Textures?.PendingCount ?? 0));
            if (warmFiles != null && warmFiles.Length != 0)
                warmup.Request(warmFiles, 128L * 1024 * 1024);
            warmFiles = null;
        }

        void OnDestroy()
        {
            GameEvents.onLevelWasLoadedGUIReady.Remove(WarmAtMenu);
            GameEvents.onLevelWasLoadedGUIReady.Remove(RetireEditorThumbnails);
            warmup?.Dispose();
        }

        void RetireEditorThumbnails(GameScenes scene)
        {
            if (scene == GameScenes.EDITOR)
            {
                enteredEditor = true;
                return;
            }
            if (!enteredEditor || GameDatabase.Instance == null) return;
            enteredEditor = false;
            palette.ClearThumbnailCache();
            int retired = session.Textures?.RearmUnusedThumbnails(GameDatabase.Instance) ?? 0;
            if (retired != 0) Debug.Log("[KOE Part Residency] Retired editor thumbnails=" + retired);
        }
    }

    internal sealed class PartResidencySession
    {
        internal readonly StockModelAdmission Models;
        internal readonly StockTextureAdmission Textures;
        internal readonly StockPartCompiler Parts;
        internal readonly StockInteriorAdmission Interiors;

        internal PartResidencySession(Harmony harmony, PartResidencyProfile profile, string gameData, MonoBehaviour host)
        {
            Interiors = StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024
                ? new StockInteriorAdmission(harmony, gameData) : null;
            if (Interiors != null)
                StockModelStorage.ScopeStockImport(harmony);
            if (profile.model_urls.Length != 0 || Interiors != null)
            {
                var urls = new List<string>(profile.model_urls);
                if (Interiors != null) urls.AddRange(Interiors.ModelUrls);
                Models = new StockModelAdmission(harmony, urls);
            }
            if (profile.dds_urls.Length != 0 || profile.texture_urls.Length != 0 || Interiors != null)
            {
                var urls = new List<string>(profile.dds_urls);
                urls.AddRange(profile.texture_urls);
                if (Interiors != null) urls.AddRange(Interiors.TextureUrls);
                Textures = new StockTextureAdmission(harmony, urls, deferThumbnails: true);
            }
            Parts = new StockPartCompiler(harmony, profile.part_ids, profile.part_signatures);
            new EditorCraftDemand(harmony, Parts, host);
            new SavePartDemand(harmony, Parts, host);
            if (profile.asset_claims.Length != 0)
                new PartResidencyLifetime(this, profile, host);
        }
    }
}
