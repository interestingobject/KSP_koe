using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

[assembly: KSPAssembly("KOE.DragCubeSharedMeshBounds", 0, 17, 7)]

namespace Koe.ResourceLifetime
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class DragCubeSharedMeshBounds : MonoBehaviour
    {
        private static readonly Guid VerifiedLoader = new Guid("62bb7f54-2099-4f40-9a34-377c091e8538");
        [ThreadStatic] private static bool canReadShared;

        private void Awake()
        {
            if (!StartupOptions.Enabled("community-loading")) return;
            var generator = AccessTools.TypeByName("KSPCommunityFixes.Performance.DragCubeGeneration");
            if (generator == null || generator.Module.ModuleVersionId != VerifiedLoader) return;
            var analyze = AccessTools.DeclaredMethod(generator, "AnalyzeDragRenderers");
            var render = AccessTools.DeclaredMethod(generator, "RenderDragCubeImmediate", new[] { typeof(Part), typeof(string) });
            if (analyze == null || render == null) return;

            var self = typeof(DragCubeSharedMeshBounds);
            var harmony = new Harmony("koe.kspcf.drag-cube-shared-mesh-bounds");
            harmony.Patch(render, prefix: new HarmonyMethod(self, nameof(BeginBounds)),
                finalizer: new HarmonyMethod(self, nameof(EndBounds)));
            harmony.Patch(analyze, transpiler: new HarmonyMethod(self, nameof(SelectBounds)));
            Debug.Log("[KOE Drag Cube Bounds] Shared mesh bounds enabled for default drag cubes.");
        }

        private static void BeginBounds(Part __0, string __1, out bool __state)
        {
            __state = canReadShared;
            canReadShared = __0 != null && __1 == "Default";
            if (!canReadShared) return;

            var modules = __0.Modules;
            for (int index = 0; index < modules.Count; ++index)
            {
                if (!(modules[index] is IMultipleDragCube)) continue;
                canReadShared = false;
                break;
            }
        }

        private static Exception EndBounds(Exception __exception, bool __state)
        {
            canReadShared = __state;
            return __exception;
        }

        private static IEnumerable<CodeInstruction> SelectBounds(IEnumerable<CodeInstruction> instructions)
        {
            var instanceMesh = AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.mesh));
            var getBounds = AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.bounds));
            var body = instructions.ToList();
            int meshCall = -1;
            for (int index = 0; index + 1 < body.Count; ++index)
            {
                if (!body[index].Calls(instanceMesh) || !body[index + 1].Calls(getBounds)) continue;
                if (meshCall >= 0) return body;
                meshCall = index;
            }

            if (meshCall < 0) return body;
            body[meshCall].opcode = OpCodes.Call;
            body[meshCall].operand = AccessTools.DeclaredMethod(typeof(DragCubeSharedMeshBounds), nameof(MeshForReading));
            return body;
        }

        private static Mesh MeshForReading(MeshFilter filter)
        {
            if (canReadShared)
            {
                var shared = filter.sharedMesh;
                if (shared != null) return shared;
            }
            return filter.mesh;
        }
    }
}
