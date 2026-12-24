using System;
#if !KOE_RETOOLED || KOE_RETOOLED_STABLE_FAR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using UnityEngine;
#endif

namespace Soe.Menu
{
#if !KOE_RETOOLED || KOE_RETOOLED_STABLE_FAR
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class FarMeshTransformStartup : MonoBehaviour
    {
        private IEnumerator Start()
        {
            yield return null;
            if (StartupOptions.Enabled(StartupOptions.FarMeshTransform))
                FarMeshTransform.Install();
            StartupOptions.Disarm(this);
        }
    }
#endif

    internal static class FarMeshTransform
    {
#if KOE_RETOOLED && !KOE_RETOOLED_STABLE_FAR
        internal static string UnavailableReason { get { return "Requires the reviewed FAR build on KSP 1.12.5."; } }
        internal static string RunningStatus { get { return null; } }
#else
        private const string Owner = "koe.experimental.far-mesh-transform";
        private const string Contract = "64C1ADEE438093E5F982A54584F4236D19B382D636A96A406584DEE0855159FA";
        private static string unavailable;
        private static bool checkedAvailability, installed;
        private static int nativeRan, scalarRan;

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
                if (!installed) return null;
                if (Volatile.Read(ref nativeRan) != 0) return "SSE2 mesh projection ran.";
                return Volatile.Read(ref scalarRan) != 0 ? "Managed mesh projection ran." : "Waiting for FAR geometry.";
            }
        }

        private static MethodInfo CheckTarget()
        {
            checkedAvailability = true;
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(x => x.GetName().Name == "FerramAerospaceResearch");
            var type = assembly == null ? null : assembly.GetType("FerramAerospaceResearch.FARPartGeometry.GeometryMesh");
            var method = type == null ? null : AccessTools.DeclaredMethod(type, "TransformBasis", new[] { typeof(Matrix4x4) });
            bool reviewed = MethodContract.Matches(method, Contract);
#if KOE_RETOOLED_STABLE_FAR
            reviewed |= MethodContract.Matches(method, "7D3F0137A2EFBBC38FA181BD99CB9EECD3DB69EA22A2CCAFD17970DC0A1F39FD");
#endif
            if (!reviewed)
                unavailable = "Requires the reviewed FAR mesh transform.";
            else
            {
                var patches = Harmony.GetPatchInfo(method);
                unavailable = patches != null && patches.Transpilers.Any(x => x.owner != Owner)
                    ? "Another plugin modifies FAR's mesh transform." : null;
            }
            return method;
        }

        internal static void Install()
        {
            var target = CheckTarget();
            if (unavailable != null) return;
            bool native = false;
            try { native = FarMeshMath.BindNative(); }
            catch (Exception error) { Debug.LogWarning("[KOE FAR Mesh] Native kernel unavailable: " + error.GetBaseException()); }
            var harmony = new Harmony(Owner);
            try
            {
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(FarMeshTransform), nameof(Rewrite)));
                installed = true;
                Debug.Log("[KOE FAR Mesh] Installed " + (native ? "SSE2" : "managed") + " mesh projection.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                unavailable = "Could not bind FAR mesh projection. See KSP.log.";
                Debug.LogWarning("[KOE FAR Mesh] " + error);
            }
        }

        private static bool TryProject(Matrix4x4 matrix, Vector3[] input, Vector3[] output,
            ref Bounds bounds, ref bool valid)
        {
            Bounds result;
            bool native;
            if (!FarMeshMath.TryTransform(matrix, input, output, out result, out native)) return false;
            bounds = result;
            valid = true;
            if (native) Volatile.Write(ref nativeRan, 1);
            else Volatile.Write(ref scalarRan, 1);
            return true;
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions,
            ILGenerator generator, MethodBase original)
        {
            var code = instructions.ToList();
            var type = original.DeclaringType;
            var matrix = AccessTools.Field(type, "meshLocalToWorld");
            var input = AccessTools.Field(type, "meshLocalVerts");
            var output = AccessTools.Field(type, "vertices");
            var bounds = AccessTools.Field(type, "bounds");
            var valid = AccessTools.Field(type, "valid");
            int entry = 5;
            bool matrixSelected = code.Count >= 10 && code[2].LoadsField(matrix) &&
                code[4].opcode == OpCodes.Stloc_0;
#if KOE_RETOOLED_STABLE_FAR
            if (MethodContract.Matches(original, "7D3F0137A2EFBBC38FA181BD99CB9EECD3DB69EA22A2CCAFD17970DC0A1F39FD"))
            {
                // Retain FAR's selection of the rigid as-built or live matrix.
                entry = code.FindIndex(i => i.opcode == OpCodes.Stloc_0) + 1;
                matrixSelected = entry > 0 && entry < code.Count;
            }
#endif
            if (!matrixSelected || code[entry].blocks.Count != 0 || code[entry].labels.Count != 0)
                throw new InvalidOperationException("Unexpected FAR transform entry.");
            int storeBounds = code.FindIndex(x => x.opcode == OpCodes.Stfld && Equals(x.operand, bounds));
            if (storeBounds < 0 || storeBounds + 1 >= code.Count ||
                (code[storeBounds + 1].opcode != OpCodes.Leave && code[storeBounds + 1].opcode != OpCodes.Leave_S))
                throw new InvalidOperationException("Unexpected FAR transform exit.");
            var fallback = generator.DefineLabel();
            code[entry].labels.Add(fallback);
            // This branch is inside the original try block. The original catch,
            // invalid-vertex diagnostics, and module-finally callback remain intact.
            code.InsertRange(entry, new[] {
                new CodeInstruction(OpCodes.Ldloc_0),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, input),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, output),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldflda, bounds),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldflda, valid),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(FarMeshTransform), nameof(TryProject))),
                new CodeInstruction(OpCodes.Brfalse, fallback),
                new CodeInstruction(OpCodes.Leave, code[storeBounds + 1].operand)
            });
            return code;
        }
#endif
    }
}
