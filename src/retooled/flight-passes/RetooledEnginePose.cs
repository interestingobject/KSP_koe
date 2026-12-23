using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

namespace Koe.Retooled
{
    public static class RetooledEnginePose
    {
        private const string Owner = "koe.retooled.engine-pose";
        private static Harmony harmony;
        private static readonly System.Reflection.MethodInfo Target = AccessTools.DeclaredMethod(typeof(ModuleEngines), "ThrustUpdate");

        public static string Install()
        {
            var forward = AccessTools.PropertyGetter(typeof(Transform), "forward");
            var position = AccessTools.PropertyGetter(typeof(Transform), "position");
            var combined = AccessTools.DeclaredMethod(typeof(Transform), "GetPositionAndRotation");
            if (!MethodContract.Matches(Target, "79F2FF9E2A10F97D513E3DE63862E028AAA93F9A972CD9218CC1F6CD58C12724") ||
                new[] { Target, forward, position, combined }.Any(method => method == null || Harmony.GetPatchInfo(method) != null))
                return "Requires the reviewed Retooled thrust transform route";
            harmony = new Harmony(Owner);
            return "Installed";
        }

        public static void SetEnabled(bool enabled)
        {
            if (!enabled) { harmony.UnpatchAll(Owner); return; }
            try { harmony.Patch(Target, transpiler: new HarmonyMethod(typeof(RetooledEnginePose), nameof(Rewrite))); }
            catch { harmony.UnpatchAll(Owner); throw; }
        }

        private static Vector3 ReadPose(Transform transform, out Vector3 position)
        {
            Quaternion rotation;
            transform.GetPositionAndRotation(out position, out rotation);
            return rotation * Vector3.forward;
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            var forward = AccessTools.PropertyGetter(typeof(Transform), "forward");
            var position = AccessTools.PropertyGetter(typeof(Transform), "position");
            int first = code.FindIndex(instruction => instruction.Calls(forward));
            int second = code.FindIndex(instruction => instruction.Calls(position));
            if (first < 1 || second <= first || code.Count(i => i.Calls(forward)) != 1 || code.Count(i => i.Calls(position)) != 1 ||
                code[first - 1].opcode != OpCodes.Ldloc_S || code[second - 1].opcode != OpCodes.Ldloc_S ||
                !Equals(code[first - 1].operand, code[second - 1].operand))
                throw new InvalidOperationException("The Retooled paired thrust transform reads changed.");
            var saved = generator.DeclareLocal(typeof(Vector3));
            code[second].opcode = OpCodes.Pop;
            code[second].operand = null;
            code.Insert(second + 1, new CodeInstruction(OpCodes.Ldloc, saved));
            code[first].opcode = OpCodes.Call;
            code[first].operand = AccessTools.DeclaredMethod(typeof(RetooledEnginePose), nameof(ReadPose));
            code.Insert(first, new CodeInstruction(OpCodes.Ldloca, saved));
            return code;
        }
    }
}
