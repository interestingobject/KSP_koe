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
    public sealed class ShockConvectionStartup : MonoBehaviour
    {
        private bool subscribed;

        private IEnumerator Start()
        {
            yield return null;
            subscribed = ShockConvectionCache.Install();
            if (subscribed)
            {
                GameEvents.onGameSceneLoadRequested.Add(Release);
                DontDestroyOnLoad(gameObject);
            }
            else StartupOptions.Disarm(this);
        }

        private void Release(GameScenes scene) { ShockConvectionCache.Release(scene); }

        private void OnDestroy()
        {
            if (!subscribed) return;
            GameEvents.onGameSceneLoadRequested.Remove(Release);
            ShockConvectionCache.Release(GameScenes.MAINMENU);
        }
    }
#endif

    internal static class ShockConvectionCache
    {
#if KOE_RETOOLED
        internal static string UnavailableReason { get { return "Requires the KSP 1.12.5 flight integrator."; } }
        internal static string RunningStatus { get { return null; } }
#else
        private const string Owner = "koe.experimental.shock-convection-cache";
        private const string PipelineOwner = "StockOverEngineering.FlightPasses";
        private const string BlendContract = "748D6BC0263851DC0A7DCD684E2543573194C6BDE6F94B32D4B6BD640E368E74";
        private const string VisibilityContract = "8CE560E113D412591E6C2A2BEDE5D9A215E46A465B8FA7E7E5664110BD88AD8F";
        private const string SetupContract = "7796F9A34E8C7E68A7242DE8331E6BDA5376727B4B40D914EBBC4CE213A49087";
        private const string IntersectionContract = "47A3AA1A93F3D9E07AAF2A58FC29EFC25A6E34F13E96246F305C5949CB4EAC72";
        private const string CoverageContract = "485E0C41B5C48875A83C58FC18EDD7ABA3B24BC14E81A20D18EF9809A9069082";
        private static string unavailable;
        private static bool installed, active, processed, applied, availabilityChecked, ownershipChecked;
        private static int mainThread;
        private static MethodInfo blend, visibility, intersection, setup, coverage, write;
        private static Assembly pipelineAssembly;
        private static Func<double, double, double, double> areaOfIntersection;
        private static AccessTools.FieldRef<FlightIntegrator, int> thermalCount;
        private static ShockConvectionMath cache;

        internal static string UnavailableReason
        {
            get
            {
                if (!availabilityChecked) CheckTargets();
                return unavailable;
            }
        }
        internal static string RunningStatus
        {
            get { return installed && unavailable == null ? processed ? "Ran on this flight." : "Waiting for a supersonic vessel." : null; }
        }

        private static bool ForeignOwner(MethodInfo method)
        {
            var patches = Harmony.GetPatchInfo(method);
            return patches != null && patches.Owners.Any(owner => owner != Owner);
        }

        private static string CheckAvailability()
        {
            if (!StartupOptions.Enabled("physics")) return "Enable Physics & Aerodynamics and restart KSP.";
            if (!MethodContract.Matches(blend, BlendContract) || !MethodContract.Matches(visibility, VisibilityContract) ||
                !MethodContract.Matches(setup, SetupContract) || !MethodContract.Matches(intersection, IntersectionContract) ||
                !MethodContract.Matches(coverage, CoverageContract) || write == null)
                return "Requires the reviewed supersonic convection calculation.";
            var target = AccessTools.DeclaredMethod(typeof(FlightIntegrator), "UpdateOcclusionConvection", Type.EmptyTypes);
            var patches = target == null ? null : Harmony.GetPatchInfo(target);
            if (patches == null || patches.Transpilers.Count != 1 || patches.Transpilers[0].owner != PipelineOwner ||
                patches.Transpilers[0].PatchMethod.DeclaringType.Assembly != pipelineAssembly)
                return "The KOE flight integrator does not own the convection pass.";
            if (new[] { blend, visibility, setup, intersection, coverage, write }.Any(ForeignOwner))
                return "Another plugin modifies the supersonic convection calculation.";
            return null;
        }

        private static void CheckTargets()
        {
            pipelineAssembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "SOE.FlightPasses");
            var pipeline = pipelineAssembly == null ? null : pipelineAssembly.GetType("Soe.FlightPasses.FlightPipeline");
            var rectangle = pipelineAssembly == null ? null : pipelineAssembly.GetType("Soe.FlightPasses.OcclusionRectangle");
            blend = pipeline == null ? null : AccessTools.DeclaredMethod(pipeline, "BlendConvection");
            visibility = pipeline == null ? null : AccessTools.DeclaredMethod(pipeline, "EvaluateConvectionVisibility");
            write = pipeline == null ? null : AccessTools.DeclaredMethod(pipeline, "WriteConvection");
            intersection = AccessTools.DeclaredMethod(typeof(OcclusionData), "AreaOfIntersection");
            setup = AccessTools.DeclaredMethod(typeof(OcclusionCone), "Setup");
            coverage = rectangle == null ? null : AccessTools.DeclaredMethod(rectangle, "CoveredBy");
            unavailable = CheckAvailability();
            availabilityChecked = true;
        }

        internal static bool Install()
        {
            if (!StartupOptions.Enabled(StartupOptions.ShockConvectionCache)) return false;
            CheckTargets();
            if (unavailable != null) return false;

            var harmony = new Harmony(Owner);
            try
            {
                areaOfIntersection = (Func<double, double, double, double>)Delegate.CreateDelegate(typeof(Func<double, double, double, double>), intersection);
                mainThread = Thread.CurrentThread.ManagedThreadId;
                thermalCount = AccessTools.FieldRefAccess<FlightIntegrator, int>("partThermalDataCount");
                harmony.Patch(blend, transpiler: new HarmonyMethod(typeof(ShockConvectionCache), nameof(InsertBlend)));
                harmony.Patch(visibility, prefix: new HarmonyMethod(typeof(ShockConvectionCache), nameof(Begin)),
                    postfix: new HarmonyMethod(typeof(ShockConvectionCache), nameof(End)));
                installed = true;
                return true;
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                unavailable = "Supersonic convection cache could not start. See KSP.log.";
                Debug.LogWarning("[KOE Shock Cache] " + error.GetBaseException());
                return false;
            }
        }

        private static void Begin(FlightIntegrator __0)
        {
            if (Thread.CurrentThread.ManagedThreadId != mainThread) return;
            active = unavailable == null && __0.mach > 1.0 && thermalCount(__0) >= 160;
            applied = false;
            if (!active) return;
            if (!ownershipChecked)
            {
                unavailable = CheckAvailability();
                ownershipChecked = true;
                if (unavailable != null) { active = false; return; }
            }
            if (cache == null) cache = new ShockConvectionMath(areaOfIntersection);
            cache.Begin();
        }

        private static void End()
        {
            if (Thread.CurrentThread.ManagedThreadId != mainThread || !active) return;
            active = false;
            cache.Begin();
            if (applied && !processed)
            {
                processed = true;
                Debug.Log("[KOE Shock Cache] Supersonic convection cache completed.");
            }
        }

        internal static void Release(GameScenes scene)
        {
            active = processed = applied = ownershipChecked = false;
            cache = null;
            if (scene == GameScenes.FLIGHT) unavailable = CheckAvailability();
        }

        private static bool TryBlend(OcclusionData target, OcclusionCone[] cones, int count,
            out double temperature, out double coefficient, out double area)
        {
            temperature = coefficient = area = 1.0;
            if (!active || Thread.CurrentThread.ManagedThreadId != mainThread) return false;
            if (!cache.TryBlend(target, cones, count, out temperature, out coefficient, out area)) return false;
            if (count > 0) applied = true;
            return true;
        }

        private static IEnumerable<CodeInstruction> InsertBlend(IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase original)
        {
            var code = instructions.ToList();
            if (code.Count == 0) throw new InvalidOperationException("Empty convection method.");
            Type resultType = ((MethodInfo)original).ReturnType;
            LocalBuilder result = generator.DeclareLocal(resultType);
            LocalBuilder temperature = generator.DeclareLocal(typeof(double));
            LocalBuilder coefficient = generator.DeclareLocal(typeof(double));
            LocalBuilder area = generator.DeclareLocal(typeof(double));
            Label fallback = generator.DefineLabel();
            code[0].labels.Add(fallback);
            var prefix = new List<CodeInstruction>
            {
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Ldarg_2),
                new CodeInstruction(OpCodes.Ldloca, temperature), new CodeInstruction(OpCodes.Ldloca, coefficient), new CodeInstruction(OpCodes.Ldloca, area),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(ShockConvectionCache), nameof(TryBlend))),
                new CodeInstruction(OpCodes.Brfalse, fallback),
                new CodeInstruction(OpCodes.Ldloca, result), new CodeInstruction(OpCodes.Initobj, resultType)
            };
            foreach (var field in new[] { Tuple.Create("Temperature", temperature), Tuple.Create("Coefficient", coefficient), Tuple.Create("Area", area) })
            {
                prefix.Add(new CodeInstruction(OpCodes.Ldloca, result));
                prefix.Add(new CodeInstruction(OpCodes.Ldloc, field.Item2));
                prefix.Add(new CodeInstruction(OpCodes.Stfld, AccessTools.DeclaredField(resultType, field.Item1)));
            }
            prefix.Add(new CodeInstruction(OpCodes.Ldloc, result));
            prefix.Add(new CodeInstruction(OpCodes.Ret));
            prefix.AddRange(code);
            return prefix;
        }
#endif
    }
}
