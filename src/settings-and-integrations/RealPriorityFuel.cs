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
    public sealed class RealPriorityFuelStartup : MonoBehaviour
    {
        private bool subscribed;

        private IEnumerator Start()
        {
            yield return null;
            subscribed = RealPriorityFuel.Install();
            if (subscribed)
            {
                GameEvents.onGameSceneLoadRequested.Add(SceneRequested);
                DontDestroyOnLoad(gameObject);
            }
            else StartupOptions.Disarm(this);
        }

        private void SceneRequested(GameScenes scene) { RealPriorityFuel.SceneRequested(scene); }

        private void OnDestroy()
        {
            if (subscribed) GameEvents.onGameSceneLoadRequested.Remove(SceneRequested);
        }
    }
#endif

    internal static class RealPriorityFuel
    {
#if KOE_RETOOLED && !KOE_RETOOLED_STABLE_FAR
        internal static string UnavailableReason { get { return "Requires the KSP 1.12.5 fuel routing method."; } }
        internal static string RunningStatus { get { return null; } }
#else
        private const string Owner = "koe.experimental.real-priority-fuel";
        private const string SimulatedOwner = "koe.research.partset-simulated-pull";
#if KOE_RETOOLED_STABLE_FAR
        private const string Contract = "A0826A3E0550192D7B8400E807E21F15C4F09FBEDB27FFBECA935401E064C5AE";
#else
        private const string Contract = "97185BE1034005708C80B9E7BECB7ABA70F6ACFA984785A71CB9616C6AA06047";
#endif
        private static MethodInfo target;
        private static string unavailable;
        private static bool installed, processed, availabilityChecked, ownershipChecked;

        internal static string UnavailableReason
        {
            get
            {
                if (!availabilityChecked) CheckTarget();
                return unavailable;
            }
        }
        internal static string RunningStatus
        {
            get { return installed && unavailable == null ? processed ? "Ran on this flight." : "Waiting for a priority fuel withdrawal." : null; }
        }

        private static string CheckAvailability()
        {
            if (!StartupOptions.Enabled("parts")) return "Enable Parts & Resources and restart KSP.";
            if (!MethodContract.Matches(target, Contract)) return "Requires the reviewed stock priority fuel calculation.";
            var patches = Harmony.GetPatchInfo(target);
            if (patches != null && patches.Owners.Any(owner => owner != Owner && owner != SimulatedOwner))
                return "Another plugin modifies priority fuel routing.";
            return null;
        }

        private static void CheckTarget()
        {
            target = AccessTools.DeclaredMethod(typeof(PartSet), "ProcessRequest",
                new[] { typeof(Part), typeof(PartSet.ResourcePrioritySet), typeof(double), typeof(bool), typeof(bool), typeof(bool) });
            unavailable = CheckAvailability();
            availabilityChecked = true;
        }

        internal static bool Install()
        {
            if (!StartupOptions.Enabled(StartupOptions.RealPriorityFuel)) return false;
            CheckTarget();
            if (unavailable != null) return false;
            var harmony = new Harmony(Owner);
            try
            {
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(RealPriorityFuel), nameof(Rewrite)));
                installed = true;
                return true;
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                unavailable = "Priority fuel optimization could not start. See KSP.log.";
                Debug.LogWarning("[KOE Real Fuel] " + error.GetBaseException());
                return false;
            }
        }

        internal static void SceneRequested(GameScenes scene)
        {
            processed = false;
            ownershipChecked = false;
            if (scene == GameScenes.FLIGHT) unavailable = CheckAvailability();
        }

        private static bool TryRun(Part requester, PartSet.ResourcePrioritySet resources,
            double demand, bool priority, bool pulling, out double result)
        {
            result = 0.0;
            if (unavailable != null || !priority || !pulling || !(demand > 0.0) || resources == null || ReferenceEquals(requester, null))
                return false;
            if (!ownershipChecked)
            {
                unavailable = CheckAvailability();
                ownershipChecked = true;
                if (unavailable != null) return false;
            }

            // Retain the exact sequence of real TransferResource calls, including
            // stock and third-party notifications, while simplifying the loops.
            result = PartSetPullMath.ProcessPriority(requester, resources, demand, false, false);
            if (!processed)
            {
                processed = true;
                Debug.Log("[KOE Real Fuel] Priority fuel withdrawal completed.");
            }
            return true;
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            if (code.Count == 0) throw new InvalidOperationException("Empty fuel request method.");
            Label stock = generator.DefineLabel();
            var result = generator.DeclareLocal(typeof(double));
            code[0].labels.Add(stock);
            // The existing simulated fuel optimization still receives all
            // simulated requests through its original entry point.
            yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)6);
            yield return new CodeInstruction(OpCodes.Brtrue, stock);
            yield return new CodeInstruction(OpCodes.Ldarg_1);
            yield return new CodeInstruction(OpCodes.Ldarg_2);
            yield return new CodeInstruction(OpCodes.Ldarg_3);
            yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)4);
            yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)5);
            yield return new CodeInstruction(OpCodes.Ldloca, result);
            yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(RealPriorityFuel), nameof(TryRun)));
            yield return new CodeInstruction(OpCodes.Brfalse, stock);
            yield return new CodeInstruction(OpCodes.Ldloc, result);
            yield return new CodeInstruction(OpCodes.Ret);
            foreach (var instruction in code) yield return instruction;
        }
#endif
    }
}
