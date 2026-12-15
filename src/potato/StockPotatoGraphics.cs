using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockPotatoGraphics : MonoBehaviour
{
    private const string Owner = "koe.potato.graphics-budget";
    private static Limit[] limits;
    private bool subscribed;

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
        if (!StartupOptions.PotatoModeEnabled || typeof(GameSettings).Module.ModuleVersionId !=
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
            harmony.Patch(AccessTools.DeclaredMethod(typeof(GameSettings), nameof(GameSettings.ApplySettings)),
                          prefix: Hook(nameof(ApplyLimits)), postfix: Hook(nameof(ApplyMipLimit)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(GameSettings), nameof(GameSettings.SaveSettings)),
                          prefix: Hook(nameof(BeforeSave)), finalizer: Hook(nameof(AfterSave)));
            ApplyDisplay();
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
        DontDestroyOnLoad(gameObject);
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
        if (subscribed) GameEvents.onGameSceneLoadRequested.Remove(BeforeScene);
    }

    public static void ApplyMipLimit()
    {
        QualitySettings.masterTextureLimit = Math.Max(4, QualitySettings.masterTextureLimit);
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

    public static void ApplyLimits()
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
            double scale = Math.Min(1, Math.Min(1024.0 / width, 576.0 / height));
            limits[0].Effective = Math.Max(1, (int)Math.Round(width * scale));
            limits[1].Effective = Math.Max(1, (int)Math.Round(height * scale));
        }
        foreach (var limit in limits) limit.Field.SetValue(null, limit.Effective);
    }

    public static void BeforeSave(out object[] __state)
    {
        __state = new object[limits.Length];
        for (int i = 0; i < limits.Length; ++i)
        {
            var limit = limits[i];
            object current = limit.Field.GetValue(null);
            __state[i] = current;
            if (Equals(current, limit.Effective)) limit.Field.SetValue(null, limit.Preference);
        }
    }

    public static void AfterSave(object[] __state)
    {
        if (__state == null) return;
        for (int i = 0; i < limits.Length; ++i) limits[i].Field.SetValue(null, __state[i]);
    }
}
