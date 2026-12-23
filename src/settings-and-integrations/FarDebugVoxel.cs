using System;
#if !KOE_RETOOLED || KOE_RETOOLED_STABLE_FAR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
#endif

namespace Soe.Menu
{
#if !KOE_RETOOLED || KOE_RETOOLED_STABLE_FAR
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class FarDebugVoxelStartup : MonoBehaviour
    {
        private IEnumerator Start()
        {
            yield return null;
            if (StartupOptions.Enabled(StartupOptions.FarDebugVoxel))
                FarDebugVoxel.Install();
            StartupOptions.Disarm(this);
        }
    }
#endif

    internal static class FarDebugVoxel
    {
#if KOE_RETOOLED && !KOE_RETOOLED_STABLE_FAR
        internal static string UnavailableReason { get { return "Requires the reviewed FAR voxel build on KSP 1.12.5."; } }
        internal static string RunningStatus { get { return null; } }
#else
        private const string Owner = "koe.experimental.far-debug-voxel";
        private const string ConstructorContract = "B0E1608D7116BEB8F639DB384408B1F21B866F6F1B86A6C4E80013E5027C478D";
        private const string CreateContract = "EBD25BC4B720C01B7B5E14CA1E2B9BF367F1EB0CB00EA922780FC12DEDA2BE0D";
        private const string VisualizeContract = "420C932F52586D642077F07C90286D8339D8458AB490381C44CF79155A5EB624";
        private const string ClearContract = "7E3F0E9293B4E0D93F018FFB2B077ADDE8519A422D7D16690E0DB6732C734F3A";
        private static readonly ConditionalWeakTable<object, DeferredMesh> Pending =
            new ConditionalWeakTable<object, DeferredMesh>();
        private static MethodInfo dispatch;
        private static bool checkedAvailability, installed;
        private static volatile bool ran;
        private static string unavailable;

        private sealed class DeferredMesh
        {
            private readonly object pool;
            private readonly Action create;
            private bool created;

            internal DeferredMesh(object pool, Action create)
            {
                this.pool = pool;
                this.create = create;
            }

            internal void Ensure()
            {
                // The original callback remains on FAR's main-thread dispatcher.
                // Competing callers serialize at the dispatcher, without holding
                // a lock while waiting for Unity's main thread.
                var run = (Action<Action>)Delegate.CreateDelegate(typeof(Action<Action>), pool, dispatch);
                run(() =>
                {
                    if (created) return;
                    create();
                    created = true;
                });
            }
        }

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
            get { return !installed ? null : ran ? "Debug mesh creation deferred." : "Waiting for FAR voxelization."; }
        }

        private static MethodBase[] CheckTarget()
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
            var constructor = AccessTools.DeclaredConstructor(voxel, new[] { typeof(Vessel) });
            var visualize = AccessTools.DeclaredMethod(voxel, "VisualizeVoxel");
            var clear = AccessTools.DeclaredMethod(voxel, "ClearVisualVoxels");
            var closure = voxel.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                .FirstOrDefault(m => m.Name == "<.ctor>b__0");
            var pool = assembly.GetType("FerramAerospaceResearch.FARThreading.VoxelizationThreadpool");
            dispatch = pool == null ? null : AccessTools.DeclaredMethod(pool, "RunOnMainThread", new[] { typeof(Action) });
            bool reviewed = MethodContract.Matches(constructor, ConstructorContract) &&
                MethodContract.Matches(closure, CreateContract) && MethodContract.Matches(visualize, VisualizeContract) &&
                MethodContract.Matches(clear, ClearContract);
#if KOE_RETOOLED_STABLE_FAR
            // FAR 0.17.0.13 still creates its debug mesh in the constructor,
            // but visualization now uses the revised DebugVoxel builder.
            reviewed |= MethodContract.Matches(constructor, "F539547E76C3A75C54D1A3EDB73BC6CAA8A1519DF0CE0BD2B60713D9AE58C373") &&
                MethodContract.Matches(closure, "A3D13179BA48B840DB7F4B4393DE74ED9B167C08BD2808013C861BD14580BA1B") &&
                MethodContract.Matches(visualize, "D40E7DE73DC6FEE9FD9BE35A4B998D319C5B83635E961B87CD218CE8AA69E643") &&
                MethodContract.Matches(clear, "F22686628183323F73336FD5755B5B34EFB2C103FC1B0527305FDAC137DF3CD0");
            reviewed |= MethodContract.Matches(constructor, "10FF7BCB250855D13FFF756C7AF4FBA950AA1A052815337877B9E9F62D075FE9") &&
                MethodContract.Matches(closure, "A3D13179BA48B840DB7F4B4393DE74ED9B167C08BD2808013C861BD14580BA1B") &&
                MethodContract.Matches(visualize, "9CAC0EAC2F625EF77B0DB8AE97DB88DCAC89E268EAEF032F5630F65C37C97813") &&
                MethodContract.Matches(clear, "F3F346983216B7056FACA41EBAC63DACCD0E3E2B279D7BADC15F30E8D815C94E");
#endif
            if (dispatch == null || !reviewed)
            {
                unavailable = "Requires the reviewed FAR debug voxel lifecycle.";
                return null;
            }
            var targets = new MethodBase[] { constructor, visualize, clear, closure };
            unavailable = targets.Any(ForeignPatch) ? "Another plugin modifies FAR's debug voxel lifecycle." : null;
            return targets;
        }

        private static bool ForeignPatch(MethodBase method)
        {
            var info = Harmony.GetPatchInfo(method);
            return info != null && info.Owners.Any(x => x != Owner);
        }

        internal static void Install()
        {
            var targets = CheckTarget();
            if (unavailable != null || installed) return;
            var harmony = new Harmony(Owner);
            try
            {
                harmony.Patch(targets[1], prefix: new HarmonyMethod(typeof(FarDebugVoxel), nameof(EnsureMesh)));
                harmony.Patch(targets[0], transpiler: new HarmonyMethod(typeof(FarDebugVoxel), nameof(Rewrite)));
                installed = true;
                Debug.Log("[KOE FAR Debug Voxels] Debug mesh creation deferred until requested.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                unavailable = "Could not bind FAR debug voxel lifecycle. See KSP.log.";
                Debug.LogWarning("[KOE FAR Debug Voxels] " + error);
            }
        }

        private static void Defer(object pool, Action action, object voxel)
        {
            Pending.Add(voxel, new DeferredMesh(pool, action));
            ran = true;
        }

        private static void EnsureMesh(object __instance)
        {
            DeferredMesh mesh;
            if (!Pending.TryGetValue(__instance, out mesh)) return;
            mesh.Ensure();
            Pending.Remove(__instance);
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var calls = code.Where(c => c.Calls(dispatch)).ToArray();
            if (calls.Length != 1 || calls[0].labels.Count != 0 || calls[0].blocks.Count != 0)
                throw new InvalidOperationException("Unexpected FAR debug mesh constructor.");
            int index = code.IndexOf(calls[0]);
            calls[0].opcode = OpCodes.Call;
            calls[0].operand = AccessTools.DeclaredMethod(typeof(FarDebugVoxel), nameof(Defer));
            code.Insert(index, new CodeInstruction(OpCodes.Ldarg_0));
            return code;
        }
#endif
    }
}
