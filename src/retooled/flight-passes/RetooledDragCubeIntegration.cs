using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.Retooled.Fixes;
using Soe.Menu;
using UnityEngine;

namespace Koe.Retooled
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class RetooledDragCubeIntegration : MonoBehaviour
    {
        private const string Owner = "koe.retooled.drag-coefficients";
        private const string Contract = "BCD85B1A5B0E7EB73E5780C20992ED07526C5E78E4A4322BBE89EECA391FFFE5";
        private static string failure;
        private static bool installed;

        private static MethodInfo Target()
        {
            return AccessTools.DeclaredMethod(typeof(DragCubeList), "SetDrag", new[] {
                typeof(Vector3), typeof(DragCurveSample).MakeByRefType()
            });
        }

        internal static string UnavailableReason
        {
            get
            {
                if (failure != null) return failure;
                if (installed) return null;
                var target = Target();
                if (!MethodContract.Matches(target, Contract))
                    return "Requires the reviewed Retooled drag-cube method.";
                var patches = Harmony.GetPatchInfo(target);
                return patches != null && patches.Transpilers.Count != 0
                    ? "Another plugin modifies the Retooled drag-cube method." : null;
            }
        }

        private void Awake()
        {
            // FAR and stock have independent settings. The modern Retooled
            // integrator shares the same drag-cube implementation in both cases.
            if (!StartupOptions.Enabled("physics") ||
                !StartupOptions.Enabled(StartupOptions.FarInstalled ? "far-integration" : StartupOptions.PhysicsAcceleration))
                return;
            string reason = UnavailableReason;
            if (reason != null)
            {
                Debug.LogWarning("[KOE Retooled Drag Cubes] " + reason);
                return;
            }
            var target = Target();
            var harmony = new Harmony(Owner);
            try
            {
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(RetooledDragCubeIntegration), nameof(ReplacePower)));
                installed = true;
                GameEvents.onGameSceneLoadRequested.Add(SceneRequested);
                DontDestroyOnLoad(gameObject);
                Debug.Log("[KOE Retooled Drag Cubes] Exact drag coefficient cache installed for " +
                    (StartupOptions.FarInstalled ? "FAR" : "stock") + ".");
            }
            catch (Exception error)
            {
                harmony.Unpatch(target, HarmonyPatchType.Transpiler, Owner);
                failure = "Drag coefficient cache could not start. See KSP.log.";
                Debug.LogWarning("[KOE Retooled Drag Cubes] " + error.GetBaseException());
            }
        }

        private void SceneRequested(GameScenes destination) { ExactDragPowerCache.ReleaseThread(); }

        private void OnDestroy()
        {
            if (!installed) return;
            GameEvents.onGameSceneLoadRequested.Remove(SceneRequested);
            ExactDragPowerCache.ReleaseThread();
        }

        private static IEnumerable<CodeInstruction> ReplacePower(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var original = AccessTools.DeclaredMethod(typeof(Math), "Pow", new[] { typeof(double), typeof(double) });
            var replacement = AccessTools.DeclaredMethod(typeof(ExactDragPowerCache), nameof(ExactDragPowerCache.Evaluate));
            if (code.Count(instruction => instruction.Calls(original)) != 1)
                throw new InvalidOperationException("The reviewed drag coefficient call was not found.");
            code.First(instruction => instruction.Calls(original)).operand = replacement;
            return code;
        }
    }
}
