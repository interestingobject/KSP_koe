using System;
#if !KOE_RETOOLED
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
#if !KOE_RETOOLED
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class RadiantVisibilityGraphStartup : MonoBehaviour
    {
        private bool subscribed;

        private IEnumerator Start()
        {
            yield return null;
            subscribed = RadiantVisibilityGraph.Install();
            if (subscribed)
            {
                GameEvents.onGameSceneLoadRequested.Add(SceneRequested);
                DontDestroyOnLoad(gameObject);
            }
            else StartupOptions.Disarm(this);
        }

        private void SceneRequested(GameScenes destination) { RadiantVisibilityGraph.ReleaseBuffers(); }

        private void OnDestroy()
        {
            if (!subscribed) return;
            GameEvents.onGameSceneLoadRequested.Remove(SceneRequested);
            RadiantVisibilityGraph.ReleaseBuffers();
        }
    }
#endif

    internal static class RadiantVisibilityGraph
    {
#if KOE_RETOOLED
        internal static string UnavailableReason { get { return "Available on the supported KSP 1.12.5 flight integrator."; } }
        internal static string RunningStatus { get { return null; } }
#else
        private const int MinimumParts = 160;
        private const string Owner = "koe.experimental.radiant-visibility-graph";
        private const string PipelineOwner = "StockOverEngineering.FlightPasses";
        private const string VisibilityContract = "6BB03A4FD5A4855AE0E2D403C4257DAA79A045DD04812BAFE1E1232B83D605C7";
        private const string CoverageContract = "485E0C41B5C48875A83C58FC18EDD7ABA3B24BC14E81A20D18EF9809A9069082";
        private const string CylinderContract = "58EBACB67DAC50B098EF42F6D1C5378FC4092110328CE0854CB2EA30B05239B7";
        private static AccessTools.FieldRef<FlightIntegrator, int> thermalCount;
        private static MethodInfo preparation, visibilityMethod;
        private static Assembly pipelineAssembly;
        private static RadiantSpatialIndex graph;
        private static int mainThread;
        private static string unavailable, failure;
        private static bool installed, processed, ownershipChecked;

        internal static string UnavailableReason { get { return failure ?? unavailable; } }
        internal static string RunningStatus
        {
            get
            {
                if (!installed || failure != null) return null;
                return processed ? "Ran on this flight." : "Waiting for an eligible radiant visibility pass.";
            }
        }

        private static bool OwnsPass(Assembly assembly, string name)
        {
            var method = AccessTools.DeclaredMethod(typeof(FlightIntegrator), name, Type.EmptyTypes);
            var patches = method == null ? null : Harmony.GetPatchInfo(method);
            return patches != null && patches.Transpilers.Count == 1 &&
                patches.Transpilers.Any(patch => patch.owner == PipelineOwner && patch.PatchMethod.DeclaringType.Assembly == assembly);
        }

        private static string CheckAvailability(Assembly assembly, MethodInfo target, MethodInfo overlap)
        {
            if (!StartupOptions.Enabled("physics")) return "Enable Physics & Aerodynamics and restart KSP.";
            if (assembly == null || target == null) return "Requires the KOE flight integrator.";
            if (!MethodContract.Matches(target, VisibilityContract) || !MethodContract.Matches(overlap, CoverageContract) ||
                !MethodContract.Matches(AccessTools.DeclaredMethod(typeof(OcclusionCylinder), "Setup"), CylinderContract))
                return "The radiant visibility calculation has changed.";
            if (!OwnsPass(assembly, "UpdateOcclusionSolar") || !OwnsPass(assembly, "UpdateOcclusionBody"))
                return "Another plugin owns the radiant visibility passes.";
            var patches = Harmony.GetPatchInfo(target);
            if (patches != null && patches.Transpilers.Count != 0) return "Another plugin modifies the radiant visibility calculation.";
            return null;
        }

        internal static bool Install()
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "SOE.FlightPasses");
            var pipeline = assembly == null ? null : assembly.GetType("Soe.FlightPasses.FlightPipeline");
            var rectangle = assembly == null ? null : assembly.GetType("Soe.FlightPasses.OcclusionRectangle");
            var target = pipeline == null ? null : AccessTools.DeclaredMethod(pipeline, "EvaluateRadiantVisibility");
            var overlap = rectangle == null ? null : AccessTools.DeclaredMethod(rectangle, "CoveredBy");
            unavailable = CheckAvailability(assembly, target, overlap);
            if (!StartupOptions.Enabled(StartupOptions.RadiantVisibilityGraph)) return false;
            if (unavailable != null)
            {
                Debug.LogWarning("[KOE Radiant Graph] " + unavailable);
                return false;
            }

            var harmony = new Harmony(Owner);
            try
            {
                preparation = AccessTools.DeclaredMethod(pipeline, "PrepareVisibilityOrder");
                visibilityMethod = target;
                pipelineAssembly = assembly;
                thermalCount = AccessTools.FieldRefAccess<FlightIntegrator, int>("partThermalDataCount");
                mainThread = Thread.CurrentThread.ManagedThreadId;
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(RadiantVisibilityGraph), nameof(InsertGraph)));
                installed = true;
                return true;
            }
            catch (Exception error)
            {
                failure = "Radiant visibility graph could not start. See KSP.log.";
                harmony.Unpatch(target, HarmonyPatchType.Transpiler, Owner);
                Debug.LogWarning("[KOE Radiant Graph] " + error.GetBaseException());
                return false;
            }
        }

        private static IEnumerable<CodeInstruction> InsertGraph(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            if (preparation == null || code.Count(x => x.Calls(preparation)) != 1)
                throw new InvalidOperationException("Unique visibility preparation call was not found");
            int at = code.FindIndex(x => x.Calls(preparation)) + 1;
            Label serial = generator.DefineLabel();
            code[at].labels.Add(serial);
            code.InsertRange(at, new[] {
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Ldarg_2), new CodeInstruction(OpCodes.Ldarg_S, (byte)4),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(RadiantVisibilityGraph), nameof(TryEvaluate))),
                new CodeInstruction(OpCodes.Brfalse, serial), new CodeInstruction(OpCodes.Ret)
            });
            return code;
        }

        internal static void ReleaseBuffers()
        {
            graph = null;
            processed = false;
            ownershipChecked = false;
        }

        private static bool TryEvaluate(FlightIntegrator flight, List<OcclusionData> parts, OcclusionCylinder[] visible, bool body)
        {
            if (failure != null || Thread.CurrentThread.ManagedThreadId != mainThread) return false;
            int count = thermalCount(flight);
            if (count < MinimumParts || parts.Count != count || visible.Length < count) return false;

            if (!ownershipChecked)
            {
                var patches = Harmony.GetPatchInfo(visibilityMethod);
                if (!OwnsPass(pipelineAssembly, "UpdateOcclusionSolar") || !OwnsPass(pipelineAssembly, "UpdateOcclusionBody") ||
                    patches == null || patches.Transpilers.Count != 1 || patches.Transpilers[0].owner != Owner)
                {
                    failure = "The radiant visibility method has been modified by another transpiler.";
                    Debug.LogWarning("[KOE Radiant Graph] " + failure);
                    return false;
                }
                ownershipChecked = true;
            }

            try
            {
                if (graph == null) graph = new RadiantSpatialIndex();
                graph.Resize(count);
                for (int rank = 0; rank < count; rank++)
                {
                    OcclusionData part = parts[count - 1 - rank];
                    if (part == null || part.ptd == null) return false;
                    graph.Set(rank, new RadiantSpatialIndex.Projection
                    {
                        Left = part.minExtents.x, Bottom = part.minExtents.y,
                        Right = part.maxExtents.x, Top = part.maxExtents.y,
                        X = part.center.x, Y = part.center.y,
                        ExtentX = part.extents.x, ExtentY = part.extents.y
                    });
                }
                if (!graph.Evaluate(body)) return false;

                // Validate every object that will be published before making
                // any changes to the flight state.
                for (int rank = 0; rank < count; rank++)
                {
                    if (graph.Result(rank) <= 0.0) continue;
                    OcclusionData part = parts[count - 1 - rank];
                    if ((body ? part.bodyCyl : part.sunCyl) == null) return false;
                }
            }
            catch (Exception error)
            {
                graph = null;
                failure = "Returning to the original radiant visibility pass. See KSP.log.";
                Debug.LogWarning("[KOE Radiant Graph] " + error.GetBaseException());
                return false;
            }

            int written = 0;
            for (int rank = 0; rank < count; rank++)
            {
                OcclusionData part = parts[count - 1 - rank];
                double area = graph.Result(rank);
                if (body) part.ptd.bodyAreaMultiplier = area;
                else part.ptd.sunAreaMultiplier = area;
                if (!(area <= 0.0))
                {
                    var cylinder = body ? part.bodyCyl : part.sunCyl;
                    cylinder.Setup(part);
                    visible[written++] = cylinder;
                }
            }
            if (!processed)
            {
                processed = true;
                Debug.Log("[KOE Radiant Graph] Spatial visibility completed for " + count + " parts.");
            }
            return true;
        }
#endif
    }
}
