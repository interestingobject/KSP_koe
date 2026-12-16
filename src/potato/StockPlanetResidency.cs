using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;
using Object = UnityEngine.Object;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockPlanetResidency : MonoBehaviour
{
    private const string Owner = "koe.potato.planet-residency";
    private static readonly Guid ReviewedStock = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");
    private static readonly FieldInfo Controller = AccessTools.DeclaredField(typeof(CelestialBody), "pqsController");
    private static readonly FieldInfo Prefab = AccessTools.DeclaredField(typeof(PSystemBody), "pqsVersion");
    private static StockPlanetResidency current;

    // Stock physics, surface queries, flight transitions and mission rendering require a live PQS.
    private static readonly (int Token, int Reads)[] TerrainReaders = {
        (0x06000F09, 3), // FlightDriver.Start
        (0x06001A1E, 3), // CelestialBody.TerrainAltitude
        (0x06001C93, 2), // LaunchSite.GetWorldPos
        (0x0600331A, 1), (0x06003336, 2), (0x0600333E, 1), // PQS colliders
        (0x06003661, 2), // ScaledSpaceFader.Update, current body only
        (0x06003703, 2), // FlightGlobals.SetVesselPosition
        (0x060037EA, 3), // TimeWarp.getMaxOnRailsRateIdx
        (0x0600380C, 2), (0x06003847, 3), (0x06003866, 2), (0x06003867, 1),
        (0x06003870, 1), (0x06003871, 2), (0x06003879, 3), // Vessel surface interaction
        (0x06005834, 3), // FinePrint terrain altitude
        (0x0600B551, 2), // Contract vessel construction
        (0x0600BCA9, 2), // Mission vessel construction
        (0x060095C4, 1), (0x06009602, 1), (0x06009623, 2), (0x06009624, 2),
        (0x06009625, 2), (0x06009683, 3), (0x06009687, 1), (0x06009688, 1),
        (0x06009689, 1), (0x0600968C, 1), (0x0600BD71, 1), // Mission editor surface and input
        (0x06009DE1, 2), (0x06009DEF, 2), (0x06009DF3, 1), (0x06009E01, 2),
        (0x06009ED8, 1) // Mission surface spawning and launch sites
    };

    // These stock paths consult presence or immutable prefab metadata without activating terrain.
    private static readonly (int Token, int Reads)[] DescriptorReaders = {
        (0x06005826, 2), // FinePrint.GetHighestPeak
        (0x060085CF, 1), // Debug position UI
        (0x06008FD9, 1), (0x06008FEA, 1), (0x06009032, 1) // Mission body selectors
    };

    private sealed class Terrain
    {
        internal readonly string BodyName;
        internal readonly PQS Prefab;
        internal CelestialBody Body;
        internal float LastDemand;
        internal bool Transitioning;

        internal Terrain(PSystemBody source)
        {
            BodyName = source.celestialBody.bodyName;
            Prefab = source.pqsVersion;
        }
    }

    private readonly Harmony harmony = new Harmony(Owner);
    private readonly Dictionary<int, Terrain> terrains = new Dictionary<int, Terrain>();
    private bool reported;

    private void Awake()
    {
        if (StartupOptions.ActivePotatoProfile != PotatoProfile.V256R1024 || current != null ||
            typeof(PSystemManager).Module.ModuleVersionId != ReviewedStock || !UsesStockWorld())
        {
            Destroy(this);
            return;
        }
        try
        {
            var module = typeof(CelestialBody).Module;
            foreach (var reader in TerrainReaders)
                PatchReader(module, reader.Token, reader.Reads, nameof(DemandTerrain));
            foreach (var reader in DescriptorReaders)
                PatchReader(module, reader.Token, reader.Reads, nameof(ReadTerrainDescriptor));
            var spawn = AccessTools.DeclaredMethod(typeof(PSystemManager), "SpawnBody",
                new[] { typeof(CelestialBody), typeof(PSystemBody) });
            harmony.Patch(spawn, transpiler: Hook(nameof(DeferClone)));
            current = this;
            DontDestroyOnLoad(gameObject);
            StartCoroutine(RetireTerrain());
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogWarning("[KOE Potato Mode] Stock planetary residency unavailable: " + error.GetBaseException().Message);
            Destroy(this);
        }
    }

    private static bool UsesStockWorld()
    {
        foreach (string path in Directory.EnumerateDirectories(Path.Combine(KSPUtil.ApplicationRootPath, "GameData")))
        {
            string name = Path.GetFileName(path);
            if (name != "Squad" && name != "KerbalOverEngineering" && name != "000_Harmony") return false;
        }
        return true;
    }

    private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(StockPlanetResidency), name);

    private void PatchReader(Module module, int token, int reads, string replacement)
    {
        var method = module.ResolveMethod(token);
        int found = 0;
        foreach (var instruction in PatchProcessor.GetOriginalInstructions(method))
            if (instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, Controller)) ++found;
        if (found != reads) throw new MissingFieldException(method.ToString(), "pqsController");
        harmony.Patch(method, transpiler: Hook(replacement == nameof(DemandTerrain)
            ? nameof(RouteTerrainRead) : nameof(RouteDescriptorRead)));
    }

    private static IEnumerable<CodeInstruction> DeferClone(IEnumerable<CodeInstruction> source)
    {
        int found = 0;
        var capture = AccessTools.DeclaredMethod(typeof(StockPlanetResidency), nameof(CaptureTerrain));
        foreach (var instruction in source)
        {
            if (instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, Prefab) && ++found == 1)
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = capture;
            }
            yield return instruction;
        }
        if (found != 2) throw new InvalidDataException("Unexpected stock PQS spawn contract");
    }

    private static IEnumerable<CodeInstruction> RouteTerrainRead(IEnumerable<CodeInstruction> source) =>
        ReplaceReads(source, nameof(DemandTerrain));

    private static IEnumerable<CodeInstruction> RouteDescriptorRead(IEnumerable<CodeInstruction> source) =>
        ReplaceReads(source, nameof(ReadTerrainDescriptor));

    private static IEnumerable<CodeInstruction> ReplaceReads(IEnumerable<CodeInstruction> source, string read)
    {
        var hook = AccessTools.DeclaredMethod(typeof(StockPlanetResidency), read);
        foreach (var instruction in source)
        {
            if (instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, Controller))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = hook;
            }
            yield return instruction;
        }
    }

    private static PQS CaptureTerrain(PSystemBody source)
    {
        var owner = current;
        var prefab = source.pqsVersion;
        if (owner == null || prefab == null || source.celestialBody == null || source.celestialBody.isHomeWorld ||
            source.celestialBody.pqsController != null || HighLogic.LoadedScene != GameScenes.LOADING)
            return prefab;
        owner.terrains[source.flightGlobalsIndex] = new Terrain(source);
        return null;
    }

    private static PQS ReadTerrainDescriptor(CelestialBody body)
    {
        var terrain = body.pqsController;
        return terrain != null ? terrain : current?.Find(body)?.Prefab;
    }

    private static PQS DemandTerrain(CelestialBody body)
    {
        var terrain = body.pqsController;
        if (terrain != null && FlightGlobals.currentMainBody == body) return terrain;
        var record = current?.Find(body);
        if (record == null) return terrain;
        record.LastDemand = Time.realtimeSinceStartup;
        if (terrain != null || record.Transitioning) return terrain;

        record.Transitioning = true;
        PQS clone = null;
        try
        {
            var cameraTarget = FlightCamera.fetch.transform;
            clone = Object.Instantiate(record.Prefab);
            clone.name = body.bodyName;
            clone.transform.SetParent(body.transform);
            clone.transform.localPosition = Vector3.zero;
            clone.transform.localRotation = Quaternion.identity;
            clone.isAlive = false;
            clone.SetTarget(cameraTarget);
            clone.SetSecondaryTarget(cameraTarget);
            clone.PrecisePosition = body.position;
            foreach (var modifier in clone.GetComponentsInChildren<PQSMod_AltitudeUV>())
                modifier.oceanDepth = body.oceanFogPQSDepth;
            body.pqsSurfaceObjects = clone.GetComponentsInChildren<PQSSurfaceObject>(true);
            body.pqsController = clone;
            record.Body = body;
            Debug.Log("[KOE Potato Mode] Materialized stock terrain for " + body.bodyName);
            return clone;
        }
        catch
        {
            if (clone != null) Object.DestroyImmediate(clone.gameObject);
            throw;
        }
        finally { record.Transitioning = false; }
    }

    private Terrain Find(CelestialBody body)
    {
        return terrains.TryGetValue(body.flightGlobalsIndex, out var entry) && entry.BodyName == body.bodyName ? entry : null;
    }

    private IEnumerator RetireTerrain()
    {
        var interval = new WaitForSecondsRealtime(2);
        while (current == this)
        {
            yield return interval;
            if (HighLogic.LoadedScene == GameScenes.LOADING) continue;
            if (!reported)
            {
                Debug.Log("[KOE Potato Mode] Deferred stock terrain bodies=" + terrains.Count);
                reported = true;
            }
            var loaded = FlightGlobals.VesselsLoaded;
            if (loaded == null) continue;
            float now = Time.realtimeSinceStartup;
            foreach (var entry in terrains.Values)
            {
                var body = entry.Body;
                if (entry.Transitioning || body == null || body == FlightGlobals.currentMainBody || now - entry.LastDemand < 6f)
                    continue;
                var clone = body.pqsController;
                if (clone == null || Busy(clone) || loaded.Exists(vessel => vessel != null && vessel.mainBody == body)) continue;
                entry.Transitioning = true;
                try
                {
                    Object.DestroyImmediate(clone.gameObject);
                    body.pqsController = null;
                    body.pqsSurfaceObjects = Array.Empty<PQSSurfaceObject>();
                    entry.Body = null;
                    Debug.Log("[KOE Potato Mode] Retired stock terrain for " + body.bodyName);
                }
                finally { entry.Transitioning = false; }
            }
        }
    }

    private static bool Busy(PQS sphere)
    {
        if (sphere.isActive || sphere.isBuildingMaps) return true;
        var children = sphere.ChildSpheres;
        if (children != null)
            foreach (var child in children)
                if (child != null && Busy(child)) return true;
        return false;
    }

    private void OnDestroy()
    {
        if (current != this) return;
        current = null;
        harmony.UnpatchAll(Owner);
    }
}
