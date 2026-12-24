using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

namespace Koe.Retooled
{
    public static class RetooledPrefabFx
    {
        private const string Owner = "koe.retooled.prefab-fx-unused-velocity";
        private static readonly MethodInfo Target = AccessTools.DeclaredMethod(typeof(PrefabParticleFX), "OnEvent", new[] { typeof(float) });
        private static Harmony harmony;

        public static string Install()
        {
            var velocity = typeof(ParticleSystem.VelocityOverLifetimeModule);
            var methods = new[] { Target, AccessTools.PropertyGetter(typeof(ParticleSystem), "velocityOverLifetime"),
                AccessTools.PropertyGetter(velocity, "x"), AccessTools.PropertyGetter(velocity, "y"),
                AccessTools.PropertyGetter(velocity, "z"), AccessTools.PropertySetter(typeof(ParticleSystem.MinMaxCurve), "constant") };
            if (!MethodContract.Matches(Target, "19438C7820646D7B28EC81EA2519D072756BB37B9875865A77EF2495A943E87A") ||
                methods.Any(method => method == null || Harmony.GetPatchInfo(method) != null))
                return "Requires the reviewed Retooled particle effect route";
            harmony = new Harmony(Owner);
            return "Installed";
        }

        public static void SetEnabled(bool enabled)
        {
            if (!enabled) { harmony.UnpatchAll(Owner); return; }
            try { harmony.Patch(Target, transpiler: new HarmonyMethod(typeof(RetooledPrefabFx), nameof(Rewrite))); }
            catch { harmony.UnpatchAll(Owner); throw; }
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var power = AccessTools.DeclaredField(typeof(PrefabParticleFX), "speedPower");
            var emitter = AccessTools.DeclaredField(typeof(PrefabParticleFX), "emitter");
            var readModule = AccessTools.PropertyGetter(typeof(ParticleSystem), "velocityOverLifetime");
            var setConstant = AccessTools.PropertySetter(typeof(ParticleSystem.MinMaxCurve), "constant");
            int start = code.FindIndex(instruction => instruction.StoresField(power)) + 1;
            int play = code.FindLastIndex(instruction => instruction.Calls(AccessTools.DeclaredMethod(typeof(ParticleSystem), "Play", Type.EmptyTypes)));
            int end = play - 2;
            if (start <= 0 || end <= start + 3 || !code[start + 1].LoadsField(emitter) || !code[start + 2].Calls(readModule) ||
                !code[play - 1].LoadsField(emitter) || code.Skip(start).Take(end - start).Count(instruction => instruction.Calls(setConstant)) != 3 ||
                code.Skip(start).Take(end - start).Any(instruction => instruction.labels.Count != 0 || instruction.blocks.Count != 0))
                throw new InvalidOperationException("The Retooled unused particle velocity block changed.");
            // The three MinMaxCurve locals are discarded by the original method;
            // the velocity module setters are never called.
            code.RemoveRange(start, end - start);
            return code;
        }
    }
}
