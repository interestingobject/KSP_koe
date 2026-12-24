using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

namespace Koe.Retooled
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class RetooledRadiantGraph : MonoBehaviour
    {
        private const string Owner = "koe.retooled.radiant-graph";
        private const int MinimumParts = 100;
        private static RadiantSpatialIndex graph;
        private static bool installed, failed;
        public static long Passes { get; private set; }

        private static MethodInfo Solar { get { return AccessTools.DeclaredMethod(typeof(FlightIntegrator), "UpdateOcclusionSolar"); } }
        private static MethodInfo Body { get { return AccessTools.DeclaredMethod(typeof(FlightIntegrator), "UpdateOcclusionBody"); } }

        internal static string UnavailableReason
        {
            get
            {
                if (failed) return "The Retooled radiant graph returned to the original visibility pass.";
                if (installed) return null;
                if (!Reviewed(Solar, "E5E7D10B9FE00F440E279A2C0D482986619A796BCF548E693DC810AFD6A1318E") ||
                    !Reviewed(Body, "AA6750EA68DA2FAE97342545B552882D2A52657E0D888BFDB64050E1CB0C6108") ||
                    !Reviewed(AccessTools.DeclaredMethod(typeof(OcclusionCylinder), "Setup"), "EFB841C4AC17BC6A30BB4DF49A9856AAF4C6DE493ED3AB47684D722968BCFB97") ||
                    !Reviewed(AccessTools.DeclaredMethod(typeof(OcclusionData), "GetCylinderOcclusion"), "C51D35304CCC6238D5B3023B2C118E91B8684EA02B34E2002AB571518C066B6B") ||
                    !Reviewed(AccessTools.DeclaredMethod(typeof(OcclusionData), "GetRectRectOverlap"), "54B8DFE5374FF71EB46FA085DF9EA2424B5D6886204EDFE9B84129304057981B") ||
                    !Reviewed(AccessTools.DeclaredMethod(typeof(OcclusionData), "RectRectIntersection"), "C1D918CC5A0645596AED19505CEDE4EFC6FD6F98B3C597C9A4FDEFF1894BB4BD"))
                    return "Requires the reviewed Retooled radiant visibility methods.";
                return null;
            }
        }

        private static bool Reviewed(MethodInfo method, string fingerprint)
        {
            return MethodContract.Matches(method, fingerprint) && Harmony.GetPatchInfo(method) == null;
        }

        private void Awake()
        {
            if (!StartupOptions.Enabled("physics") || !StartupOptions.Enabled(StartupOptions.RadiantVisibilityGraph)) return;
            string reason = UnavailableReason;
            if (reason != null) { Debug.LogWarning("[KOE Retooled Radiant] " + reason); return; }
            var harmony = new Harmony(Owner);
            try
            {
                var transpiler = new HarmonyMethod(typeof(RetooledRadiantGraph), nameof(InsertGraph));
                harmony.Patch(Solar, transpiler: transpiler);
                harmony.Patch(Body, transpiler: transpiler);
                installed = true;
                GameEvents.onGameSceneLoadRequested.Add(SceneRequested);
                DontDestroyOnLoad(gameObject);
                Debug.Log("[KOE Retooled Radiant] Spatial visibility graph installed.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                failed = true;
                Debug.LogWarning("[KOE Retooled Radiant] " + error.GetBaseException());
            }
        }

        private static IEnumerable<CodeInstruction> InsertGraph(IEnumerable<CodeInstruction> instructions,
            ILGenerator generator, MethodBase __originalMethod)
        {
            var code = instructions.ToList();
            var projection = AccessTools.DeclaredMethod(typeof(FlightIntegrator), "UpdateOcclusionProjections");
            int call = code.FindIndex(instruction => instruction.Calls(projection));
            if (call < 0 || code.Count(instruction => instruction.Calls(projection)) != 1 ||
                call + 2 >= code.Count || code[call + 1].opcode != OpCodes.Stloc_0)
                throw new InvalidOperationException("The reviewed radiant projection boundary was not found.");
            bool body = __originalMethod.Name == "UpdateOcclusionBody";
            string suffix = body ? "Body" : "Sun";
            var parts = AccessTools.DeclaredField(typeof(FlightIntegrator), "occlusion" + suffix);
            var visible = AccessTools.DeclaredField(typeof(FlightIntegrator), "occluders" + suffix);
            var count = AccessTools.DeclaredField(typeof(FlightIntegrator), "occluders" + suffix + "Count");
            if (parts == null || visible == null || count == null) throw new MissingFieldException("Retooled radiant state");
            Label stock = generator.DefineLabel();
            code[call + 2].labels.Add(stock);
            code.InsertRange(call + 2, new[] {
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, parts),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, visible),
                new CodeInstruction(OpCodes.Ldloc_0), new CodeInstruction(OpCodes.Ldc_I4_1), new CodeInstruction(OpCodes.Add),
                new CodeInstruction(body ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldflda, count),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(RetooledRadiantGraph), nameof(TryResolve))),
                new CodeInstruction(OpCodes.Brfalse, stock), new CodeInstruction(OpCodes.Ret)
            });
            return code;
        }

        private static bool TryResolve(List<OcclusionData> parts, OcclusionCylinder[] visible, int count, bool body, ref int countVisible)
        {
            if (failed || count < MinimumParts || parts.Count != count || visible == null || visible.Length < count) return false;
            try
            {
                if (graph == null) graph = new RadiantSpatialIndex();
                graph.Resize(count);
                for (int rank = 0; rank < count; rank++)
                {
                    var data = parts[count - 1 - rank];
                    if (data == null || data.ptd == null) return false;
                    graph.Set(rank, new RadiantSpatialIndex.Projection { Left = data.minExtents.x, Bottom = data.minExtents.y,
                        Right = data.maxExtents.x, Top = data.maxExtents.y, X = data.center.x, Y = data.center.y,
                        ExtentX = data.extents.x, ExtentY = data.extents.y });
                }
                if (!graph.Evaluate(body)) return false;
                for (int rank = 0; rank < count; rank++)
                {
                    var data = parts[count - 1 - rank];
                    if (graph.Result(rank) > 0.0 && (body ? data.bodyCyl : data.sunCyl) == null) return false;
                }
            }
            catch (Exception error)
            {
                failed = true;
                Debug.LogWarning("[KOE Retooled Radiant] " + error.GetBaseException());
                return false;
            }
            int written = 0;
            for (int rank = 0; rank < count; rank++)
            {
                var data = parts[count - 1 - rank];
                double area = graph.Result(rank);
                if (body) data.ptd.bodyAreaMultiplier = area;
                else data.ptd.sunAreaMultiplier = area;
                if (area > 0.0)
                {
                    var cylinder = body ? data.bodyCyl : data.sunCyl;
                    cylinder.Setup(data);
                    visible[written++] = cylinder;
                }
            }
            countVisible = written;
            Passes++;
            return true;
        }

        private void SceneRequested(GameScenes destination) { graph = null; }
        private void OnDestroy()
        {
            if (!installed) return;
            GameEvents.onGameSceneLoadRequested.Remove(SceneRequested);
            graph = null;
        }
    }
}
