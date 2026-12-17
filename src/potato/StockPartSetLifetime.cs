using System;
using System.Collections.Generic;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;
using PartFlowModeEvent = GameEvents.HostedFromToAction<PartResource, PartResource.FlowMode>;
using PartFlowStateEvent = GameEvents.HostedFromToAction<PartResource, bool>;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockPartSetLifetime : MonoBehaviour
{
    private const string Owner = "koe.potato.part-set-lifetime";
    private static readonly Guid ReviewedStock = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");
    private static readonly List<Subscription> subscriptions = new List<Subscription>();
    private static Action<PartSet, PartFlowStateEvent> flowState;
    private static Action<PartSet, PartFlowModeEvent> flowMode;
    private float nextSweep;

    private sealed class Subscription
    {
        private readonly WeakReference<PartSet> target;

        internal Subscription(PartSet set) { target = new WeakReference<PartSet>(set); }
        internal bool Collected => !target.TryGetTarget(out _);

        internal void HandleState(PartFlowStateEvent change)
        {
            if (target.TryGetTarget(out PartSet set)) flowState(set, change);
        }

        internal void HandleMode(PartFlowModeEvent change)
        {
            if (target.TryGetTarget(out PartSet set)) flowMode(set, change);
        }

        internal void Detach()
        {
            GameEvents.onPartResourceFlowStateChange.Remove(HandleState);
            GameEvents.onPartResourceFlowModeChange.Remove(HandleMode);
        }
    }

    private void Awake()
    {
        if (StartupOptions.ActivePotatoProfile != PotatoProfile.V256R1024 ||
            typeof(PartSet).Module.ModuleVersionId != ReviewedStock)
        {
            Destroy(this);
            return;
        }
        try
        {
            var hook = AccessTools.DeclaredMethod(typeof(PartSet), "HookEvents", Type.EmptyTypes);
            if (hook?.ReturnType != typeof(void) || Harmony.GetPatchInfo(hook) != null)
                throw new MissingMethodException(typeof(PartSet).FullName, "HookEvents");

            flowState = Bind<PartFlowStateEvent>("OnFlowStateChange");
            flowMode = Bind<PartFlowModeEvent>("OnFlowModeChange");
            new Harmony(Owner).Patch(hook, prefix: new HarmonyMethod(typeof(StockPartSetLifetime), nameof(Subscribe)));
            DontDestroyOnLoad(gameObject);
        }
        catch (Exception error)
        {
            Debug.LogWarning("[KOE Potato Mode] Part resource-set lifetime unavailable: " + error.GetBaseException().Message);
            Destroy(this);
        }
    }

    private static Action<PartSet, T> Bind<T>(string name)
    {
        var callback = AccessTools.DeclaredMethod(typeof(PartSet), name, new[] { typeof(T) });
        return (Action<PartSet, T>)Delegate.CreateDelegate(typeof(Action<PartSet, T>), callback);
    }

    private static bool Subscribe(PartSet __instance)
    {
        var listener = new Subscription(__instance);
        try
        {
            GameEvents.onPartResourceFlowStateChange.Add(listener.HandleState);
            GameEvents.onPartResourceFlowModeChange.Add(listener.HandleMode);
            subscriptions.Add(listener);

            // This stock finalizer only unregisters the two strong listeners.
            // The weak listeners are pruned on the main thread after collection.
            GC.SuppressFinalize(__instance);
            return false;
        }
        catch
        {
            listener.Detach();
            return true;
        }
    }

    private void Update()
    {
        if (Time.unscaledTime < nextSweep) return;
        nextSweep = Time.unscaledTime + 5;
        ReleaseCollected();
    }

    internal static void ReleaseCollected()
    {
        int kept = 0;
        for (int i = 0; i < subscriptions.Count; ++i)
        {
            var listener = subscriptions[i];
            if (listener.Collected) listener.Detach();
            else subscriptions[kept++] = listener;
        }
        if (kept != subscriptions.Count) subscriptions.RemoveRange(kept, subscriptions.Count - kept);
    }
}
