using System;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class ScattererEvaPortrait : MonoBehaviour
    {
        private const string Owner = "koe.scatterer.eva-portrait";

        private void Awake()
        {
            try
            {
                var type = AccessTools.TypeByName("Scatterer.ScatteringCommandBuffer");
                if (type == null || type.Assembly.GetName().Version != new Version(0, 878, 0, 0))
                    return;

                var render = AccessTools.DeclaredMethod(type, "EnableForThisFrame", Type.EmptyTypes);
                var camera = AccessTools.DeclaredField(type, "targetCamera");
                if (render == null || render.IsStatic || render.ReturnType != typeof(void) ||
                    camera == null || camera.IsStatic || camera.FieldType != typeof(Camera))
                    return;

                var prefix = AccessTools.DeclaredMethod(typeof(ScattererEvaPortrait), "AllowScattering");
                new Harmony(Owner).Patch(render, prefix: new HarmonyMethod(prefix));
                Debug.Log("[KOE Scatterer] Screen-space scattering excluded from EVA portrait cameras.");
            }
            catch (Exception error)
            {
                Debug.LogWarning("[KOE Scatterer] EVA portrait fix unavailable: " + error.Message);
            }
            finally
            {
                Destroy(this);
            }
        }

        private static bool AllowScattering(Camera ___targetCamera)
        {
            var vessel = FlightGlobals.ActiveVessel;
            if (vessel == null || !vessel.isEVA || ___targetCamera == null)
                return true;

            var eva = vessel.evaController;
            return eva == null || (___targetCamera != eva.kerbalCam00 &&
                ___targetCamera != eva.kerbalCam01 && ___targetCamera != eva.kerbalCamAtmos &&
                ___targetCamera != eva.kerbalCamSkyBox && ___targetCamera != eva.kerbalPortraitCamera);
        }
    }
}
