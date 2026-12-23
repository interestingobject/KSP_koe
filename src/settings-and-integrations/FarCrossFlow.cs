using System;
#if !KOE_RETOOLED || KOE_RETOOLED_STABLE_FAR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
#endif

namespace Soe.Menu
{
#if !KOE_RETOOLED || KOE_RETOOLED_STABLE_FAR
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class FarCrossFlowStartup : MonoBehaviour
    {
        private IEnumerator Start()
        {
            yield return null;
            if (StartupOptions.Enabled(StartupOptions.FarCrossFlow))
                FarCrossFlow.Install();
            StartupOptions.Disarm(this);
        }
    }
#endif

    internal static class FarCrossFlow
    {
#if KOE_RETOOLED && !KOE_RETOOLED_STABLE_FAR
        internal static string UnavailableReason { get { return "Requires the reviewed FAR build on KSP 1.12.5."; } }
        internal static string RunningStatus { get { return null; } }
#else
        private const string Owner = "koe.experimental.far-crossflow";
        private const string Contract = "1B3DDAA7C9F91141736D2233979223D097ED4B40CB0D160B28F7F4F8643B2F08";
        private const string GeneratorContract = "1B27148071805C24F5763CB0AA5566B3E90674AAB7A177EF0A1D832F1EBFB813";
        private static string unavailable;
        private static bool checkedAvailability, installed, ran;
#if KOE_RETOOLED_STABLE_FAR
        private static bool integrated;
#endif
        private static MethodInfo initializeCurves;

        internal static string UnavailableReason
        {
            get
            {
                if (!checkedAvailability) CheckTarget();
                return unavailable;
            }
        }

        internal static string RunningStatus
        {
            get
            {
#if KOE_RETOOLED_STABLE_FAR
                if (integrated) return "Exact crossflow curves integrated in FAR.";
#endif
                return !installed ? null : ran ? "Flat Mach curve path ran." : "Waiting for FAR crossflow.";
            }
        }

        private static MethodInfo CheckTarget()
        {
            checkedAvailability = true;
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(x => x.GetName().Name == "FerramAerospaceResearch");
            var type = assembly == null ? null : assembly.GetType("FerramAerospaceResearch.FARAeroComponents.FARAeroSection");
            var target = type == null ? null : AccessTools.DeclaredMethod(type, "CalculateCrossFlowDrag");
            initializeCurves = type == null ? null : AccessTools.DeclaredMethod(type, "GenerateCrossFlowDragCurve");
#if KOE_RETOOLED_STABLE_FAR
            var exactCurve = assembly == null ? null : assembly.GetType("ferram4.ExactCurve");
            var buildCurves = type == null ? null : AccessTools.DeclaredMethod(type, "BuildCrossFlowDragCurves");
            var evaluate = exactCurve == null ? null : AccessTools.DeclaredMethod(exactCurve, "Evaluate", new[] { typeof(float) });
            integrated = type != null && exactCurve != null &&
                MethodContract.Matches(target, "CEE71457308717B50372B9717B277582ED833A73C6B2AE6DBF2C2DBC3B4FA8DC") &&
                MethodContract.Matches(initializeCurves, "F7874F9182A6A5B1A1CC3D2D361340ACBA51281D09B0A989453D921EEC642B9B") &&
                MethodContract.Matches(buildCurves, "B5625828A9C6DBC57DCFA36F4AC3047C26C2D608291309ABB18D239B9076A9EA") &&
                MethodContract.Matches(evaluate, "669EB031BCFC38606758E3F8BA1DFB926A6D4B1F9A8560DF22C68DC7B0986B48") &&
                !ForeignPatch(target) && !ForeignPatch(initializeCurves) && !ForeignPatch(buildCurves) && !ForeignPatch(evaluate);
            if (integrated)
            {
                unavailable = null;
                return target;
            }
#endif
            if (!MethodContract.Matches(target, Contract) || !MethodContract.Matches(initializeCurves, GeneratorContract))
                unavailable = "Requires the reviewed FAR crossflow curves.";
            else if (ForeignPatch(target) || ForeignPatch(initializeCurves))
                unavailable = "Another plugin modifies FAR's crossflow curves.";
            else unavailable = null;
            return target;
        }

        private static bool ForeignPatch(MethodInfo method)
        {
            var patches = Harmony.GetPatchInfo(method);
            return patches != null && patches.Owners.Any(x => x != Owner);
        }

        internal static void Install()
        {
            var target = CheckTarget();
            if (unavailable != null) return;
#if KOE_RETOOLED_STABLE_FAR
            if (integrated)
            {
                Debug.Log("[KOE FAR Crossflow] Integrated exact curves verified in FAR.");
                return;
            }
#endif
            var harmony = new Harmony(Owner);
            try
            {
                initializeCurves.Invoke(null, null);
                var type = target.DeclaringType;
                var mach = (FloatCurve)AccessTools.Field(type, "crossFlowDragMachCurve").GetValue(null);
                var reynolds = (FloatCurve)AccessTools.Field(type, "crossFlowDragReynoldsCurve").GetValue(null);
                if (!FarCrossFlowMath.Bind(mach, reynolds))
                {
                    unavailable = "FAR crossflow curve keys have changed.";
                    return;
                }
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(FarCrossFlow), nameof(Rewrite)));
                installed = true;
                Debug.Log("[KOE FAR Crossflow] Installed exact flat Mach curve path.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                unavailable = "Could not bind FAR crossflow curves. See KSP.log.";
                Debug.LogWarning("[KOE FAR Crossflow] " + error);
            }
        }

        private static bool TryEvaluate(float mach, float reynolds, out float result)
        {
            if (!FarCrossFlowMath.TryEvaluate(mach, reynolds, out result)) return false;
            ran = true;
            return true;
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions,
            ILGenerator generator)
        {
            var code = instructions.ToList();
            if (code.Count == 0 || code[0].blocks.Count != 0)
                throw new InvalidOperationException("Unexpected FAR crossflow entry.");
            var fallback = generator.DefineLabel();
            var result = generator.DeclareLocal(typeof(float));
            code[0].labels.Add(fallback);
            code.InsertRange(0, new[] {
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Ldloca, result),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(FarCrossFlow), nameof(TryEvaluate))),
                new CodeInstruction(OpCodes.Brfalse, fallback),
                new CodeInstruction(OpCodes.Ldloc, result), new CodeInstruction(OpCodes.Ret)
            });
            return code;
        }
#endif
    }
}
