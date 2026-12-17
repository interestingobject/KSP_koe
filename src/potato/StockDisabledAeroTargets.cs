using System;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockDisabledAeroTargets : MonoBehaviour
{
    private const string Owner = "koe.potato.disabled-aero-targets";

    private void Awake()
    {
        if (StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024 &&
            typeof(FXCamera).Module.ModuleVersionId == new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
        {
            var harmony = new Harmony(Owner);
            try
            {
                Patch(harmony, typeof(FXCamera), nameof(BeforeTrail));
                Patch(harmony, typeof(FXDepthCamera), nameof(BeforeDepth));
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                Debug.LogWarning("[KOE Potato Mode] Aero target retirement unavailable: " + error.GetBaseException().Message);
            }
        }
        Destroy(this);
    }

    private static void Patch(Harmony harmony, Type target, string prefix)
    {
        var start = AccessTools.DeclaredMethod(target, "Start", Type.EmptyTypes);
        if (start?.ReturnType != typeof(void))
            throw new MissingMethodException(target.FullName, "Start");
        harmony.Patch(start, prefix: new HarmonyMethod(typeof(StockDisabledAeroTargets), prefix));
    }

    private static bool BeforeTrail(FXCamera __instance) =>
        GameSettings.AERO_FX_QUALITY > 0 || KeepDisabled(__instance, __instance.GetComponent<Camera>());

    private static bool BeforeDepth(FXDepthCamera __instance) =>
        GameSettings.AERO_FX_QUALITY > 0 || KeepDisabled(__instance, __instance.depthCamera);

    private static bool KeepDisabled(Behaviour effect, Camera camera)
    {
        if (camera == null || camera.gameObject != effect.gameObject)
            return true;
        camera.enabled = false;
        effect.enabled = false;
        Debug.Log("[KOE Potato Mode] Aero camera skipped at disabled quality: " + camera.name);
        return false;
    }
}
