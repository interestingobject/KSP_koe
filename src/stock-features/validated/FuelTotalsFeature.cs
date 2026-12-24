using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using HarmonyLib;

public static class FuelTotalsFeature
{
    const string Owner = "soe.stock.fuel-totals";
    const string TestedBody = "76D5C1168432CC54D13CCDA36D68873C75986E94A5EC9B73D8F192EBFF2F68B2";
    static Harmony harmony;
    static MethodInfo target;
    static bool enabled;

    public static string Install()
    {
        var output = typeof(double).MakeByRefType();
        target = AccessTools.DeclaredMethod(typeof(PartSet), "GetConnectedResourceTotals",
            new[] { typeof(int), output, output, typeof(bool), typeof(bool) });
        if (target == null || Harmony.GetPatchInfo(target) != null || !FuelTotalsMath.Available)
            return "Stock fuel totals unavailable";
#if KOE_RETOOLED
        if (!Soe.Menu.MethodContract.Matches(target, "5C796F0F54BECBCDA70567F596B221AAF853CD84C13790EF2B19AC4889C94976"))
            return "Requires the reviewed Retooled fuel totals method";
#else
        using (var hash = SHA256.Create())
        {
            var digest = BitConverter.ToString(hash.ComputeHash(target.GetMethodBody().GetILAsByteArray())).Replace("-", "");
            if (digest != TestedBody) return "Unrecognized stock totals method";
        }
#endif
        harmony = new Harmony(Owner);
        return "Installed";
    }

    public static void SetEnabled(bool value)
    {
        if (enabled == value) return;
        if (value)
            harmony.Patch(target, transpiler: new HarmonyMethod(typeof(FuelTotalsFeature), "Rewrite"));
        else
            harmony.Unpatch(target, HarmonyPatchType.Transpiler, Owner);
        enabled = value;
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> original)
    {
        var body = new List<CodeInstruction>(original);
        var lookup = AccessTools.DeclaredMethod(typeof(PartSet), "GetOrCreateList",
            new[] { typeof(int), typeof(bool), typeof(bool) });
#if KOE_RETOOLED
        int call = body.FindIndex(i => i.Calls(lookup));
        if (call < 0 || call + 2 >= body.Count || body[call + 1].opcode != OpCodes.Stloc_1)
            throw new InvalidOperationException("Unexpected Retooled resource totals entry");
        body.RemoveRange(call + 2, body.Count - call - 2);
        body.Add(new CodeInstruction(OpCodes.Ldloc_1));
        body.Add(new CodeInstruction(OpCodes.Ldarg_S, (byte)4));
#else
        if (body.Count != 99 || !body[12].Calls(lookup) || body[15].opcode != OpCodes.Stloc_0)
            return body;
        var pull = new CodeInstruction(body[10].opcode, body[10].operand);
        body.RemoveRange(16, body.Count - 16);
        body.Add(new CodeInstruction(OpCodes.Ldloc_0));
        body.Add(pull);
#endif
        body.Add(new CodeInstruction(OpCodes.Ldarg_2));
        body.Add(new CodeInstruction(OpCodes.Ldarg_3));
        body.Add(new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(FuelTotalsMath), "Accumulate")));
        body.Add(new CodeInstruction(OpCodes.Ret));
        return body;
    }
}
