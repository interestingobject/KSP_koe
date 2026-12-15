using System;
using System.Collections;
using HarmonyLib;
using KSP.UI.Screens;
using UnityEngine;

namespace KoePartResidency
{
    internal sealed class EditorCraftDemand
    {
        static EditorCraftDemand current;

        readonly StockPartCompiler parts;
        readonly MonoBehaviour host;
        readonly Action<EditorLogic, ConfigNode, CraftBrowserDialog.LoadType> openCraft;
        readonly Action<EditorLogic, string, CraftBrowserDialog.LoadType> openPath;
        bool loading;

        internal EditorCraftDemand(Harmony harmony, StockPartCompiler parts, MonoBehaviour host)
        {
            this.parts = parts;
            this.host = host;
            var type = typeof(EditorLogic);
            openCraft = Bind<ConfigNode>(type);
            openPath = Bind<string>(type);
            try
            {
                StockLoaderHooks.Patch<EditorCraftDemand>(harmony, type, "ShipToLoadSelected", nameof(BeforeNode),
                                                         typeof(ConfigNode), typeof(CraftBrowserDialog.LoadType));
                StockLoaderHooks.Patch<EditorCraftDemand>(harmony, type, "ShipToLoadSelected", nameof(BeforeFile),
                                                         typeof(string), typeof(CraftBrowserDialog.LoadType));
                current = this;
            }
            catch
            {
                harmony.UnpatchAll(harmony.Id);
                throw;
            }
        }

        static Action<EditorLogic, T, CraftBrowserDialog.LoadType> Bind<T>(Type type)
        {
            var method = AccessTools.DeclaredMethod(type, "ShipToLoadSelected",
                                                    new[] { typeof(T), typeof(CraftBrowserDialog.LoadType) });
            if (method == null || method.ReturnType != typeof(void))
                throw new MissingMethodException(type.FullName, "ShipToLoadSelected(" + typeof(T).Name + ")");
            return (Action<EditorLogic, T, CraftBrowserDialog.LoadType>)Delegate.CreateDelegate(
                typeof(Action<EditorLogic, T, CraftBrowserDialog.LoadType>), method);
        }

        static bool BeforeNode(EditorLogic __instance, ConfigNode __0, CraftBrowserDialog.LoadType __1)
        {
            return current == null || !current.parts.HasPending ||
                   current.Schedule(__instance, __0, () => current.openCraft(__instance, __0, __1));
        }

        static bool BeforeFile(EditorLogic __instance, string __0, CraftBrowserDialog.LoadType __1)
        {
            if (current == null || !current.parts.HasPending)
                return true;
            if (current.loading || string.IsNullOrWhiteSpace(__0))
                return !current.loading;
            return current.Schedule(__instance, ConfigNode.Load(__0), () => current.openPath(__instance, __0, __1));
        }

        bool Schedule(EditorLogic editor, ConfigNode craft, Action continuation)
        {
            if (loading)
                return false;
            var partsToLoad = parts.PendingInCraft(craft);
            if (partsToLoad.Length == 0)
                return true;
            loading = true;
            host.StartCoroutine(CompileThenOpen(editor, partsToLoad, continuation));
            return false;
        }

        IEnumerator CompileThenOpen(EditorLogic editor, string[] partsToLoad, Action continuation)
        {
            try
            {
                foreach (string part in partsToLoad)
                {
                    if (editor == null || EditorLogic.fetch != editor)
                        yield break;
                    yield return parts.EnsureCompiled(part);
                }
            }
            finally
            {
                loading = false;
            }
            if (editor != null && EditorLogic.fetch == editor)
                continuation();
        }
    }
}
