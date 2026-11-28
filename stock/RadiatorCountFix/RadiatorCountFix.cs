using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace KoeRadiatorCount
{
    // AI-generated comment: Stock ModuleActiveRadiator.FixedUpdate counts, for every radiator on every physics step,
    // the parts of activeRadiatorParts whose ModuleDeployableRadiator is missing or extended. All radiators of a
    // vessel hold the same parts, so a vessel with n radiators repeats the same n-part count n times per step.
    // The count is now reused within one physics step when the list holds the same parts in the same order, each
    // part has the same number of modules, and every deployable radiator found last time is alive and in the same
    // deploy state. Anything else runs the stock counting loop again, so the count is the stock count.
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class Bootstrap : MonoBehaviour
    {
        const string Id = "KerbalOverEngineering.Stock.RadiatorCountReuse";
        static FieldInfo listField;
        static bool audit;
        public static long Counted, Reused, Checks, Mismatches;

        sealed class Memo
        {
            internal float FixedTime;
            internal Part[] Parts = new Part[0];
            internal int[] ModuleCounts = new int[0];
            internal ModuleDeployableRadiator[] Radiators = new ModuleDeployableRadiator[0];
            internal ModuleDeployablePart.DeployState[] States = new ModuleDeployablePart.DeployState[0];
            internal int Count;
        }

        static readonly Dictionary<Vessel, Memo> memos = new Dictionary<Vessel, Memo>();
        bool attached;

        public void Awake()
        {
            if (!KerbalOverEngineering.Options.Settings.Enabled("Stock.RadiatorCountReuse"))
            {
                Destroy(this);
                return;
            }

            var harmony = new Harmony(Id);
            try
            {
                MethodInfo target = AccessTools.DeclaredMethod(typeof(ModuleActiveRadiator), "FixedUpdate", Type.EmptyTypes);
                Prepare(target);
                if (Harmony.GetPatchInfo(target) != null)
                    throw new NotSupportedException("ModuleActiveRadiator.FixedUpdate is already patched");
                audit = Environment.GetEnvironmentVariable("KOE_RADIATOR_COUNT_AUDIT") == "1";
                harmony.Patch(target, null, null, new HarmonyMethod(typeof(Bootstrap), "Rewrite"));
                // AI-generated comment: KSP's EventData rejects static callbacks (it reads the delegate's Target),
                // so this component stays alive and owns the scene callback.
                GameEvents.onGameSceneLoadRequested.Add(ClearOnSceneChange);
                attached = true;
                Application.quitting += Report;
                Debug.Log("[KOE RadiatorCount] Radiator counts reused within a physics step; audit=" + audit);
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Id);
                Debug.LogError("[KOE RadiatorCount] Disabled: " + error.Message);
                Destroy(this);
            }
        }

        public void OnDestroy()
        {
            if (attached)
                GameEvents.onGameSceneLoadRequested.Remove(ClearOnSceneChange);
        }

        internal static void Prepare(MethodInfo target)
        {
            listField = AccessTools.Field(typeof(ModuleActiveRadiator), "activeRadiatorParts");
            if (target == null || listField == null || listField.FieldType != typeof(List<Part>))
                throw new NotSupportedException("ModuleActiveRadiator members changed");
            int start, end;
            string problem = Locate(PatchProcessor.GetOriginalInstructions(target), out start, out end);
            if (problem != null)
                throw new NotSupportedException(problem);
        }

        void ClearOnSceneChange(GameScenes scene)
        {
            memos.Clear();
        }

        static void Report()
        {
            Debug.Log("[KOE RadiatorCount] counted=" + Counted + " reused=" + Reused + " checks=" + Checks + " mismatches=" + Mismatches);
        }

        // AI-generated comment: The stock loop is "count = 0; for i = Count - 1 .. 0: isRadiator(out r);
        // if (r == null || r.deployState == EXTENDED) count++", followed by "if (count > 0)". Its start is the
        // "ldc.i4.0; stloc.2" before the first activeRadiatorParts read; its end is that "ldloc.2; ldc.i4.0; ble".
        internal static string Locate(List<CodeInstruction> code, out int start, out int end)
        {
            start = -1;
            end = -1;
            int reads = 0;
            int first = -1;
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].opcode == OpCodes.Ldfld && code[i].operand as FieldInfo == listField)
                {
                    reads++;
                    if (first < 0)
                        first = i;
                }
            }

            if (reads != 2)
                return "Expected two activeRadiatorParts reads, found " + reads;
            if (first < 3
                || code[first - 3].opcode != OpCodes.Ldc_I4_0
                || code[first - 2].opcode != OpCodes.Stloc_2
                || code[first - 1].opcode != OpCodes.Ldarg_0)
                return "Radiator counting loop start changed";
            start = first - 3;
            for (int i = first; i + 2 < code.Count; i++)
            {
                if (code[i].opcode == OpCodes.Ldloc_2
                    && code[i + 1].opcode == OpCodes.Ldc_I4_0
                    && (code[i + 2].opcode == OpCodes.Ble_S || code[i + 2].opcode == OpCodes.Ble))
                {
                    end = i;
                    break;
                }
            }

            if (end < 0)
                return "Radiator counting loop end changed";
            var inside = new HashSet<Label>();
            int isRadiatorCalls = 0;
            for (int i = start + 1; i < end; i++)
            {
                foreach (Label label in code[i].labels)
                    inside.Add(label);
                if (code[i].opcode == OpCodes.Ldtoken)
                    continue;
                var method = code[i].operand as MethodInfo;
                if (method != null)
                {
                    if (method.Name == "isRadiator" && method.DeclaringType == typeof(Part))
                        isRadiatorCalls++;
                    else if (method.Name != "get_Count" && method.Name != "get_Item" && method.Name != "op_Inequality")
                        return "Radiator counting loop calls " + method.Name;
                }

                if (code[i].opcode == OpCodes.Stfld || code[i].opcode == OpCodes.Stsfld)
                    return "Radiator counting loop writes a field";
            }

            if (isRadiatorCalls != 1)
                return "Radiator counting loop must call Part.isRadiator once";
            for (int i = 0; i < code.Count; i++)
            {
                if (i > start && i < end)
                    continue;
                if (code[i].operand is Label && inside.Contains((Label)code[i].operand))
                    return "A branch enters the radiator counting loop";
                var labels = code[i].operand as Label[];
                if (labels != null)
                {
                    foreach (Label label in labels)
                    {
                        if (inside.Contains(label))
                            return "A switch enters the radiator counting loop";
                    }
                }
            }

            return null;
        }

        public static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source)
        {
            var code = new List<CodeInstruction>(source);
            int start, end;
            string problem = Locate(code, out start, out end);
            if (problem != null)
                throw new NotSupportedException(problem);
            var load = new CodeInstruction(OpCodes.Ldarg_0);
            load.labels.AddRange(code[start].labels);
            load.blocks.AddRange(code[start].blocks);
            code.RemoveRange(start, end - start);
            code.InsertRange(start, new[]
            {
                load,
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Bootstrap), "Count")),
                new CodeInstruction(OpCodes.Stloc_2)
            });
            return code;
        }

        // AI-generated comment: The stock loop, unchanged: same order, same calls, same exceptions.
        internal static int StockCount(List<Part> parts)
        {
            int count = 0;
            int i = parts.Count;
            while (i-- > 0)
            {
                ModuleDeployableRadiator radiator;
                parts[i].isRadiator(out radiator);
                if (radiator != null)
                {
                    if (radiator.deployState == ModuleDeployablePart.DeployState.EXTENDED)
                        count++;
                }
                else
                {
                    count++;
                }
            }

            return count;
        }

        public static int Count(ModuleActiveRadiator module)
        {
            var parts = (List<Part>)listField.GetValue(module);
            Vessel vessel = module.vessel;
            float now = Time.fixedTime;
            Memo memo;
            if (!ReferenceEquals(vessel, null) && memos.TryGetValue(vessel, out memo) && memo.FixedTime == now && Unchanged(memo, parts))
            {
                Reused++;
                if (audit)
                {
                    Checks++;
                    if (StockCount(parts) != memo.Count)
                        Mismatches++;
                }

                return memo.Count;
            }

            int count = Record(vessel, now, parts);
            Counted++;
            return count;
        }

        static bool Unchanged(Memo memo, List<Part> parts)
        {
            if (parts.Count != memo.Parts.Length)
                return false;
            for (int i = 0; i < memo.Parts.Length; i++)
            {
                Part part = parts[i];
                if (!ReferenceEquals(part, memo.Parts[i]) || part == null)
                    return false;
                if (part.Modules.Count != memo.ModuleCounts[i])
                    return false;
                ModuleDeployableRadiator radiator = memo.Radiators[i];
                if (!ReferenceEquals(radiator, null))
                {
                    if (radiator == null || radiator.deployState != memo.States[i])
                        return false;
                }
            }

            return true;
        }

        // AI-generated comment: Counts in the stock order with the stock calls, and remembers what the result
        // depended on. A part that is null or destroyed is counted but not remembered, so the next call recounts.
        static int Record(Vessel vessel, float now, List<Part> parts)
        {
            int n = parts.Count;
            var memo = new Memo();
            memo.FixedTime = now;
            memo.Parts = new Part[n];
            memo.ModuleCounts = new int[n];
            memo.Radiators = new ModuleDeployableRadiator[n];
            memo.States = new ModuleDeployablePart.DeployState[n];
            bool cacheable = !ReferenceEquals(vessel, null);
            int count = 0;
            int i = n;
            while (i-- > 0)
            {
                Part part = parts[i];
                ModuleDeployableRadiator radiator;
                part.isRadiator(out radiator);
                if (radiator != null)
                {
                    if (radiator.deployState == ModuleDeployablePart.DeployState.EXTENDED)
                        count++;
                    memo.Radiators[i] = radiator;
                    memo.States[i] = radiator.deployState;
                }
                else
                {
                    count++;
                    if (!ReferenceEquals(radiator, null))
                        cacheable = false;
                }

                if (part == null)
                    cacheable = false;
                else
                {
                    memo.Parts[i] = part;
                    memo.ModuleCounts[i] = part.Modules.Count;
                }
            }

            memo.Count = count;
            if (cacheable)
            {
                if (memos.Count > 64)
                    memos.Clear();
                memos[vessel] = memo;
            }
            else if (!ReferenceEquals(vessel, null))
            {
                memos.Remove(vessel);
            }

            return count;
        }
    }
}
