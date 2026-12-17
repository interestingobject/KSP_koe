using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI;
using Soe.Menu;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockTransferDemand : MonoBehaviour
{
    private const string Owner = "koe.potato.transfer-demand";
    private static readonly ConditionalWeakTable<TransferTypeSimple, PendingCalculation> Pending =
        new ConditionalWeakTable<TransferTypeSimple, PendingCalculation>();
    private static Action<TransferTypeSimple> run;

    private sealed class PendingCalculation
    {
        internal static readonly PendingCalculation Marker = new PendingCalculation();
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
            var transfer = typeof(TransferTypeSimple);
            var calculate = AccessTools.DeclaredMethod(transfer, "DoMathCalcs", Type.EmptyTypes);
            var update = AccessTools.DeclaredMethod(transfer, "OnUpdate", Type.EmptyTypes);
            var frame = AccessTools.DeclaredField(transfer, "appFrame");
            if (calculate == null || update == null || frame?.FieldType != typeof(ManeuverToolUIFrame))
                throw new MissingMemberException("Stock maneuver planner lifecycle");
            run = (Action<TransferTypeSimple>)Delegate.CreateDelegate(typeof(Action<TransferTypeSimple>), calculate);
            harmony.Patch(calculate, prefix: Hook(nameof(WaitForPanel)));
            harmony.Patch(update, postfix: Hook(nameof(ResumeForPanel)));
            Debug.Log("[KOE Potato Mode] Stock transfer planning waits for the maneuver panel");
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogWarning("[KOE Potato Mode] Transfer demand unavailable: " + error.GetBaseException().Message);
        }
        Destroy(this);
    }

    private static HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(StockTransferDemand), method);

    public static bool WaitForPanel(TransferTypeSimple __instance, ManeuverToolUIFrame ___appFrame)
    {
        if (___appFrame == null || ___appFrame.isActiveAndEnabled)
        {
            Pending.Remove(__instance);
            return true;
        }
        Pending.GetValue(__instance, _ => PendingCalculation.Marker);
        return false;
    }

    public static void ResumeForPanel(TransferTypeSimple __instance, ManeuverToolUIFrame ___appFrame)
    {
        if (___appFrame != null && ___appFrame.isActiveAndEnabled && Pending.Remove(__instance))
            run(__instance);
    }
}
