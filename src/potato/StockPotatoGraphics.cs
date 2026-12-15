using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockPotatoGraphics : MonoBehaviour
{
    private const string Owner = "koe.potato.graphics-budget";
    private static Limit[] limits;
    private static bool controlsBootProfile;
    private static PotatoProfile bootProfile;
    private bool subscribed;

    private static string PreferencesPath => Path.Combine(KSPUtil.ApplicationRootPath,
        "GameData/KerbalOverEngineering/PluginData/potato-graphics-user.cfg");

    private sealed class Limit
    {
        internal readonly FieldInfo Field;
        internal readonly Func<object, object> Clamp;
        internal object Preference, Effective;

        internal Limit(string name, Func<object, object> clamp)
        {
            Field = AccessTools.DeclaredField(typeof(GameSettings), name);
            if (Field == null || !Field.IsStatic) throw new MissingFieldException(typeof(GameSettings).Name, name);
            Clamp = clamp;
            Preference = Field.GetValue(null);
        }
    }

    private void Awake()
    {
        if (typeof(GameSettings).Module.ModuleVersionId !=
            new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
        {
            Destroy(this);
            return;
        }

        var harmony = new Harmony(Owner);
        try
        {
            limits = new[] {
                new Limit(nameof(GameSettings.SCREEN_RESOLUTION_WIDTH), Keep),
                new Limit(nameof(GameSettings.SCREEN_RESOLUTION_HEIGHT), Keep),
                new Limit(nameof(GameSettings.QUALITY_PRESET), value => 0),
                new Limit(nameof(GameSettings.ANTI_ALIASING), value => 0),
                new Limit(nameof(GameSettings.LIGHT_QUALITY), value => Math.Min((int)value, 1)),
                new Limit(nameof(GameSettings.SHADOWS_QUALITY), value => 0),
                new Limit(nameof(GameSettings.TEXTURE_QUALITY), value => Math.Max((int)value, 3)),
                new Limit(nameof(GameSettings.CELESTIAL_BODIES_CAST_SHADOWS), value => false),
                new Limit(nameof(GameSettings.PLANET_SCATTER), value => false),
                new Limit(nameof(GameSettings.SURFACE_FX), value => false),
                new Limit(nameof(GameSettings.AERO_FX_QUALITY), value => 0),
                new Limit(nameof(GameSettings.REFLECTION_PROBE_REFRESH_MODE), value => 0),
                new Limit(nameof(GameSettings.REFLECTION_PROBE_TEXTURE_RESOLUTION), value => Math.Min((int)value, 1)),
                new Limit(nameof(GameSettings.TERRAIN_SHADER_QUALITY), value => 0),
            };
            harmony.Patch(AccessTools.DeclaredMethod(typeof(GameSettings), nameof(GameSettings.SaveSettings)),
                          prefix: Hook(nameof(BeforeSave)), finalizer: Hook(nameof(AfterSave)));
            bootProfile = StartupOptions.ActivePotatoProfile;
            controlsBootProfile = bootProfile != PotatoProfile.Off;
            if (controlsBootProfile)
            {
                harmony.Patch(AccessTools.DeclaredMethod(typeof(GameSettings), nameof(GameSettings.ApplySettings)),
                              prefix: Hook(nameof(ApplyLimits)), postfix: Hook(nameof(ApplyMipLimit)));
                ApplyDisplay();
            }
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(Owner);
            if (limits != null)
                foreach (var limit in limits) limit.Field.SetValue(null, limit.Preference);
            Debug.LogWarning("[KOE Potato Mode] Graphics limits unavailable: " + error.GetBaseException());
            Destroy(this);
            return;
        }
        StartupOptions.PotatoBootProfileChanged += SaveBootGraphics;
        DontDestroyOnLoad(gameObject);
        if (bootProfile == PotatoProfile.Off) return;
        try
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PQSCache.PQSGlobalPresetList),
                          nameof(PQSCache.PQSGlobalPresetList.GetPreset), new[] { typeof(string) }),
                          prefix: Hook(nameof(SelectLowTerrain)));
        }
        catch (Exception error)
        {
            Debug.LogWarning("[KOE Potato Mode] Low terrain selection unavailable: " + error.GetBaseException());
        }
        StartCoroutine(ApplyAfterStartup());
    }

    private static HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(StockPotatoGraphics), method);
    private static object Keep(object value) => value;

    private IEnumerator ApplyAfterStartup()
    {
        while (HighLogic.LoadedScene != GameScenes.MAINMENU)
            yield return null;
        ApplyDisplay();
        if (GameEvents.onGameSceneLoadRequested != null)
        {
            GameEvents.onGameSceneLoadRequested.Add(BeforeScene);
            subscribed = true;
        }
    }

    private static void ApplyDisplay()
    {
        ApplyLimits();
        QualitySettings.antiAliasing = 0;
        ApplyMipLimit();
        int width = GameSettings.SCREEN_RESOLUTION_WIDTH, height = GameSettings.SCREEN_RESOLUTION_HEIGHT;
        if (width > 0 && height > 0 && (Screen.width != width || Screen.height != height))
            Screen.SetResolution(width, height, Screen.fullScreen);
    }

    private void OnDestroy()
    {
        StartupOptions.PotatoBootProfileChanged -= SaveBootGraphics;
        if (subscribed) GameEvents.onGameSceneLoadRequested.Remove(BeforeScene);
    }

    public static void ApplyMipLimit()
    {
        int minimum = StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024 ? 5 : 4;
        QualitySettings.masterTextureLimit = Math.Max(minimum, QualitySettings.masterTextureLimit);
    }

    private void BeforeScene(GameScenes _) => ApplyMipLimit();

    public static bool SelectLowTerrain(PQSCache.PQSGlobalPresetList __instance, string __0,
                                        ref PQSCache.PQSSpherePreset __result)
    {
        if (__instance.preset == "Low") return true;
        foreach (var preset in __instance.presets)
        {
            if (preset.name != "Low") continue;
            foreach (var sphere in preset.spherePresets)
            {
                if (sphere.name != __0) continue;
                __result = sphere;
                return false;
            }
            break;
        }
        return true;
    }

    public static void ApplyLimits() => ApplyProfile(StartupOptions.ActivePotatoProfile);

    private static void ApplyProfile(PotatoProfile profile)
    {
        foreach (var limit in limits)
        {
            object current = limit.Field.GetValue(null);
            if (!Equals(current, limit.Effective)) limit.Preference = current;
            limit.Effective = limit.Clamp(limit.Preference);
        }

        int width = (int)limits[0].Preference, height = (int)limits[1].Preference;
        if (width > 0 && height > 0)
        {
            bool lower = profile == PotatoProfile.V256R1024;
            double limitWidth = lower ? 640 : 1024;
            double limitHeight = lower ? 360 : 576;
            double scale = Math.Min(1, Math.Min(limitWidth / width, limitHeight / height));
            limits[0].Effective = Math.Max(1, (int)Math.Round(width * scale));
            limits[1].Effective = Math.Max(1, (int)Math.Round(height * scale));
        }
        foreach (var limit in limits) limit.Field.SetValue(null, limit.Effective);
    }

    private sealed class SaveState
    {
        internal readonly object[] Fields = new object[limits.Length];
        internal readonly PQSCache.PQSGlobalPresetList Terrain = PQSCache.PresetList;
        internal string TerrainName;
        internal int TerrainIndex;
    }

    private void SaveBootGraphics(PotatoProfile requested)
    {
        if (requested != PotatoProfile.Off && bootProfile == PotatoProfile.Off &&
            (!StartupOptions.PotatoModeEnabled || !File.Exists(PreferencesPath)))
        {
            var backup = new ConfigNode();
            foreach (var limit in limits)
                backup.AddValue(limit.Field.Name, Convert.ToString(limit.Field.GetValue(null), CultureInfo.InvariantCulture));
            backup.AddValue("terrainPreset", PQSCache.PresetList?.preset ?? "");
            string path = PreferencesPath;
            string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                if (!backup.Save(pending)) throw new IOException("Unable to save the previous stock graphics settings.");
                if (File.Exists(path)) File.Replace(pending, path, null);
                else File.Move(pending, path);
            }
            finally
            {
                if (File.Exists(pending)) File.Delete(pending);
            }
        }
        var prior = bootProfile;
        bool controlled = controlsBootProfile;
        bootProfile = requested;
        controlsBootProfile = true;
        try { GameSettings.SaveSettings(); }
        catch
        {
            bootProfile = prior;
            controlsBootProfile = controlled;
            throw;
        }
    }

    private static void BeforeSave(out SaveState __state)
    {
        __state = controlsBootProfile ? new SaveState() : null;
        if (__state == null) return;
        for (int i = 0; i < limits.Length; ++i)
            __state.Fields[i] = limits[i].Field.GetValue(null);
        var terrain = __state.Terrain;
        if (terrain != null)
        {
            __state.TerrainName = terrain.preset;
            __state.TerrainIndex = terrain.presetIndex;
        }

        if (bootProfile != PotatoProfile.Off)
        {
            ApplyProfile(bootProfile);
            SelectSavedTerrain(terrain, "Low");
            return;
        }

        var backup = File.Exists(PreferencesPath) ? ConfigNode.Load(PreferencesPath) : null;
        foreach (var limit in limits)
        {
            string value = backup?.GetValue(limit.Field.Name);
            if (limit.Field.FieldType == typeof(int) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
                limit.Field.SetValue(null, number);
            else if (limit.Field.FieldType == typeof(bool) && bool.TryParse(value, out bool flag))
                limit.Field.SetValue(null, flag);
            else if (Equals(limit.Field.GetValue(null), limit.Effective))
                limit.Field.SetValue(null, limit.Preference);
        }
        SelectSavedTerrain(terrain, backup?.GetValue("terrainPreset"));
    }

    private static void SelectSavedTerrain(PQSCache.PQSGlobalPresetList terrain, string name)
    {
        if (terrain == null || string.IsNullOrEmpty(name)) return;
        int index = terrain.presets.FindIndex(item => item.name == name);
        if (index >= 0) terrain.SetPreset(index);
    }

    private static void AfterSave(SaveState __state)
    {
        if (__state == null) return;
        for (int i = 0; i < limits.Length; ++i) limits[i].Field.SetValue(null, __state.Fields[i]);
        if (__state.Terrain != null)
        {
            __state.Terrain.preset = __state.TerrainName;
            __state.Terrain.presetIndex = __state.TerrainIndex;
        }
    }
}
