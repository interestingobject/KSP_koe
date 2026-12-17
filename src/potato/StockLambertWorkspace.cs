using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockLambertWorkspace : MonoBehaviour
{
    private const string Owner = "koe.potato.lambert-workspace";
    private static Type closure;
    private static MethodInfo[] functions;
    private static Type[] delegateTypes;

    [ThreadStatic] private static Workspace worker;

    private sealed class Workspace
    {
        internal readonly object State = Activator.CreateInstance(closure, true);
        internal readonly Delegate[] Delegates = new Delegate[3];

        internal Workspace()
        {
            for (int i = 0; i < Delegates.Length; ++i)
                Delegates[i] = Delegate.CreateDelegate(delegateTypes[i], State, functions[i]);
        }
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
            closure = AccessTools.Inner(typeof(TransferMath), "<>c__DisplayClass45_0");
            Type bisect = AccessTools.Inner(typeof(TransferMath), "BisectFunc");
            if (closure == null || bisect == null) throw new MissingMemberException("Stock Lambert callback types");
            functions = new MethodInfo[3];
            delegateTypes = new[] { typeof(Func<double, double>), bisect, bisect };
            for (int i = 0; i < functions.Length; ++i)
                functions[i] = AccessTools.DeclaredMethod(closure, "<SuperiorLambert>b__" + i, new[] { typeof(double) }) ??
                    throw new MissingMethodException("Stock Lambert callback " + i);
            var solver = AccessTools.DeclaredMethod(typeof(TransferMath), nameof(TransferMath.SuperiorLambert));
            var rewrite = AccessTools.DeclaredMethod(typeof(StockLambertWorkspace), nameof(ReuseWorkspace));
            harmony.Patch(solver, transpiler: new HarmonyMethod(rewrite));
            Debug.Log("[KOE Potato Mode] Stock Lambert callbacks reuse per-thread state");
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogWarning("[KOE Potato Mode] Lambert workspace unavailable: " + error.GetBaseException().Message);
        }
        Destroy(this);
    }

    // The verified solver uses its callbacks synchronously and never hands them
    // to another thread. Only the diagnostic exception callback escapes.
    public static object StateForSolve() => (worker ?? (worker = new Workspace())).State;

    public static T Callback<T>(object state, int index) where T : class
    {
        if (worker == null || !ReferenceEquals(state, worker.State))
            return Delegate.CreateDelegate(typeof(T), state, functions[index]) as T;
        return worker.Delegates[index] as T;
    }

    public static IEnumerable<CodeInstruction> ReuseWorkspace(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var createState = AccessTools.DeclaredMethod(typeof(StockLambertWorkspace), nameof(StateForSolve));
        var callback = AccessTools.DeclaredMethod(typeof(StockLambertWorkspace), nameof(Callback));
        var closureAllocation = code.FindAll(op => op.opcode == OpCodes.Newobj &&
            op.operand is ConstructorInfo member && member.DeclaringType == closure);
        if (closureAllocation.Count != 1 || !ReferenceEquals(code[0], closureAllocation[0]))
            throw new InvalidOperationException("Unexpected stock Lambert workspace allocation");

        for (int i = 0; i < functions.Length; ++i)
        {
            int pointer = code.FindIndex(op => op.opcode == OpCodes.Ldftn && Equals(op.operand, functions[i]));
            if (pointer < 0 || pointer == code.Count - 1 || code[pointer + 1].opcode != OpCodes.Newobj ||
                !(code[pointer + 1].operand is ConstructorInfo constructor) || constructor.DeclaringType != delegateTypes[i])
                throw new InvalidOperationException("Unexpected stock Lambert callback " + i);
            code[pointer].opcode = OpCodes.Ldc_I4;
            code[pointer].operand = i;
            code[pointer + 1].opcode = OpCodes.Call;
            code[pointer + 1].operand = callback.MakeGenericMethod(delegateTypes[i]);
        }

        code[0].opcode = OpCodes.Call;
        code[0].operand = createState;
        code.Insert(1, new CodeInstruction(OpCodes.Castclass, closure));
        return code;
    }
}
