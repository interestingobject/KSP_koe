using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KSP.UI.Screens;
using Soe.Menu;
using UnityEngine;

namespace Koe.Retooled
{
    public static class RetooledEventPaths
    {
        private const string Owner = "koe.retooled.event-paths";
        private static readonly Harmony Patches = new Harmony(Owner);
        private static readonly MethodInfo Stage = AccessTools.DeclaredMethod(typeof(StageManager), "ActivateStage", new[] { typeof(int) });
        private static readonly MethodInfo Ladder = AccessTools.DeclaredMethod(typeof(KerbalEVA), "CheckLadderTriggers");
        private static readonly MethodInfo Gauge = AccessTools.DeclaredMethod(typeof(ModuleEngines), "UpdatePropellantGauge");
        [ThreadStatic] private static Stack<List<Part>> freeStages;
        [ThreadStatic] private static List<List<Part>> ownedStages;

        public static string Install()
        {
            try { return InstallReviewed(); }
            catch
            {
                Patches.UnpatchAll(Owner);
                throw;
            }
        }

        private static string InstallReviewed()
        {
            int installed = 0;
            if (Review(Stage, "A265693C833C09D48AADBF39F9178EAA3257130190A59C2A4FFBD76A4813968D"))
            {
                Patches.Patch(Stage, prefix: Patch(nameof(EnterStage)), transpiler: Patch(nameof(ReuseStageList)),
                    finalizer: Patch(nameof(LeaveStage)));
                installed++;
            }
            var field = AccessTools.DeclaredField(typeof(KerbalEVA), "currentLadderTriggers");
            if (field != null && field.FieldType == typeof(List<Collider>) &&
                Review(Ladder, "65FED5A3E1994433498B17AC48CD67FBE70006E0DDCC78A7BF7BADD76C8BB8B1"))
            {
                Patches.Patch(Ladder, prefix: Patch(nameof(PruneLadderTriggers)));
                installed++;
            }
            if (Review(Gauge, "38AAD87DC09AB99CAD3EEBFF3E447AF35ABD264DFF8A8FC937D2D8391F1F2E2C"))
            {
                Patches.Patch(Gauge, transpiler: Patch(nameof(ReuseGaugeLookup)));
                installed++;
            }
            return installed == 0 ? "No reviewed event methods available" : "Installed " + installed + "/3 event paths";
        }

        public static void SetEnabled(bool value)
        {
            if (!value) Patches.UnpatchAll(Owner);
        }

        private static bool Review(MethodInfo method, string contract)
        {
            return MethodContract.Matches(method, contract) && Harmony.GetPatchInfo(method) == null;
        }

        private static HarmonyMethod Patch(string name)
        {
            return new HarmonyMethod(typeof(RetooledEventPaths), name);
        }

        private static void EnterStage(out int __state)
        {
            if (ownedStages == null) ownedStages = new List<List<Part>>();
            __state = ownedStages.Count;
        }

        private static List<Part> RentStageList()
        {
            if (freeStages == null) freeStages = new Stack<List<Part>>();
            var parts = freeStages.Count == 0 ? new List<Part>() : freeStages.Pop();
            ownedStages.Add(parts);
            return parts;
        }

        private static Exception LeaveStage(int __state, Exception __exception)
        {
            while (ownedStages.Count > __state)
            {
                int index = ownedStages.Count - 1;
                var parts = ownedStages[index];
                ownedStages.RemoveAt(index);
                parts.Clear();
                freeStages.Push(parts);
            }
            return __exception;
        }

        private static IEnumerable<CodeInstruction> ReuseStageList(IEnumerable<CodeInstruction> source)
        {
            var body = source.ToList();
            var constructor = AccessTools.Constructor(typeof(List<Part>), Type.EmptyTypes);
            var allocation = body.Single(i => i.opcode == OpCodes.Newobj && Equals(i.operand, constructor));
            allocation.opcode = OpCodes.Call;
            allocation.operand = AccessTools.DeclaredMethod(typeof(RetooledEventPaths), nameof(RentStageList));
            return body;
        }

        private static bool PruneLadderTriggers(List<Collider> ___currentLadderTriggers)
        {
            int write = 0;
            for (int read = 0; read < ___currentLadderTriggers.Count; read++)
            {
                var collider = ___currentLadderTriggers[read];
                if (collider != null && !collider.enabled) continue;
                if (write != read) ___currentLadderTriggers[write] = collider;
                write++;
            }
            if (write < ___currentLadderTriggers.Count)
                ___currentLadderTriggers.RemoveRange(write, ___currentLadderTriggers.Count - write);
            return false;
        }

        private static IEnumerable<CodeInstruction> ReuseGaugeLookup(IEnumerable<CodeInstruction> source, ILGenerator generator)
        {
            var dictionary = typeof(Dictionary<Propellant, ProtoStageIconInfo>);
            var contains = AccessTools.DeclaredMethod(dictionary, "ContainsKey");
            var read = AccessTools.PropertyGetter(dictionary, "Item");
            var lookup = AccessTools.DeclaredMethod(dictionary, "TryGetValue");
            var body = source.ToList();
            if (body.Count(i => i.Calls(contains)) != 1 || body.Count(i => i.Calls(read)) != 2)
                throw new InvalidOperationException("Unexpected propellant gauge lookup");
            var value = generator.DeclareLocal(typeof(ProtoStageIconInfo));
            foreach (var instruction in body)
            {
                if (instruction.Calls(contains))
                {
                    instruction.opcode = OpCodes.Ldloca;
                    instruction.operand = value;
                    yield return instruction;
                    yield return new CodeInstruction(OpCodes.Callvirt, lookup);
                }
                else if (instruction.Calls(read))
                {
                    instruction.opcode = OpCodes.Pop;
                    instruction.operand = null;
                    yield return instruction;
                    yield return new CodeInstruction(OpCodes.Pop);
                    yield return new CodeInstruction(OpCodes.Ldloc, value);
                }
                else yield return instruction;
            }
        }
    }
}
