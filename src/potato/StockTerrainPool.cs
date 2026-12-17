using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockTerrainPool : MonoBehaviour
{
    private const string Owner = "koe.potato.terrain-pool";
    private static bool TightBudget => StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024;
    private static int Initial => TightBudget ? 64 : 128;
    private static int Growth => Initial / 2;
    private static PQSCache pool;

    private AccessTools.FieldRef<PQSCache, Stack<PQ>> available;
    private AccessTools.FieldRef<PQSCache, int> unassigned;
    private AccessTools.FieldRef<PQSCache, int> total;
    private AccessTools.FieldRef<PQ, Mesh> mesh;

    private void Awake()
    {
        if (!StartupOptions.PotatoModeEnabled || typeof(PQSCache).Assembly.ManifestModule.ModuleVersionId !=
            new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
        {
            Destroy(this);
            return;
        }

        var harmony = new Harmony(Owner);
        try
        {
            available = AccessTools.FieldRefAccess<PQSCache, Stack<PQ>>("cachePQUnassigned");
            unassigned = AccessTools.FieldRefAccess<PQSCache, int>("cachePQUnassignedCount");
            total = AccessTools.FieldRefAccess<PQSCache, int>("cachePQTotalCount");
            mesh = AccessTools.FieldRefAccess<PQ, Mesh>("mesh");
            var create = AccessTools.DeclaredMethod(typeof(PQSCache), "CreateCache", Type.EmptyTypes);
            harmony.Patch(create,
                prefix: new HarmonyMethod(typeof(StockTerrainPool), nameof(BeforeCreate)));
            DontDestroyOnLoad(gameObject);
            StartCoroutine(RetireUnused());
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogWarning("[KOE Potato Mode] Terrain pool unavailable: " + error.GetBaseException().Message);
            Destroy(this);
        }
    }

    public static void BeforeCreate(PQSCache __instance, ref int ___cachePQInitialCount,
                                    ref int ___cachePQIncreasePerFrame)
    {
        ___cachePQInitialCount = Math.Min(Initial, ___cachePQInitialCount);
        ___cachePQIncreasePerFrame = Math.Min(Growth, ___cachePQIncreasePerFrame);
        pool = __instance;
        Debug.Log("[KOE Potato Mode] Terrain pool starts at " + ___cachePQInitialCount +
                  ", grows by " + ___cachePQIncreasePerFrame);
    }

    private static int CurrentReserve()
    {
        var scene = HighLogic.LoadedScene;
        return TightBudget && (scene == GameScenes.MAINMENU || scene == GameScenes.EDITOR) ? 0 : Growth;
    }

    private IEnumerator RetireUnused()
    {
        var interval = new WaitForSecondsRealtime(1);
        var timer = new Stopwatch();
        int excessChecks = 0;
        while (true)
        {
            yield return interval;
            var owner = pool;
            int reserve = CurrentReserve();
            int threshold = reserve == 0 ? 0 : reserve + Growth;
            if (owner == null || unassigned(owner) <= threshold)
            {
                excessChecks = 0;
                continue;
            }

            // Camera movement and body transitions can briefly return most tiles.
            if (++excessChecks < 2)
                continue;

            excessChecks = 0;
            int retired = 0;
            double peak = 0;
            var free = available(owner);
            bool blocked = false;
            while (!blocked && owner != null && ReferenceEquals(owner, pool) &&
                   free != null && ReferenceEquals(free, available(owner)) &&
                   free.Count == unassigned(owner) && free.Count > CurrentReserve())
            {
                reserve = CurrentReserve();
                timer.Restart();
                for (int i = 0; i < 32 && free.Count > reserve && timer.Elapsed.TotalMilliseconds < 1; ++i)
                {
                    var tile = free.Peek();
                    if (tile == null || tile.gameObject.activeSelf || tile.transform.parent != owner.transform)
                    {
                        blocked = true;
                        break;
                    }
                    var geometry = mesh(tile);
                    if (geometry == null)
                    {
                        blocked = true;
                        break;
                    }

                    free.Pop();
                    --unassigned(owner);
                    --total(owner);
                    Object.Destroy(geometry);
                    Object.Destroy(tile.gameObject);
                    ++retired;
                }
                peak = Math.Max(peak, timer.Elapsed.TotalMilliseconds);
                if (!blocked)
                    yield return null;
            }

            if (retired != 0)
                Debug.Log("[KOE Potato Mode] Terrain tiles released=" + retired + ", peak scheduling ms=" +
                          peak.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
