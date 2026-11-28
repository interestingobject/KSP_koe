using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace KoePqsAltitude
{
    // AI-generated comment: Vessel.PQSAltitude() returns
    // mainBody.pqsController.GetSurfaceHeight(mainBody.GetRelSurfaceNVector(latitude, longitude)) - mainBody.Radius.
    // Above the terrain raycast range a loaded vessel calls it twice per physics step with the same latitude and
    // longitude. The last result is returned again only when the body, its PQS controller, the latitude, the
    // longitude and the radius are bit-identical to the call that produced it. This relies on the PQS height of a
    // surface direction not changing between two calls; KOE_PQS_ALTITUDE_AUDIT=1 recomputes every reused value and
    // logs the number of differences on exit.
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class Bootstrap : MonoBehaviour
    {
        const string Id = "KerbalOverEngineering.Stock.PqsAltitudeMemo";
        static bool audit;
        static bool auditing;
        public static long Computed, Reused, Checks, Mismatches;

        sealed class Entry
        {
            internal CelestialBody Body;
            internal PQS Controller;
            internal double Latitude, Longitude, Radius, Result;
        }

        static readonly Dictionary<Vessel, Entry> entries = new Dictionary<Vessel, Entry>();
        bool attached;

        public void Awake()
        {
            if (!KerbalOverEngineering.Options.Settings.Enabled("Stock.PqsAltitudeMemo"))
            {
                Destroy(this);
                return;
            }

            var harmony = new Harmony(Id);
            try
            {
                MethodInfo target = Target();
                string problem = Check(PatchProcessor.GetOriginalInstructions(target));
                if (problem != null)
                    throw new NotSupportedException(problem);
                if (Harmony.GetPatchInfo(target) != null)
                    throw new NotSupportedException("Vessel.PQSAltitude is already patched");
                audit = Environment.GetEnvironmentVariable("KOE_PQS_ALTITUDE_AUDIT") == "1";
                harmony.Patch(target, new HarmonyMethod(typeof(Bootstrap), "Before"), new HarmonyMethod(typeof(Bootstrap), "After"));
                // AI-generated comment: KSP's EventData rejects static callbacks (it reads the delegate's Target),
                // so this component stays alive and owns the scene callback.
                GameEvents.onGameSceneLoadRequested.Add(ClearOnSceneChange);
                attached = true;
                Application.quitting += Report;
                Debug.Log("[KOE PqsAltitude] Repeated terrain height queries reuse the previous result; audit=" + audit);
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Id);
                Debug.LogError("[KOE PqsAltitude] Disabled: " + error.Message);
                Destroy(this);
            }
        }

        public void OnDestroy()
        {
            if (attached)
                GameEvents.onGameSceneLoadRequested.Remove(ClearOnSceneChange);
        }

        internal static MethodInfo Target()
        {
            MethodInfo target = AccessTools.DeclaredMethod(typeof(Vessel), "PQSAltitude", Type.EmptyTypes);
            if (target == null || target.ReturnType != typeof(double))
                throw new NotSupportedException("Vessel.PQSAltitude() changed");
            return target;
        }

        // AI-generated comment: The method may only read mainBody, pqsController, latitude, longitude and Radius,
        // and call GetRelSurfaceNVector and GetSurfaceHeight once each. No field is written.
        internal static string Check(List<CodeInstruction> code)
        {
            int nVector = 0;
            int height = 0;
            foreach (CodeInstruction instruction in code)
            {
                if (instruction.opcode == OpCodes.Ldtoken)
                    continue;
                if (instruction.opcode == OpCodes.Stfld || instruction.opcode == OpCodes.Stsfld)
                    return "PQSAltitude writes a field";
                var field = instruction.operand as FieldInfo;
                if (field != null
                    && !(field.DeclaringType == typeof(CelestialBody) && (field.Name == "pqsController" || field.Name == "Radius"))
                    && !(field.DeclaringType == typeof(Vessel) && (field.Name == "latitude" || field.Name == "longitude")))
                    return "PQSAltitude reads " + field.Name;
                var method = instruction.operand as MethodInfo;
                if (method == null)
                    continue;
                if (method.DeclaringType == typeof(CelestialBody) && method.Name == "GetRelSurfaceNVector")
                    nVector++;
                else if (method.DeclaringType == typeof(PQS) && method.Name == "GetSurfaceHeight")
                    height++;
                else if (!(method.DeclaringType == typeof(Vessel) && method.Name == "get_mainBody")
                    && !(method.DeclaringType == typeof(UnityEngine.Object) && method.Name == "op_Inequality"))
                    return "PQSAltitude calls " + method.Name;
            }

            if (nVector != 1 || height != 1)
                return "PQSAltitude must sample the surface once";
            return null;
        }

        void ClearOnSceneChange(GameScenes scene)
        {
            entries.Clear();
        }

        static void Report()
        {
            Debug.Log("[KOE PqsAltitude] computed=" + Computed + " reused=" + Reused + " checks=" + Checks + " mismatches=" + Mismatches);
        }

        static bool Same(double left, double right)
        {
            return BitConverter.DoubleToInt64Bits(left) == BitConverter.DoubleToInt64Bits(right);
        }

        static bool Before(Vessel __instance, ref double __result, out bool __state)
        {
            __state = true;
            if (auditing)
                return true;
            Entry entry;
            if (!entries.TryGetValue(__instance, out entry))
                return true;
            CelestialBody body = __instance.mainBody;
            if (!ReferenceEquals(body, entry.Body) || body == null || !ReferenceEquals(body.pqsController, entry.Controller))
                return true;
            if (!Same(__instance.latitude, entry.Latitude) || !Same(__instance.longitude, entry.Longitude) || !Same(body.Radius, entry.Radius))
                return true;
            Reused++;
            if (audit)
            {
                auditing = true;
                try
                {
                    Checks++;
                    if (!Same(__instance.PQSAltitude(), entry.Result))
                        Mismatches++;
                }
                finally
                {
                    auditing = false;
                }
            }

            __result = entry.Result;
            __state = false;
            return false;
        }

        // AI-generated comment: Harmony runs postfixes after a skipped original too; only results the original
        // computed are recorded. The -1 result for a body without PQS is not recorded.
        static void After(Vessel __instance, double __result, bool __state)
        {
            if (!__state || auditing)
                return;
            CelestialBody body = __instance.mainBody;
            if (body == null || body.pqsController == null)
                return;
            Entry entry;
            if (!entries.TryGetValue(__instance, out entry))
            {
                if (entries.Count > 64)
                    entries.Clear();
                entry = new Entry();
                entries[__instance] = entry;
            }

            entry.Body = body;
            entry.Controller = body.pqsController;
            entry.Latitude = __instance.latitude;
            entry.Longitude = __instance.longitude;
            entry.Radius = body.Radius;
            entry.Result = __result;
            Computed++;
        }
    }
}
