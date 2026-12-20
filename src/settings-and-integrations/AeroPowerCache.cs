using System;
#if !KOE_RETOOLED
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
#endif

namespace Soe.Menu
{
#if !KOE_RETOOLED
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class AeroPowerCacheStartup : MonoBehaviour
    {
        private bool subscribed;

        private IEnumerator Start()
        {
            yield return null;
            subscribed = AeroPowerCache.Install();
            if (!subscribed) { StartupOptions.Disarm(this); yield break; }
            GameEvents.onGameSceneLoadRequested.Add(SceneRequested);
            DontDestroyOnLoad(gameObject);
        }

        private void SceneRequested(GameScenes destination) { ExactDragPowerCache.ReleaseThread(); }

        private void OnDestroy()
        {
            if (!subscribed) return;
            GameEvents.onGameSceneLoadRequested.Remove(SceneRequested);
            ExactDragPowerCache.ReleaseThread();
        }
    }
#endif

    internal static class AeroPowerCache
    {
#if KOE_RETOOLED
        internal static string UnavailableReason { get { return "Requires the KSP 1.12.5 flight integrator."; } }
        internal static string RunningStatus { get { return null; } }
#else
        private const string Owner = "koe.experimental.drag-coefficient-cache";
        private const string Contract = "0463A2DBE43C2DAE06B5A2C0BC754F9D300C75C626A327E2223D681C94A9B956";
        private static string unavailable;
        private static bool installed, availabilityChecked;

        internal static string UnavailableReason
        {
            get
            {
                if (!availabilityChecked) CheckTarget();
                return unavailable;
            }
        }
        internal static string RunningStatus
        {
            get { return installed ? (ExactDragPowerCache.HasCache ? "Ran on this flight." : "Waiting for drag coefficients.") : null; }
        }

        private static string CheckAvailability(MethodInfo target)
        {
            if (!StartupOptions.Enabled("physics")) return "Enable Physics & Aerodynamics and restart KSP.";
            if (!MethodContract.Matches(target, Contract)) return "Requires the reviewed drag-cube flight pass.";
            var patches = Harmony.GetPatchInfo(target);
            if (patches != null && patches.Transpilers.Count != 0) return "Another plugin modifies the drag calculation.";
            return null;
        }

        private static MethodInfo CheckTarget()
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "SOE.FlightPasses");
            var pipeline = assembly == null ? null : assembly.GetType("Soe.FlightPasses.FlightPipeline");
            var target = pipeline == null ? null : AccessTools.DeclaredMethod(pipeline, "SetDragCubeDrag");
            unavailable = CheckAvailability(target);
            availabilityChecked = true;
            return target;
        }

        internal static bool Install()
        {
            if (!StartupOptions.Enabled(StartupOptions.AeroPowerCache)) return false;
            var target = CheckTarget();
            if (unavailable != null)
            {
                Debug.LogWarning("[KOE Drag Coefficients] " + unavailable);
                return false;
            }
            var harmony = new Harmony(Owner);
            try
            {
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(AeroPowerCache), nameof(ReplacePower)));
                installed = true;
                Debug.Log("[KOE Drag Coefficients] Exact coefficient cache installed.");
                return true;
            }
            catch (Exception error)
            {
                harmony.Unpatch(target, HarmonyPatchType.Transpiler, Owner);
                unavailable = "Drag coefficient cache could not start. See KSP.log.";
                Debug.LogWarning("[KOE Drag Coefficients] " + error.GetBaseException());
                return false;
            }
        }

        private static IEnumerable<CodeInstruction> ReplacePower(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var original = AccessTools.DeclaredMethod(typeof(Math), "Pow", new[] { typeof(double), typeof(double) });
            var replacement = AccessTools.DeclaredMethod(typeof(ExactDragPowerCache), nameof(ExactDragPowerCache.Evaluate));
            if (code.Count(x => x.Calls(original)) != 1)
                throw new InvalidOperationException("Unique drag coefficient power call was not found");
            code.First(x => x.Calls(original)).operand = replacement;
            return code;
        }
#endif
    }
}
