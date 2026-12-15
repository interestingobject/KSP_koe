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
    private const int Initial = 128;
    private const int Growth = 64;
    private const int Reserve = 128;
    private const int ExtraBeforeTrim = 96;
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

    private IEnumerator RetireUnused()
    {
        var interval = new WaitForSecondsRealtime(2);
        var timer = new Stopwatch();
        int excessChecks = 0;
        while (true)
        {
            yield return interval;
            var owner = pool;
            if (owner == null || unassigned(owner) <= Reserve + ExtraBeforeTrim)
            {
                excessChecks = 0;
                continue;
            }

            // Camera movement and body transitions can briefly return most tiles.
            if (++excessChecks < 4)
                continue;

            excessChecks = 0;
            int retired = 0;
            double peak = 0;
            var free = available(owner);
            bool blocked = false;
            while (!blocked && owner != null && ReferenceEquals(owner, pool) &&
                   free != null && ReferenceEquals(free, available(owner)) &&
                   free.Count == unassigned(owner) && free.Count > Reserve + Growth)
            {
                timer.Restart();
                for (int i = 0; i < 32 && free.Count > Reserve && timer.Elapsed.TotalMilliseconds < 1; ++i)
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
