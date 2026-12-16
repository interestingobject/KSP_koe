using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockSceneMemoryTransition : MonoBehaviour
{
    private const string Owner = "koe.potato.scene-memory-transition";
    private const string BufferScene = "loadingBuffer";
    private static bool changingScene;
    private static StockSceneMemoryTransition current;
    private const string StartupOwner = Owner + ".startup";
    private static bool trimAtTransition =
        Environment.GetEnvironmentVariable("KOE_POTATO_TRIM_TRANSITION_GPU") != "0";
    private static readonly bool asynchronousStartup =
        Environment.GetEnvironmentVariable("KOE_POTATO_ASYNC_STARTUP") != "0";
    private static readonly bool stagedSceneUploads =
        Environment.GetEnvironmentVariable("KOE_POTATO_ASYNC_SCENES") != "0";

    [DllImport("KoeStockAssetRedirect.dll", ExactSpelling = true)]
    private static extern int KoeTrimStockSceneDevice(IntPtr texture);

    private void Awake()
    {
        if (StartupOptions.ActivePotatoProfile != PotatoProfile.V256R1024 ||
            typeof(HighLogic).Module.ModuleVersionId != new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba") ||
            !Application.CanStreamedLevelBeLoaded(BufferScene))
        {
            Destroy(this);
            return;
        }

        var harmony = new Harmony(Owner);
        var method = AccessTools.DeclaredMethod(typeof(HighLogic), "bufferedLoad", new[] { typeof(int), typeof(bool) });
        try
        {
            if (method?.ReturnType == typeof(IEnumerator))
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(StockSceneMemoryTransition), nameof(BeforeLoad)));
        }
        catch (Exception error)
        {
            Debug.LogWarning("[KOE Potato Mode] Scene memory transition unavailable: " + error.GetBaseException().Message);
        }

        var startup = new Harmony(StartupOwner);
        try
        {
            var iterator = typeof(LoadingScreen).GetNestedType("<LoadSystems>d__11", BindingFlags.NonPublic);
            var move = iterator == null ? null : AccessTools.DeclaredMethod(iterator, "MoveNext", Type.EmptyTypes);
            var menu = AccessTools.DeclaredMethod(typeof(HighLogic), nameof(HighLogic.LoadScene), new[] { typeof(GameScenes) });
            if (move?.ReturnType != typeof(bool) || menu?.ReturnType != typeof(void))
                throw new MissingMethodException("stock startup scene transitions");
            var route = new HarmonyMethod(typeof(StockSceneMemoryTransition), nameof(RouteStartup));
            startup.Patch(move, transpiler: route);
            startup.Patch(menu, transpiler: route);
            if (asynchronousStartup) QualitySettings.asyncUploadPersistentBuffer = false;
            current = this;
            DontDestroyOnLoad(gameObject);
        }
        catch (Exception error)
        {
            startup.UnpatchAll(StartupOwner);
            Debug.LogWarning("[KOE Potato Mode] Startup scene memory transition unavailable: " + error.GetBaseException().Message);
            Destroy(this);
        }
    }

    private static IEnumerable<CodeInstruction> RouteStartup(IEnumerable<CodeInstruction> source)
    {
        var load = AccessTools.DeclaredMethod(typeof(SceneManager), "LoadScene", new[] { typeof(int) });
        var staged = AccessTools.DeclaredMethod(typeof(StockSceneMemoryTransition), nameof(LoadStartupScene));
        int matches = 0;
        foreach (var instruction in source)
        {
            if (instruction.opcode == OpCodes.Call && Equals(instruction.operand, load))
            {
                instruction.operand = staged;
                ++matches;
            }
            yield return instruction;
        }
        if (matches != 1) throw new InvalidOperationException("Stock startup scene call contract changed");
    }

    private static void LoadStartupScene(int destination)
    {
        int source = SceneManager.GetActiveScene().buildIndex;
        bool initializingWorld = source == (int)GameScenes.LOADING && destination == (int)GameScenes.PSYSTEM;
        bool openingMainMenu = source == (int)GameScenes.PSYSTEM && destination == (int)GameScenes.MAINMENU;
        if (current != null && !changingScene && (initializingWorld || openingMainMenu))
            current.StartCoroutine(LoadInStages(destination, asynchronousStartup, asynchronousStartup));
        else
            SceneManager.LoadScene(destination);
    }

    private static bool BeforeLoad(int __0, bool __1, ref IEnumerator __result)
    {
        if (changingScene || !Application.CanStreamedLevelBeLoaded(__0))
            return true;
        __result = LoadInStages(__0, __1 || stagedSceneUploads, stagedSceneUploads);
        return false;
    }

    private static IEnumerator LoadInStages(int destination, bool asynchronous, bool reduceLoadPriority = false)
    {
        var originalPriority = Application.backgroundLoadingPriority;
        bool leavingEditor = SceneManager.GetActiveScene().name == "editor";
        AsyncOperation next = null;
        changingScene = true;
        Debug.Log("[KOE Potato Mode] Scene transition retiring " + SceneManager.GetActiveScene().name);
        try
        {
            Application.backgroundLoadingPriority = ThreadPriority.High;
            // Stock updates HighLogic's flags before this coroutine starts. Use its
            // synchronous buffer switch so the previous scene cannot update with
            // the destination's flags while an asynchronous buffer load is pending.
            SceneManager.LoadScene(BufferScene, LoadSceneMode.Single);
            yield return null;
            if (leavingEditor) StockEngineeringGraphLifetime.ReleaseAfterEditorUnloads();
            yield return Resources.UnloadUnusedAssets();
            GC.Collect();
            StockPartSetLifetime.ReleaseCollected();
            if (trimAtTransition && SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11)
            {
                yield return new WaitForEndOfFrame();
                TrimGraphics();
            }
            Debug.Log("[KOE Potato Mode] Scene transition loading destination " + destination);

            if (!asynchronous)
            {
                SceneManager.LoadScene(destination, LoadSceneMode.Single);
                yield return new WaitForSeconds(0.1f);
                yield break;
            }

            if (reduceLoadPriority)
            {
                QualitySettings.asyncUploadPersistentBuffer = false;
                Application.backgroundLoadingPriority = ThreadPriority.BelowNormal;
            }
            next = SceneManager.LoadSceneAsync(destination, LoadSceneMode.Single);
            next.allowSceneActivation = false;
            while (next.progress < 0.9f)
                yield return null;
            yield return new WaitForEndOfFrame();
            next.allowSceneActivation = true;
            yield return next;
        }
        finally
        {
            if (next != null && !next.allowSceneActivation)
                next.allowSceneActivation = true;
            Application.backgroundLoadingPriority = originalPriority;
            changingScene = false;
        }
    }

    private static void TrimGraphics()
    {
        try
        {
            int status = KoeTrimStockSceneDevice(Texture2D.blackTexture.GetNativeTexturePtr());
            if (status == 0) return;
            trimAtTransition = false;
            Debug.LogWarning("[KOE Potato Mode] Graphics retirement unavailable: " + status);
        }
        catch (Exception error)
        {
            trimAtTransition = false;
            Debug.LogWarning("[KOE Potato Mode] Graphics retirement unavailable: " + error.GetBaseException().Message);
        }
    }
}
