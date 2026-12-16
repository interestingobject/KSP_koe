using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockFieldLabelDemand : MonoBehaviour
{
    private const string Owner = "koe.potato.field-label-demand";
    private static readonly Guid ReviewedStock = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");
    private static readonly UI_Label Pending = new UI_Label();

    private void Awake()
    {
        var harmony = new Harmony(Owner);
        try
        {
            if (StartupOptions.ActivePotatoProfile != PotatoProfile.V256R1024 ||
                typeof(BaseField).Module.ModuleVersionId != ReviewedStock)
                return;

            var factory = AccessTools.DeclaredMethod(typeof(BaseField), "SetupUIControlLabel", Type.EmptyTypes);
            var flight = AccessTools.DeclaredPropertyGetter(typeof(BaseField), "uiControlFlight");
            var editor = AccessTools.DeclaredPropertyGetter(typeof(BaseField), "uiControlEditor");
            if (factory?.ReturnType != typeof(UI_Control) || flight?.ReturnType != typeof(UI_Control) ||
                editor?.ReturnType != typeof(UI_Control))
                return;

            harmony.Patch(flight, prefix: Hook(nameof(AccessFlightLabel)));
            harmony.Patch(editor, prefix: Hook(nameof(AccessEditorLabel)));
            harmony.Patch(factory, prefix: Hook(nameof(DeferLabel)));
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogWarning("[KOE Potato Mode] Field label demand unavailable: " + error.GetBaseException().Message);
        }
        finally { Destroy(this); }
    }

    private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(StockFieldLabelDemand), name);

    private static bool DeferLabel(ref UI_Control __result)
    {
        __result = Pending;
        return false;
    }

    // Stock creates a separate default UI_Label for each missing control. Its setup only
    // stores the owning BaseField. Explicit controls still follow the stock setup path.
    private static void AccessFlightLabel(BaseField __instance, ref UI_Control ____uiControlFlight) =>
        AcquireLabel(__instance, ref ____uiControlFlight);

    private static void AccessEditorLabel(BaseField __instance, ref UI_Control ____uiControlEditor) =>
        AcquireLabel(__instance, ref ____uiControlEditor);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AcquireLabel(BaseField field, ref UI_Control stored)
    {
        if (!ReferenceEquals(stored, Pending)) return;
        var label = new UI_Label();
        label.Setup(field);
        stored = label;
    }
}
