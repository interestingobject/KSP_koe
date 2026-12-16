using System;
using System.Collections;
using System.Collections.Generic;
using Soe.Menu;
using UnityEngine;

namespace KoePartResidency
{
    internal sealed class PartResidencyLifetime
    {
        readonly PartResidencySession session;
        readonly MonoBehaviour host;
        readonly Dictionary<string, List<string>> byPart =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);
        readonly HashSet<string> compiled = new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> waiting = new HashSet<string>(StringComparer.Ordinal);
        readonly PartAssetDemand demand = new PartAssetDemand();
        readonly List<string> added = new List<string>();
        readonly List<string> released = new List<string>();
        bool returning;
        int sceneEpoch;

        internal PartResidencyLifetime(PartResidencySession session, PartResidencyProfile profile, MonoBehaviour host)
        {
            this.session = session;
            this.host = host;
            foreach (string row in profile.asset_claims)
            {
                int split = row.IndexOf('|');
                if (split <= 0 || split + 3 >= row.Length)
                    throw new InvalidOperationException("Invalid part asset ownership row");
                string part = row.Substring(0, split);
                if (!byPart.TryGetValue(part, out var assets))
                    byPart.Add(part, assets = new List<string>());
                assets.Add(row.Substring(split + 1));
            }
            session.Parts.PartCompiled += Retain;
            GameEvents.onLevelWasLoadedGUIReady.Add(SceneReady);
            GameEvents.onGameSceneLoadRequested.Add(SceneRequested);
        }

        void Retain(string part)
        {
            compiled.Add(part);
            if (!byPart.TryGetValue(part, out var assets))
                return;
            added.Clear();
            released.Clear();
            demand.Update(part, assets, added, released);
            foreach (string asset in added)
                waiting.Remove(asset);
        }

        void SceneRequested(GameScenes scene)
        {
            sceneEpoch++;
        }

        void SceneReady(GameScenes scene)
        {
            if (returning) return;
            if (scene == GameScenes.MAINMENU &&
                (compiled.Count != 0 || waiting.Count != 0 || session.Interiors?.HasResidentInteriors == true))
                host.StartCoroutine(Retire(sceneEpoch, scene));
            if (scene == GameScenes.FLIGHT && compiled.Count != 0 &&
                StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024 &&
                HighLogic.CurrentGame?.Mode == Game.Modes.SANDBOX)
                host.StartCoroutine(Retire(sceneEpoch, scene));
        }

        bool InScene(int epoch, GameScenes scene)
        {
            return sceneEpoch == epoch && HighLogic.LoadedScene == scene;
        }

        static HashSet<string> FlightRoots()
        {
            var vessels = FlightGlobals.Vessels;
            var saved = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (FlightGlobals.ActiveVessel == null || vessels == null || saved == null) return null;

            var roots = new HashSet<string>(StringComparer.Ordinal);
            foreach (var vessel in vessels)
            {
                if (vessel == null) continue;
                AddProtoRoots(vessel.protoVessel, roots);
                if (vessel.parts == null) continue;
                foreach (var part in vessel.parts)
                {
                    if (part == null) continue;
                    if (part.partInfo != null) roots.Add(part.partInfo.name);
                    foreach (PartModule module in part.Modules)
                        if (module is ModuleInventoryPart inventory && inventory.storedParts != null)
                            foreach (var cargo in inventory.storedParts.Values)
                            {
                                if (cargo == null) continue;
                                if (!string.IsNullOrEmpty(cargo.partName)) roots.Add(cargo.partName.Replace('_', '.'));
                                AddProtoPart(cargo.snapshot, roots);
                            }
                }
            }
            foreach (var vessel in saved) AddProtoRoots(vessel, roots);
            if (ShipConstruction.ShipConfig != null)
                roots.UnionWith(StockPartCompiler.CraftPartIds(ShipConstruction.ShipConfig));
            return roots;
        }

        static void AddProtoRoots(ProtoVessel vessel, HashSet<string> roots)
        {
            if (vessel?.protoPartSnapshots == null) return;
            foreach (var part in vessel.protoPartSnapshots)
                AddProtoPart(part, roots);
        }

        static void AddProtoPart(ProtoPartSnapshot part, HashSet<string> roots)
        {
            if (part == null) return;
            if (!string.IsNullOrEmpty(part.partName)) roots.Add(part.partName);
            if (part.modules == null) return;
            foreach (var module in part.modules)
                StockPartCompiler.AddStoredParts(module?.moduleValues, roots);
        }

        IEnumerator Retire(int epoch, GameScenes scene)
        {
            returning = true;
            try
            {
                yield return null;
                if (!InScene(epoch, scene))
                    yield break;
                bool atMenu = scene == GameScenes.MAINMENU;
                var flightRoots = atMenu ? null : FlightRoots();
                if (!atMenu && flightRoots == null) yield break;
                var parts = session.Parts.RetireUnused(compiled, flightRoots);
                int interiors = atMenu ? session.Interiors?.RetireUnusedPrefabs() ?? 0 : 0;
                foreach (string part in parts)
                {
                    compiled.Remove(part);
                    added.Clear();
                    released.Clear();
                    demand.Update(part, Array.Empty<string>(), added, released);
                    waiting.UnionWith(released);
                }
                yield return null;
                if (!InScene(epoch, scene))
                    yield break;
                int models = 0;
                var textures = new List<string>();
                if (atMenu) models += session.Interiors?.RearmModels(session.Models, textures) ?? 0;
                foreach (string texture in textures)
                    waiting.Add("T:" + texture);
                textures.Clear();
                foreach (string asset in new List<string>(waiting))
                {
                    if (!InScene(epoch, scene))
                        yield break;
                    if (demand.IsRetained(asset))
                        continue;
                    string url = asset.Substring(2);
                    if (asset.StartsWith("M:", StringComparison.Ordinal) && session.Models != null)
                    {
                        if (session.Models.IsPending(url) || session.Models.TryRearm(url))
                        {
                            waiting.Remove(asset);
                            models++;
                            if (models % 4 == 0)
                                yield return null;
                        }
                    }
                    else if (asset.StartsWith("T:", StringComparison.Ordinal))
                        textures.Add(url);
                }
                if (parts.Count != 0 || models != 0 || interiors != 0)
                    yield return Resources.UnloadUnusedAssets();
                if (!InScene(epoch, scene))
                    yield break;
                int releasedTextures = session.Textures?.RearmUnbound(GameDatabase.Instance, textures) ?? 0;
                foreach (string texture in textures)
                    if (session.Textures != null && session.Textures.IsPending(texture))
                        waiting.Remove("T:" + texture);
                Debug.Log("[KOE Part Residency] Retired prefabs=" + parts.Count +
                          " interiors=" + interiors + " models=" + models + " textures=" + releasedTextures +
                          " scene=" + scene);
            }
            finally
            {
                returning = false;
            }
        }
    }
}
