using System;
using System.Collections;
using HarmonyLib;
using UnityEngine;

namespace KoePartResidency
{
    internal sealed class SavePartDemand
    {
        static SavePartDemand current;
        readonly StockPartCompiler parts;
        readonly MonoBehaviour host;
        readonly Action<MainMenu, ConfigNode, string> resumeGame;
        readonly Action<QuickSaveLoad, ConfigNode, string, Version> resumeQuickload;
        readonly Action<MainMenu, string, Game.Modes, GameScenes, EditorFacility> resumeNewGame;
        readonly Action<MainMenu> resumeTraining;
        readonly Action<MainMenu> resumeScenario;
        bool loading;

        internal SavePartDemand(Harmony harmony, StockPartCompiler parts, MonoBehaviour host)
        {
            this.parts = parts;
            this.host = host;
            var resume = Required(typeof(MainMenu), "OnLoadDialogPipelineFinished", typeof(ConfigNode), typeof(string));
            var quickload = Required(typeof(QuickSaveLoad), "onQuickloadPipelineFinished",
                                     typeof(ConfigNode), typeof(string), typeof(Version));
            var newGame = Required(typeof(MainMenu), "CreateAndStartGame", typeof(string), typeof(Game.Modes),
                                   typeof(GameScenes), typeof(EditorFacility));
            var training = Required(typeof(MainMenu), "StartTraining");
            var scenario = Required(typeof(MainMenu), "StartScenario");
            resumeGame = (Action<MainMenu, ConfigNode, string>)Delegate.CreateDelegate(
                typeof(Action<MainMenu, ConfigNode, string>), resume);
            resumeQuickload = (Action<QuickSaveLoad, ConfigNode, string, Version>)Delegate.CreateDelegate(
                typeof(Action<QuickSaveLoad, ConfigNode, string, Version>), quickload);
            resumeNewGame = (Action<MainMenu, string, Game.Modes, GameScenes, EditorFacility>)Delegate.CreateDelegate(
                typeof(Action<MainMenu, string, Game.Modes, GameScenes, EditorFacility>), newGame);
            resumeTraining = (Action<MainMenu>)Delegate.CreateDelegate(typeof(Action<MainMenu>), training);
            resumeScenario = (Action<MainMenu>)Delegate.CreateDelegate(typeof(Action<MainMenu>), scenario);
            harmony.Patch(resume, prefix: new HarmonyMethod(typeof(SavePartDemand), nameof(BeforeResume)));
            harmony.Patch(quickload, prefix: new HarmonyMethod(typeof(SavePartDemand), nameof(BeforeQuickload)));
            harmony.Patch(newGame, prefix: new HarmonyMethod(typeof(SavePartDemand), nameof(BeforeNewGame)));
            harmony.Patch(training, prefix: new HarmonyMethod(typeof(SavePartDemand), nameof(BeforeTraining)));
            harmony.Patch(scenario, prefix: new HarmonyMethod(typeof(SavePartDemand), nameof(BeforeScenario)));
            current = this;
        }

        static System.Reflection.MethodInfo Required(Type type, string name, params Type[] arguments)
        {
            var method = AccessTools.DeclaredMethod(type, name, arguments);
            if (method == null || method.ReturnType != typeof(void))
                throw new MissingMethodException(type.FullName, name);
            return method;
        }

        static bool BeforeResume(MainMenu __instance, ConfigNode __0, string __1)
        {
            return current == null || !current.parts.HasPending ||
                   current.Schedule(__instance, __0, () => current.resumeGame(__instance, __0, __1));
        }

        static bool BeforeQuickload(QuickSaveLoad __instance, ConfigNode __0, string __1, Version __2)
        {
            return current == null || !current.parts.HasPending ||
                   current.Schedule(__instance, __0, () => current.resumeQuickload(__instance, __0, __1, __2));
        }

        static bool BeforeNewGame(MainMenu __instance, string __0, Game.Modes __1, GameScenes __2, EditorFacility __3)
        {
            return __1 == Game.Modes.SANDBOX || current == null || !current.parts.HasPending ||
                   current.Schedule(__instance, current.parts.PendingParts(),
                                    () => current.resumeNewGame(__instance, __0, __1, __2, __3));
        }

        static bool BeforeTraining(MainMenu __instance)
        {
            return current == null || !current.parts.HasPending ||
                   current.Schedule(__instance, current.parts.PendingParts(), () => current.resumeTraining(__instance));
        }

        static bool BeforeScenario(MainMenu __instance)
        {
            return current == null || !current.parts.HasPending ||
                   current.Schedule(__instance, current.parts.PendingParts(), () => current.resumeScenario(__instance));
        }

        bool Schedule(MonoBehaviour owner, ConfigNode save, Action resume)
        {
            var game = save?.GetNode("GAME") ?? save;
            bool sandbox = string.Equals(game?.GetValue("Mode"), nameof(Game.Modes.SANDBOX), StringComparison.OrdinalIgnoreCase);
            return Schedule(owner, sandbox ? parts.PendingInSave(save) : parts.PendingParts(), resume);
        }

        bool Schedule(MonoBehaviour owner, string[] needed, Action resume)
        {
            if (loading)
                return false;
            if (needed.Length == 0)
                return true;
            loading = true;
            host.StartCoroutine(CompileAndResume(owner, needed, resume));
            return false;
        }

        IEnumerator CompileAndResume(MonoBehaviour owner, string[] needed, Action resume)
        {
            try
            {
                foreach (string part in needed)
                {
                    if (owner == null)
                        yield break;
                    yield return parts.EnsureCompiled(part);
                }
            }
            finally
            {
                loading = false;
            }
            if (owner != null)
                resume();
        }
    }
}
