using System;
using System.Collections;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockLegendaryGpuRetirement : MonoBehaviour
{
    private CelestialBody previous;
    private bool supported;

    [DllImport("KoeStockAssetRedirect.dll", ExactSpelling = true)]
    private static extern int KoeTrimStockSceneDevice(IntPtr texture);

    private void Awake()
    {
        supported = Environment.GetEnvironmentVariable("KOE_LEGENDARY_PREBOOT_SHADERS") == "1" &&
            SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11;
        if (!supported)
        {
            Destroy(this);
            return;
        }
        StartCoroutine(WatchFlightBody());
        DontDestroyOnLoad(gameObject);
    }

    private IEnumerator WatchFlightBody()
    {
        var interval = new WaitForSecondsRealtime(.2f);
        while (supported)
        {
            yield return interval;
            var body = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel?.mainBody : null;
            if (body == previous) continue;
            previous = body;
            if (body == null) continue;
            // Planet residency releases its old texture after Unity destroys the external texture.
            yield return new WaitForEndOfFrame();
            yield return interval;
            if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel?.mainBody == body)
                Trim();
        }
    }

    private void Trim()
    {
        try
        {
            if (KoeTrimStockSceneDevice(Texture2D.blackTexture.GetNativeTexturePtr()) == 0) return;
            supported = false;
        }
        catch (Exception error)
        {
            supported = false;
            Debug.LogWarning("[KOE Potato Mode] Orbit GPU retirement unavailable: " + error.GetBaseException().Message);
        }
    }
}
