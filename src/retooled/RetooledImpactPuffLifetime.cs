using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Koe.Retooled
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class RetooledImpactPuffLifetime : MonoBehaviour
    {
        private const string Owner = "koe.kerbalfx.impact-puff-lifetime";

        private void Awake()
        {
            var harmony = new Harmony(Owner);
            try
            {
                var type = AccessTools.TypeByName("KerbalFX.ImpactPuffs.VolumetricPlumeField");
                if (type == null || !RetooledOptions.Enabled("rendering")) return;
                var method = AccessTools.DeclaredMethod(type, "StopImmediate", Type.EmptyTypes);
                if (method == null || method.IsStatic || method.ReturnType != typeof(void) ||
                    Harmony.GetPatchInfo(method) != null) return;
                harmony.Patch(method, transpiler: new HarmonyMethod(typeof(RetooledImpactPuffLifetime), nameof(GuardStops)));
                Debug.Log("[KOE KerbalFX] Installed the impact-puff shutdown guard.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                Debug.LogWarning("[KOE KerbalFX] " + error.Message);
            }
            finally { Destroy(this); }
        }

        private static IEnumerable<CodeInstruction> GuardStops(IEnumerable<CodeInstruction> source)
        {
            var stop = AccessTools.DeclaredMethod(typeof(ParticleSystem), "Stop",
                new[] { typeof(bool), typeof(ParticleSystemStopBehavior) });
            var replacement = AccessTools.DeclaredMethod(typeof(RetooledImpactPuffLifetime), nameof(StopLiveLayer));
            var body = source.ToList();
            var calls = body.Where(instruction => instruction.Calls(stop)).ToArray();
            if (calls.Length != 3) throw new NotSupportedException("KerbalFX changed its plume layer layout.");
            foreach (var instruction in calls)
            {
                instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                instruction.operand = replacement;
            }
            return body;
        }

        private static void StopLiveLayer(ParticleSystem layer, bool includeChildren, ParticleSystemStopBehavior behavior)
        {
            if (layer != null) layer.Stop(includeChildren, behavior);
        }
    }
}
