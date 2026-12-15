using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockEncounterSamples : MonoBehaviour
{
    private const string Owner = "koe.potato.encounter-samples";
    private const int MaxRetainedSamples = 512;
    private static Type sample;
    private static Type samples;

    private static class Scratch<T>
    {
        [ThreadStatic] internal static List<T> Available;
    }

    private void Awake()
    {
        if (!StartupOptions.PotatoModeEnabled || typeof(TransferMath).Module.ModuleVersionId !=
            new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
        {
            Destroy(this);
            return;
        }

        var harmony = new Harmony(Owner);
        try
        {
            var targeting = typeof(TransferMath).Assembly.GetType("Targeting", true);
            sample = AccessTools.Inner(targeting, "Sample") ?? throw new MissingMemberException("Targeting.Sample");
            samples = typeof(List<>).MakeGenericType(sample);
            var borrow = AccessTools.DeclaredMethod(sample, "Borrow");
            var release = AccessTools.DeclaredMethod(sample, "ReleaseAllBorrowed", Type.EmptyTypes);
            if (release?.GetMethodBody()?.LocalVariables[0].LocalType != samples)
                throw new InvalidOperationException("Unexpected stock encounter sample list");
            harmony.Patch(borrow, transpiler: Hook(nameof(ReuseList)));
            harmony.Patch(release, transpiler: Hook(nameof(SaveList)));
            Debug.Log("[KOE Potato Mode] Stock encounter sample lists reuse per-thread storage");
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogWarning("[KOE Potato Mode] Encounter workspace unavailable: " + error.GetBaseException().Message);
        }
        Destroy(this);
    }

    private static HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(StockEncounterSamples), method);

    public static List<T> Rent<T>()
    {
        var list = Scratch<T>.Available;
        Scratch<T>.Available = null;
        return list ?? new List<T>();
    }

    public static bool RemoveAndRecycle<T>(Dictionary<int, List<T>> borrowed, int thread, List<T> list)
    {
        bool removed = borrowed.Remove(thread);
        if (removed && list.Capacity <= MaxRetainedSamples)
        {
            list.Clear();
            Scratch<T>.Available = list;
        }
        return removed;
    }

    public static IEnumerable<CodeInstruction> ReuseList(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var allocations = code.FindAll(op => op.opcode == OpCodes.Newobj &&
            op.operand is ConstructorInfo member && member.DeclaringType == samples &&
            member.GetParameters().Length == 0);
        if (allocations.Count != 1) throw new InvalidOperationException("Unexpected stock sample list allocation");
        allocations[0].opcode = OpCodes.Call;
        allocations[0].operand = AccessTools.DeclaredMethod(typeof(StockEncounterSamples), nameof(Rent)).MakeGenericMethod(sample);
        return code;
    }

    public static IEnumerable<CodeInstruction> SaveList(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var dictionary = typeof(Dictionary<,>).MakeGenericType(typeof(int), samples);
        var remove = AccessTools.DeclaredMethod(dictionary, "Remove", new[] { typeof(int) });
        int index = code.FindIndex(op => op.Calls(remove));
        if (index < 0 || code.FindLastIndex(op => op.Calls(remove)) != index)
            throw new InvalidOperationException("Unexpected stock sample list retirement");

        code[index].opcode = OpCodes.Ldloc_0;
        code[index].operand = null;
        var recycle = AccessTools.DeclaredMethod(typeof(StockEncounterSamples), nameof(RemoveAndRecycle)).MakeGenericMethod(sample);
        code.Insert(index + 1, new CodeInstruction(OpCodes.Call, recycle));
        return code;
    }
}
