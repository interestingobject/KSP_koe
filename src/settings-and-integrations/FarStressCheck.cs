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
    public sealed class FarStressCheckStartup : MonoBehaviour
    {
        private IEnumerator Start()
        {
            yield return null;
            if (StartupOptions.Enabled(StartupOptions.FarStressCheck))
                FarStressCheck.Install();
            StartupOptions.Disarm(this);
        }
    }
#endif

    internal static class FarStressCheck
    {
#if KOE_RETOOLED && !KOE_RETOOLED_STABLE_FAR
        internal static string UnavailableReason { get { return "Requires the reviewed FAR build on KSP 1.12.5."; } }
        internal static string RunningStatus { get { return null; } }
#else
        private const string Owner = "koe.experimental.far-stress-check";
        private const string Contract = "CCCE9876CBAD655D4127303643747DB3E4D8F42ADDC21CAFEBE1D19302F81CB5";
        private static string unavailable;
        private static bool checkedAvailability, installed, ran;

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
            get { return !installed ? null : ran ? "Stress check ran." : "Waiting for FAR forces."; }
        }

        private static MethodInfo CheckTarget()
        {
            checkedAvailability = true;
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(x => x.GetName().Name == "FerramAerospaceResearch");
            var type = assembly == null ? null : assembly.GetType("FerramAerospaceResearch.FARAeroComponents.FARAeroPartModule");
            var target = type == null ? null : AccessTools.DeclaredMethod(type, "CheckAeroStressFailure");
            if (!MethodContract.Matches(target, Contract))
                unavailable = "Requires the reviewed FAR stress calculation.";
            else
            {
                var patches = Harmony.GetPatchInfo(target);
                unavailable = patches != null && patches.Transpilers.Any(x => x.owner != Owner)
                    ? "Another plugin modifies FAR's stress calculation." : null;
            }
            return target;
        }

        internal static void Install()
        {
            var target = CheckTarget();
            if (unavailable != null) return;
            var harmony = new Harmony(Owner);
            try
            {
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(FarStressCheck), nameof(Rewrite)));
                installed = true;
                Debug.Log("[KOE FAR Stress] Installed exact stress check.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                unavailable = "Could not bind FAR stress calculation. See KSP.log.";
                Debug.LogWarning("[KOE FAR Stress] " + error);
            }
        }

        private static bool ShouldFail(Vector3 force, double normalLimit, double planarLimit, double submerged)
        {
            ran = true;
            return FarStressMath.ShouldFail(force, normalLimit, planarLimit, submerged);
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions,
            ILGenerator generator, MethodBase original)
        {
            var code = instructions.ToList();
            var type = original.DeclaringType;
            var fail = AccessTools.DeclaredMethod(type, "ApplyAeroStressFailure");
            var part = AccessTools.PropertyGetter(typeof(PartModule), "part");
            var water = AccessTools.Field(typeof(Part), "submergedPortion");
            var force = AccessTools.Field(type, "partLocalForce");
            var y = AccessTools.Field(type, "partForceMaxY");
            var xz = AccessTools.Field(type, "partForceMaxXZ");
            if (code.Count < 4 || code.Any(x => x.blocks.Count != 0) || water.FieldType != typeof(double) ||
                !code[code.Count - 2].Calls(fail) || code[code.Count - 1].opcode != OpCodes.Ret)
                throw new InvalidOperationException("Unexpected FAR stress calculation.");
            var end = generator.DefineLabel();
            return new[] {
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, force),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, y),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, xz),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Call, part),
                new CodeInstruction(OpCodes.Ldfld, water),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(FarStressCheck), nameof(ShouldFail))),
                new CodeInstruction(OpCodes.Brfalse, end),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Call, fail),
                new CodeInstruction(OpCodes.Ret).WithLabels(end)
            };
        }
#endif
    }
}
