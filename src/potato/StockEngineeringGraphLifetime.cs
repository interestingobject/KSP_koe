using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens;
using Soe.Menu;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockEngineeringGraphLifetime : MonoBehaviour
{
    private const string Owner = "koe.potato.engineering-graph";
    private static readonly Guid ReviewedStock = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");
    private static readonly FieldInfo inventory = AccessTools.DeclaredField(typeof(InventoryPanelController), "Instance");
    private static readonly FieldInfo overlay = AccessTools.DeclaredField(typeof(FuelFlowOverlay), "instance");
    private static FieldInfo graphField;

    private void Awake()
    {
        try
        {
            if (StartupOptions.ActivePotatoProfile != PotatoProfile.V256R1024 ||
                typeof(EngineersReport).Module.ModuleVersionId != ReviewedStock)
                return;

            var field = AccessTools.DeclaredField(typeof(EngineersReport), "sccFlowGraphUCFinder");
            var run = AccessTools.DeclaredMethod(typeof(EngineersReport), "RunTests", Type.EmptyTypes);
            if (field == null || !field.IsStatic || field.FieldType.FullName != "RUI.Algorithms.SCCFlowGraphUCFinder" ||
                run?.ReturnType != typeof(IEnumerator))
                return;

            new Harmony(Owner).Patch(run, postfix: new HarmonyMethod(typeof(StockEngineeringGraphLifetime), nameof(AfterRun)));
            graphField = field;
        }
        catch (Exception error)
        {
            Debug.LogWarning("[KOE Potato Mode] Engineer report graph lifetime unavailable: " + error.GetBaseException().Message);
        }
        finally { Destroy(this); }
    }

    private static void AfterRun(ref IEnumerator __result)
    {
        if (__result != null && graphField != null)
            __result = ReleaseWhenFinished(__result);
    }

    private static IEnumerator ReleaseWhenFinished(IEnumerator stock)
    {
        object ownGraph = null;
        try
        {
            while (true)
            {
                object previous = graphField.GetValue(null);
                bool hasNext;
                try { hasNext = stock.MoveNext(); }
                finally
                {
                    object next = graphField.GetValue(null);
                    if (!ReferenceEquals(previous, next)) ownGraph = next;
                }

                if (!hasNext) yield break;
                yield return stock.Current;
            }
        }
        finally
        {
            try { (stock as IDisposable)?.Dispose(); }
            finally
            {
                if (ownGraph != null && ReferenceEquals(ownGraph, graphField.GetValue(null)))
                    graphField.SetValue(null, null);
            }
        }
    }

    internal static void ReleaseAfterEditorUnloads()
    {
        graphField?.SetValue(null, null);
        ReleaseDestroyedSingleton(inventory);
        ReleaseDestroyedSingleton(overlay);
    }

    private static void ReleaseDestroyedSingleton(FieldInfo field)
    {
        if (field == null || !field.IsStatic) return;
        var instance = field.GetValue(null) as UnityEngine.Object;
        if (!ReferenceEquals(instance, null) && instance == null)
            field.SetValue(null, null);
    }
}
