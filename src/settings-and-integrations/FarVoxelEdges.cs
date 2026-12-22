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
    public sealed class FarVoxelEdgesStartup : MonoBehaviour
    {
        private IEnumerator Start()
        {
            yield return null;
            if (StartupOptions.Enabled(StartupOptions.FarVoxelEdges))
                FarVoxelEdges.Install();
            StartupOptions.Disarm(this);
        }
    }
#endif

    internal static class FarVoxelEdges
    {
#if KOE_RETOOLED && !KOE_RETOOLED_STABLE_FAR
        internal static string UnavailableReason { get { return "Requires the reviewed FAR voxel build on KSP 1.12.5."; } }
        internal static string RunningStatus { get { return null; } }
#else
        private const string Owner = "koe.experimental.far-voxel-edges";
        private static readonly string[] Contracts = {
            "309F4CD75825E44D3F0E8BF935780FBC40775194C587FE65864D689276996B16",
            "A1D275C0519EBB6692C092DE096780390E4FA285C660B333B76E81709A6EC224",
            "7F64BF638B29F794C9A816612561F183F8AD7C958F353616B4EA90E79D13C573"
        };
        private const string DistanceContract = "12AB35D32D65D4E19580845640FF5591D8FF6B1B7EC6D1ED3D5726A57EA7E5DC";
        private static MethodInfo distance;
        private static bool checkedAvailability, installed;
        private static volatile bool ran;
        private static string unavailable;

        internal static string UnavailableReason
        {
            get
            {
                if (!checkedAvailability) CheckTargets();
                return unavailable;
            }
        }

        internal static string RunningStatus
        {
            get { return !installed ? null : ran ? "Triangle edge preparation ran." : "Waiting for FAR voxelization."; }
        }

        private static MethodInfo[] CheckTargets()
        {
            checkedAvailability = true;
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(x => x.GetName().Name == "FerramAerospaceResearch");
            var voxel = assembly == null ? null : assembly.GetType("FerramAerospaceResearch.FARPartGeometry.VehicleVoxel");
            if (voxel == null)
            {
                unavailable = "FAR voxelization is unavailable.";
                return null;
            }
            distance = AccessTools.DeclaredMethod(voxel, "DistanceFromSide");
            var axes = new[] { "X", "Y", "Z" }.Select(axis =>
                AccessTools.DeclaredMethod(voxel, "VoxelShellTrianglePerp" + axis)).ToArray();
            if (!MethodContract.Matches(distance, DistanceContract) ||
                axes.Where((method, index) => !MethodContract.Matches(method, Contracts[index])).Any())
                unavailable = "Requires the reviewed FAR triangle voxelization.";
            else
                unavailable = axes.Concat(new[] { distance }).Any(ForeignPatch)
                    ? "Another plugin modifies FAR's triangle geometry." : null;
            return axes;
        }

        private static bool ForeignPatch(MethodInfo method)
        {
            var info = Harmony.GetPatchInfo(method);
            return info != null && info.Owners.Any(owner => owner != Owner);
        }

        internal static void Install()
        {
            var targets = CheckTargets();
            if (unavailable != null || installed) return;
            var harmony = new Harmony(Owner);
            try
            {
                foreach (var target in targets)
                    harmony.Patch(target, transpiler: new HarmonyMethod(typeof(FarVoxelEdges), nameof(Rewrite)));
                installed = true;
                Debug.Log("[KOE FAR Edges] Installed exact per-triangle edge preparation.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                unavailable = "Could not bind FAR triangle geometry. See KSP.log.";
                Debug.LogWarning("[KOE FAR Edges] " + error);
            }
        }

        private static double Prepared(Vector3 edge, Vector3 test, float squared)
        {
            float dot = Vector3.Dot(edge, test);
            if (dot < 0f || dot > squared) return 1.0;
            Vector3 projected = dot / squared * edge;
            Vector3 delta = test - projected;
            return delta.magnitude;
        }

        private static void MarkRun()
        {
            if (!ran) ran = true;
        }

        private static bool IsLocal(CodeInstruction instruction, OpCode opcode, int index)
        {
            var local = instruction.operand as LocalBuilder;
            return instruction.opcode == opcode && local != null && local.LocalIndex == index;
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source, ILGenerator generator)
        {
            var code = source.ToList();
            var magnitude = AccessTools.PropertyGetter(typeof(Vector3), "sqrMagnitude");
            var subtract = AccessTools.DeclaredMethod(typeof(Vector3), "op_Subtraction", new[] { typeof(Vector3), typeof(Vector3) });
            var prepared = AccessTools.DeclaredMethod(typeof(FarVoxelEdges), nameof(Prepared));
            int[] calls = code.Select((instruction, index) => new { instruction, index })
                .Where(item => item.instruction.Calls(distance)).Select(item => item.index).ToArray();
            int prepare = code.FindIndex(instruction => IsLocal(instruction, OpCodes.Stloc_S, 4));
            if (calls.Length != 3 || prepare < 0 || calls[0] <= prepare ||
                code[calls[0] - 2].opcode != OpCodes.Ldloc_3 ||
                !IsLocal(code[calls[1] - 2], OpCodes.Ldloc_S, 4) ||
                code[calls[2] - 4].opcode != OpCodes.Ldloc_2 ||
                code[calls[2] - 3].opcode != OpCodes.Ldloc_1 ||
                !code[calls[2] - 2].Calls(subtract) ||
                calls.Any(index => code[index].labels.Count != 0 || code[index].blocks.Count != 0) ||
                code[calls[2] - 4].blocks.Count != 0 ||
                code.Skip(calls[2] - 3).Take(2).Any(item => item.labels.Count != 0 || item.blocks.Count != 0))
                throw new InvalidOperationException("Unexpected FAR triangle edge calculation.");

            var squared = new[] {
                generator.DeclareLocal(typeof(float)), generator.DeclareLocal(typeof(float)),
                generator.DeclareLocal(typeof(float))
            };
            var third = generator.DeclareLocal(typeof(Vector3));
            // All three edge vectors are fixed for a triangle. FAR's original
            // dot, projection, distance, voxel writes and ownership stay intact.
            for (int i = 0; i < code.Count; ++i)
            {
                if (i == calls[2] - 4)
                {
                    var load = new CodeInstruction(OpCodes.Ldloc, third);
                    load.labels.AddRange(code[i].labels);
                    yield return load;
                    i += 2;
                    continue;
                }
                int call = Array.IndexOf(calls, i);
                if (call >= 0)
                {
                    yield return new CodeInstruction(OpCodes.Ldloc, squared[call]);
                    yield return new CodeInstruction(OpCodes.Call, prepared);
                    continue;
                }
                yield return code[i];
                if (i != prepare) continue;
                yield return new CodeInstruction(OpCodes.Ldloc_2);
                yield return new CodeInstruction(OpCodes.Ldloc_1);
                yield return new CodeInstruction(OpCodes.Call, subtract);
                yield return new CodeInstruction(OpCodes.Stloc, third);
                yield return new CodeInstruction(OpCodes.Ldloca_S, (byte)3);
                yield return new CodeInstruction(OpCodes.Call, magnitude);
                yield return new CodeInstruction(OpCodes.Stloc, squared[0]);
                yield return new CodeInstruction(OpCodes.Ldloca_S, (byte)4);
                yield return new CodeInstruction(OpCodes.Call, magnitude);
                yield return new CodeInstruction(OpCodes.Stloc, squared[1]);
                yield return new CodeInstruction(OpCodes.Ldloca, third);
                yield return new CodeInstruction(OpCodes.Call, magnitude);
                yield return new CodeInstruction(OpCodes.Stloc, squared[2]);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(FarVoxelEdges), nameof(MarkRun)));
            }
        }
#endif
    }
}
