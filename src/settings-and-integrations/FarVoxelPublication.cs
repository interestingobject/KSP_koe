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
    public sealed class FarVoxelPublicationStartup : MonoBehaviour
    {
        private IEnumerator Start()
        {
            yield return null;
            if (StartupOptions.Enabled(StartupOptions.FarVoxelPublication))
                FarVoxelPublication.Install();
            StartupOptions.Disarm(this);
        }
    }
#endif

    internal static class FarVoxelPublication
    {
#if KOE_RETOOLED && !KOE_RETOOLED_STABLE_FAR
        internal static string UnavailableReason { get { return "Requires the reviewed FAR voxel build on KSP 1.12.5."; } }
        internal static string RunningStatus { get { return null; } }
#else
        private const string Owner = "koe.experimental.far-voxel-publication";
        private const string Contract = "76473F4B17F87A888027465C71B6A4DCB66F1E5CBA70C06C5D185832CEB6168C";
        private const string BuildContract = "94CA1640115505C55F56ED144421EF3A2F7833DEFD5ECF35B5DF4F438C1443A9";
        private const string RecycleContract = "D6AD2B31558B4F0E3E29CEBE1FCB7BE4AC413013911F86CE2D3E1C49F84451F4";
        private static string unavailable;
        private static bool checkedAvailability, installed;
        private static volatile bool ran;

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
            get { return !installed ? null : ran ? "Voxel chunk publication ran." : "Waiting for FAR voxelization."; }
        }

        private static MethodInfo CheckTarget()
        {
            checkedAvailability = true;
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(x => x.GetName().Name == "FerramAerospaceResearch");
            var type = assembly == null ? null : assembly.GetType("FerramAerospaceResearch.FARPartGeometry.VehicleVoxel");
            var target = type == null ? null : AccessTools.DeclaredMethod(type, "SetVoxelPoint");
            var build = type == null ? null : AccessTools.DeclaredMethod(type, "BuildVoxel");
            var recycle = type == null ? null : AccessTools.DeclaredMethod(type, "RecycleChunksFromArray");
            bool reviewed = MethodContract.Matches(target, Contract) &&
                MethodContract.Matches(recycle, RecycleContract);
#if KOE_RETOOLED_STABLE_FAR
            // FAR 0.17.0.13 adds part priorities and configurable voxel precision.
            // The allocation lock, publication, and joined-worker lifetime are retained.
            reviewed |= MethodContract.Matches(target, "CFE4C4BD3C85038DE3D386E97CE6B03FC1CA19B9B12161B74DA7D7BC67F0F190") &&
                MethodContract.Matches(recycle, "405AA55701215F2F45DD9FD99BC9CA5FD45566F6B8710DADC3E5543694E6E6C4");
            reviewed |= MethodContract.Matches(target, Contract) &&
                MethodContract.Matches(recycle, "405AA55701215F2F45DD9FD99BC9CA5FD45566F6B8710DADC3E5543694E6E6C4");
#endif
            if (!reviewed || !MethodContract.Matches(build, BuildContract))
                unavailable = "Requires the reviewed FAR voxel build and recycle lifecycle.";
            else
                unavailable = new[] { target, build, recycle }.Any(ForeignTranspiler)
                    ? "Another plugin modifies FAR's voxel publication or lifecycle." : null;
            return target;
        }

        private static bool ForeignTranspiler(MethodInfo method)
        {
            var patches = Harmony.GetPatchInfo(method);
            return patches != null && patches.Transpilers.Any(x => x.owner != Owner);
        }

        internal static void Install()
        {
            var target = CheckTarget();
            if (unavailable != null) return;
            var harmony = new Harmony(Owner);
            try
            {
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(FarVoxelPublication), nameof(Rewrite)));
                installed = true;
                Debug.Log("[KOE FAR Voxels] Installed synchronized chunk publication and fast existing-chunk lookup.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                unavailable = "Could not bind FAR voxel publication. See KSP.log.";
                Debug.LogWarning("[KOE FAR Voxels] " + error);
            }
        }

        private static void MarkPublication() { ran = true; }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions,
            MethodBase original)
        {
            var code = instructions.ToList();
            var voxels = AccessTools.Field(original.DeclaringType, "voxelChunks");
            var arrayType = voxels.FieldType;
            var chunk = arrayType.GetElementType();
            var address = arrayType.GetMethod("Address", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var set = arrayType.GetMethod("Set", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var read = typeof(Volatile).GetMethods(BindingFlags.Static | BindingFlags.Public)
                .Single(x => x.Name == "Read" && x.IsGenericMethodDefinition).MakeGenericMethod(chunk);
            var publish = typeof(Volatile).GetMethods(BindingFlags.Static | BindingFlags.Public)
                .Single(x => x.Name == "Write" && x.IsGenericMethodDefinition).MakeGenericMethod(chunk);
            int setup = code.FindIndex(x => x.opcode == OpCodes.Stloc_2) + 1;
            int store = code.FindIndex(x => x.Calls(set));
            if (address == null || set == null || setup <= 0 || setup >= code.Count || store <= setup ||
                code[setup].opcode != OpCodes.Ldarg_0 || code[setup].labels.Count != 0 ||
                code[setup].blocks.Count != 0 || code[store - 1].opcode != OpCodes.Ldloc_3 ||
                code[store - 1].labels.Count != 0 || code[store - 1].blocks.Count != 0)
                throw new InvalidOperationException("Unexpected FAR voxel publication flow.");
            int leave = code.FindIndex(store + 1, x => x.opcode == OpCodes.Leave || x.opcode == OpCodes.Leave_S);
            if (leave < 0 || !(code[leave].operand is Label))
                throw new InvalidOperationException("Missing FAR voxel monitor exit.");
            Label published = (Label)code[leave].operand;

            // The array is not recycled until BuildVoxel's workers have joined.
            // Publish fully constructed chunks with release semantics under the
            // original allocation lock; existing entries need only an acquire read.
            // The original VoxelChunk write (and its per-chunk lock) stays unchanged.
            code[store].opcode = OpCodes.Call;
            code[store].operand = publish;
            code.Insert(store + 1, new CodeInstruction(OpCodes.Call,
                AccessTools.DeclaredMethod(typeof(FarVoxelPublication), nameof(MarkPublication))));
            code.Insert(store - 1, new CodeInstruction(OpCodes.Call, address));
            code.InsertRange(setup, new[] {
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, voxels),
                new CodeInstruction(OpCodes.Ldloc_0), new CodeInstruction(OpCodes.Ldloc_1),
                new CodeInstruction(OpCodes.Ldloc_2), new CodeInstruction(OpCodes.Call, address),
                new CodeInstruction(OpCodes.Call, read), new CodeInstruction(OpCodes.Stloc_3),
                new CodeInstruction(OpCodes.Ldloc_3), new CodeInstruction(OpCodes.Brtrue, published)
            });
            return code;
        }
#endif
    }
}
