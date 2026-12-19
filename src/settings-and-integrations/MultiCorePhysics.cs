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
    public sealed class MultiCorePhysicsStartup : MonoBehaviour
    {
        private bool subscribed;

        private IEnumerator Start()
        {
            // FlightPasses acquires its Harmony ownership in another MainMenu
            // addon's Awake. Check after that startup sequence has finished.
            yield return null;
            subscribed = MultiCorePhysics.Install(SceneRequested);
            if (subscribed) DontDestroyOnLoad(gameObject);
            else StartupOptions.Disarm(this);
        }

        private void SceneRequested(GameScenes destination)
        {
            MultiCorePhysics.ReleaseBuffers(destination);
        }

        private void OnDestroy()
        {
            if (subscribed)
            {
                GameEvents.onGameSceneLoadRequested.Remove(SceneRequested);
                MultiCorePhysics.DisposeBatch();
            }
        }
    }
#endif

    internal static class MultiCorePhysics
    {
#if KOE_RETOOLED
        internal static string UnavailableReason { get { return "Available on the supported Windows build of KSP 1.12.5."; } }
        internal static string RunningStatus { get { return null; } }
#else
        private const int MinimumParts = 160;
        private const string Owner = "koe.experimental.multicore-physics";
        private const string FlightPassesOwner = "StockOverEngineering.FlightPasses";
        private static readonly string[] OcclusionMethods = {
            "UpdateOcclusionSolar", "UpdateOcclusionBody", "UpdateOcclusionConvection"
        };
        private static readonly Guid StockBuild = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");
        private static readonly Guid FlightPassesBuild = new Guid("4b979d27-f28a-4a82-a8a4-ae4bb1010533");
        private static PhysicsWorkerPool workers;
        private static Vector3d batchAxis;
        private static object batchPlane;
        private static readonly Action<int, int> CalculateBatch = CalculateRange;

        private delegate Envelope Project(ref Matrix4x4 matrix, Vector3 center, Vector3 size, Vector3d axis, object plane);
        private delegate Vector3d WorldAnchor(ref Matrix4x4 matrix, Vector3 center);
        private static Func<Vector3d, object> createPlane;
        private static Project project;
        private static WorldAnchor worldAnchor;
        private static AccessTools.FieldRef<FlightIntegrator, int> thermalCount;
        private static Snapshot[] inputs = new Snapshot[0];
        private static Result[] results = new Result[0];
        private static int mainThread;
        private static bool installed, processed;
        private static string unavailable, failure;

        internal static string RunningStatus
        {
            get
            {
                if (!installed || failure != null) return null;
                return processed ? "Ran on this flight." : "Waiting for an eligible heat shielding pass.";
            }
        }

        internal static string UnavailableReason
        {
            get { return failure ?? unavailable; }
        }

        private static string CheckAvailability(Assembly assembly)
        {
            if (Application.platform != RuntimePlatform.WindowsPlayer ||
                typeof(FlightIntegrator).Module.ModuleVersionId != StockBuild)
                return "Available on the supported Windows build of KSP 1.12.5.";
            if (Environment.ProcessorCount < 2)
                return "Requires a CPU with at least two cores.";
            if (!StartupOptions.Enabled("physics"))
                return "Enable Physics & Aerodynamics and restart KSP to use this setting.";
            if (assembly == null) return "Requires the matching KOE flight physics module.";
            return OwnsOcclusion(assembly) ? null : "The KOE flight integrator does not own all three heat shielding passes.";
        }

        internal static bool Install(EventData<GameScenes>.OnEvent sceneRequested)
        {
            Assembly assembly = FindFlightPasses();
            unavailable = CheckAvailability(assembly);
            if (!StartupOptions.Enabled(StartupOptions.MultiCorePhysics))
                return false;

            if (unavailable != null)
            {
                Debug.LogWarning("[KOE Physics] " + unavailable);
                return false;
            }

            MethodInfo target = null;
            var harmony = new Harmony(Owner);
            try
            {
                target = AccessTools.DeclaredMethod(assembly.GetType("Soe.FlightPasses.FlightPipeline", true),
                    "PrepareVisibilityOrder", new[] { typeof(FlightIntegrator), typeof(List<OcclusionData>), typeof(Vector3d) });
                if (target == null || Harmony.GetPatchInfo(target) != null)
                    throw new InvalidOperationException("Heat shielding projection already patched or unavailable.");
                BindProjection(assembly);
                thermalCount = AccessTools.FieldRefAccess<FlightIntegrator, int>("partThermalDataCount");
                mainThread = Thread.CurrentThread.ManagedThreadId;
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(MultiCorePhysics), nameof(PrepareVisibilityOrder)));
                installed = true;
                GameEvents.onGameSceneLoadRequested.Add(sceneRequested);
                return true;
            }
            catch (Exception error)
            {
                installed = false;
                failure = "The heat shielding experiment could not start. See KSP.log.";
                if (target != null) harmony.Unpatch(target, HarmonyPatchType.Prefix, Owner);
                Debug.LogWarning("[KOE Physics] Could not enable multi-core heat shielding: " + error.GetBaseException());
                return false;
            }
        }

        private static bool OwnsOcclusion(Assembly assembly)
        {
            foreach (string name in OcclusionMethods)
            {
                var method = AccessTools.DeclaredMethod(typeof(FlightIntegrator), name, Type.EmptyTypes);
                var patches = method == null ? null : Harmony.GetPatchInfo(method);
                if (patches == null || patches.Owners.Count != 1 ||
                    !patches.Transpilers.Any(patch => patch.owner == FlightPassesOwner &&
                        patch.PatchMethod.DeclaringType.Assembly == assembly))
                    return false;
            }
            return true;
        }

        internal static void ReleaseBuffers(GameScenes destination)
        {
            DisposeBatch();
            processed = false;
            if (destination == GameScenes.FLIGHT && !OwnsOcclusion(FindFlightPasses()))
            {
                failure = "Flight patch ownership changed. The experiment is using the serial path.";
                Debug.LogWarning("[KOE Physics] " + failure);
            }
        }

        internal static void DisposeBatch()
        {
            if (workers != null)
            {
                workers.Dispose();
                workers = null;
            }
            inputs = new Snapshot[0];
            results = new Result[0];
            batchPlane = null;
        }

        private static Assembly FindFlightPasses()
        {
            return AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
                assembly.GetName().Name == "SOE.FlightPasses" && assembly.ManifestModule.ModuleVersionId == FlightPassesBuild);
        }

        private static bool PrepareVisibilityOrder(FlightIntegrator __0, List<OcclusionData> __1, Vector3d __2)
        {
            if (failure != null || Thread.CurrentThread.ManagedThreadId != mainThread)
                return true;

            int count = thermalCount(__0);
            if (count < MinimumParts || __1.Count != count) return true;
            try
            {
                if (inputs.Length < count)
                {
                    int capacity = Math.Max(count, inputs.Length * 2);
                    inputs = new Snapshot[capacity];
                    results = new Result[capacity];
                }
                object plane = createPlane(__2);
                for (int i = count - 1; i >= 0; --i)
                {
                    var entry = __1[i];
                    var part = entry.part;
                    if (part == null || part.partTransform == null) return true;
                    var cubes = part.DragCubes;
                    if (cubes == null) return true;
                    inputs[i] = new Snapshot
                    {
                        Center = cubes.WeightedCenter,
                        Matrix = part.partTransform.localToWorldMatrix,
                        Size = cubes.WeightedSize,
                        Area = cubes.CrossSectionalArea,
                        Taper = cubes.TaperDot,
                        Depth = cubes.Depth
                    };
                }

                int lanes = PhysicsWorkerPool.SelectLaneCount(count, Environment.ProcessorCount);
                batchAxis = __2;
                batchPlane = plane;
                try
                {
                    if (lanes == 1) CalculateRange(0, count);
                    else
                    {
                        if (workers == null) workers = new PhysicsWorkerPool();
                        workers.Run(count, lanes, CalculateBatch);
                    }
                }
                finally
                {
                    batchPlane = null;
                }
            }
            catch (Exception error)
            {
                DisposeBatch();
                failure = "The heat shielding experiment reverted to the serial path. See KSP.log.";
                Debug.LogWarning("[KOE Physics] Returning to serial heat shielding: " + error.GetBaseException());
                return true;
            }

            // Publish in the same order as the serial flight pass, then use its sort condition.
            bool needsSort = false;
            double previousDepth = double.PositiveInfinity;
            for (int i = count - 1; i >= 0; --i)
            {
                var entry = __1[i];
                var input = inputs[i];
                var output = results[i];
                entry.boundsCenter = input.Center;
                entry.minimumDot = output.Bounds.MinDepth;
                entry.maximumDot = output.Bounds.MaxDepth;
                entry.centroidDot = output.Centroid;
                entry.projectedCenter = output.Center;
                entry.minExtents = new Vector2((float)output.Bounds.MinX, (float)output.Bounds.MinZ);
                entry.maxExtents = new Vector2((float)output.Bounds.MaxX, (float)output.Bounds.MaxZ);
                entry.extents = (entry.maxExtents - entry.minExtents) * 0.5f;
                entry.center = entry.minExtents + entry.extents;
                entry.projectedArea = input.Area;
                entry.projectedRadius = output.Radius;
                entry.invFineness = input.Taper;
                entry.maxWidthDepth = input.Depth;
                needsSort |= previousDepth < entry.maximumDot;
                previousDepth = entry.maximumDot;
            }
            if (needsSort) __1.Sort();
            if (!processed)
            {
                processed = true;
                Debug.Log("[KOE Physics] Parallel heat shielding completed for " + count + " parts.");
            }
            return false;
        }

        private static void CalculateRange(int begin, int end)
        {
            for (int i = begin; i < end; ++i)
                results[i] = Calculate(inputs[i], batchAxis, batchPlane);
        }

        private static Result Calculate(Snapshot input, Vector3d axis, object plane)
        {
            var bounds = project(ref input.Matrix, input.Center, input.Size, axis, plane);
            var anchor = worldAnchor(ref input.Matrix, input.Center);
            double centroid = Vector3d.Dot(anchor, axis);
            return new Result
            {
                Bounds = bounds,
                Centroid = centroid,
                Center = anchor - centroid * axis,
                Radius = Math.Sqrt(input.Area / Math.PI)
            };
        }

        private static void BindProjection(Assembly assembly)
        {
            var projection = assembly.GetType("Soe.FlightPasses.OcclusionProjection", true);
            var method = AccessTools.DeclaredMethod(projection, "Project");
            var plane = projection.GetNestedType("Plane", BindingFlags.Public | BindingFlags.NonPublic);
            var rotation = AccessTools.DeclaredMethod(assembly.GetType("Soe.FlightPasses.FlightMath", true), "ProjectionRotation");
            var planeConstructor = AccessTools.Constructor(plane, new[] { rotation.ReturnType });
            worldAnchor = (WorldAnchor)Delegate.CreateDelegate(typeof(WorldAnchor), AccessTools.DeclaredMethod(projection, "WorldAnchor"));

            // Reuse the reviewed numeric kernel. The bridge copies its internal plane and returns only value data.
            var makePlane = new DynamicMethod("MakeKoeProjectionPlane", typeof(object), new[] { typeof(Vector3d) }, projection, true);
            var il = makePlane.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, AccessTools.PropertyGetter(typeof(Vector3d), "up"));
            il.Emit(OpCodes.Call, rotation);
            il.Emit(OpCodes.Newobj, planeConstructor);
            il.Emit(OpCodes.Box, plane);
            il.Emit(OpCodes.Ret);
            createPlane = (Func<Vector3d, object>)makePlane.CreateDelegate(typeof(Func<Vector3d, object>));

            var bridge = new DynamicMethod("ProjectKoeEnvelope", typeof(Envelope),
                new[] { typeof(Matrix4x4).MakeByRefType(), typeof(Vector3), typeof(Vector3), typeof(Vector3d), typeof(object) },
                projection, true);
            il = bridge.GetILGenerator();
            var localPlane = il.DeclareLocal(plane);
            var bounds = il.DeclareLocal(method.ReturnType);
            il.Emit(OpCodes.Ldarg_S, (byte)4);
            il.Emit(OpCodes.Unbox_Any, plane);
            il.Emit(OpCodes.Stloc, localPlane);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Ldloca, localPlane);
            il.Emit(OpCodes.Call, method);
            il.Emit(OpCodes.Stloc, bounds);
            foreach (var name in new[] { "MinX", "MinZ", "MaxX", "MaxZ", "MinDepth", "MaxDepth" })
            {
                il.Emit(OpCodes.Ldloca, bounds);
                il.Emit(OpCodes.Ldfld, AccessTools.DeclaredField(method.ReturnType, name));
            }
            il.Emit(OpCodes.Newobj, typeof(Envelope).GetConstructors()[0]);
            il.Emit(OpCodes.Ret);
            project = (Project)bridge.CreateDelegate(typeof(Project));
        }

        private struct Snapshot
        {
            internal Matrix4x4 Matrix;
            internal Vector3 Center, Size;
            internal double Area, Taper, Depth;
        }

        private struct Result
        {
            internal Envelope Bounds;
            internal Vector3 Center;
            internal double Centroid, Radius;
        }

        private struct Envelope
        {
            internal readonly double MinX, MinZ, MaxX, MaxZ, MinDepth, MaxDepth;

            public Envelope(double minX, double minZ, double maxX, double maxZ, double minDepth, double maxDepth)
            {
                MinX = minX;
                MinZ = minZ;
                MaxX = maxX;
                MaxZ = maxZ;
                MinDepth = minDepth;
                MaxDepth = maxDepth;
            }
        }
#endif
    }
}
