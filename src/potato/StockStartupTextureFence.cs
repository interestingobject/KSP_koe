using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;
using UnityEngine.Rendering;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockStartupTextureFence : MonoBehaviour
{
    private const int Pending = unchecked((int)0x8000000A);
    private const int TrimTextureCacheAndDriver = 2;
    private const int InstallStatus = 0, TrimStatus = 1, ReleasedTextures = 3;
    private const int DriverBeforeMiB = 18, DriverAfterMiB = 19;
    private static readonly Guid StockAssembly = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");
    private static StockStartupTextureFence active;

    private readonly int[] stats = new int[27];
    private Harmony harmony;
    private FieldInfo loadersField;
    private ReadStats read;
    private IntPtr callback;
    private float deadline;
    private int nextRequestFrame, releaseFrame = -1;

    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandleW(string name);
    [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr RenderEvent();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ReadStats([Out] int[] stats, int capacity);

    private void Awake()
    {
        if (!StartupOptions.PotatoModeEnabled || !StartupOptions.Enabled("loading") ||
            Application.platform != RuntimePlatform.WindowsPlayer ||
            SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 ||
            typeof(LoadingScreen).Module.ModuleVersionId != StockAssembly)
        {
            Destroy(this);
            return;
        }

        try
        {
            loadersField = AccessTools.DeclaredField(typeof(LoadingScreen), "loaders");
            Type expansions = typeof(LoadingSystem).Assembly.GetType("Expansions.ExpansionsLoader");
            MethodInfo ready = expansions == null ? null : AccessTools.DeclaredMethod(expansions, "IsReady", Type.EmptyTypes);
            if (loadersField == null || ready == null || ready.ReturnType != typeof(bool))
                throw new MissingMemberException("stock final loading phase");
            harmony = new Harmony("koe.potato.startup-texture-fence");
            harmony.Patch(ready, postfix: new HarmonyMethod(typeof(StockStartupTextureFence), nameof(BeforeWorldLoad)));
            active = this;
        }
        catch (Exception error)
        {
            Debug.LogWarning("[KOE Potato Mode] Startup texture fence unavailable: " + error.GetBaseException().Message);
            Destroy(this);
        }
    }

    private static void BeforeWorldLoad(LoadingSystem __instance, ref bool __result)
    {
        var fence = active;
        if (!__result || fence == null || HighLogic.LoadedScene != GameScenes.LOADING) return;
        try { __result = fence.CanLoadWorld(__instance); }
        catch (Exception error)
        {
            Debug.LogWarning("[KOE Potato Mode] Startup texture fence released: " + error.GetBaseException().Message);
            fence.Complete();
        }
    }

    private bool CanLoadWorld(LoadingSystem finalLoader)
    {
        if (callback == IntPtr.Zero)
        {
            var loading = FindObjectOfType<LoadingScreen>();
            var loaders = loading == null ? null : loadersField.GetValue(loading) as List<LoadingSystem>;
            if (loaders == null || loaders.Count == 0 || loaders[loaders.Count - 1] != finalLoader)
                return Complete();

            IntPtr module = GetModuleHandleW("SoeTextureCacheD3D11.dll");
            if (module == IntPtr.Zero) return Complete();
            IntPtr renderAddress = GetProcAddress(module, "SoeStockTextureCacheEvent");
            IntPtr readAddress = GetProcAddress(module, "SoeReadStockTextureCache");
            if (renderAddress == IntPtr.Zero || readAddress == IntPtr.Zero) return Complete();
            callback = Marshal.GetDelegateForFunctionPointer<RenderEvent>(renderAddress)();
            if (callback == IntPtr.Zero) return Complete();
            read = Marshal.GetDelegateForFunctionPointer<ReadStats>(readAddress);
            deadline = Time.realtimeSinceStartup + 2f;
        }

        if (Time.realtimeSinceStartup >= deadline || read(stats, stats.Length) < 0 ||
            (stats[InstallStatus] < 0 && stats[InstallStatus] != Pending))
            return Complete();

        int frame = Time.frameCount;
        if (stats[TrimStatus] == Pending)
        {
            if (stats[InstallStatus] == 0 && frame >= nextRequestFrame)
            {
                GL.IssuePluginEvent(callback, TrimTextureCacheAndDriver);
                nextRequestFrame = frame + 4;
            }
            return false;
        }

        if (releaseFrame < 0) releaseFrame = frame + 2;
        if (frame < releaseFrame) return false;
        Debug.Log($"[KOE Potato Mode] Database textures retired before stock world load: " +
                  $"{stats[ReleasedTextures]} released, {stats[DriverBeforeMiB]} to {stats[DriverAfterMiB]} MiB local VRAM");
        return Complete();
    }

    private bool Complete()
    {
        active = null;
        Destroy(this);
        return true;
    }

    private void OnDestroy()
    {
        if (active == this) active = null;
        if (harmony != null) harmony.UnpatchAll(harmony.Id);
    }
}
