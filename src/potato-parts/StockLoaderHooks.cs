using System;
using HarmonyLib;

namespace KoePartResidency
{
    internal static class StockLoaderHooks
    {
        internal static Action<DatabaseLoader<TAsset>, TValue> Bind<TAsset, TValue>(string methodName)
            where TAsset : class
        {
            var loader = typeof(DatabaseLoader<TAsset>);
            var method = AccessTools.DeclaredMethod(loader, methodName, new[] { typeof(TValue) });
            if (method == null)
                throw new MissingMethodException(loader.FullName, methodName);
            return (Action<DatabaseLoader<TAsset>, TValue>)Delegate.CreateDelegate(
                typeof(Action<DatabaseLoader<TAsset>, TValue>), method);
        }

        internal static void Patch<THooks>(Harmony harmony, Type owner, string methodName, string hook,
                                           params Type[] parameters)
        {
            var method = AccessTools.DeclaredMethod(owner, methodName, parameters);
            if (method == null)
                throw new MissingMethodException(owner.FullName, methodName);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(THooks), hook));
        }
    }
}
