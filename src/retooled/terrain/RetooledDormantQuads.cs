using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

namespace Koe.Retooled
{
    public static class RetooledDormantQuads
    {
        private const string Owner = "koe.retooled.dormant-quads";
        private static readonly ConditionalWeakTable<PQSCache, PqsDormantBuffers> Pools =
            new ConditionalWeakTable<PQSCache, PqsDormantBuffers>();
        private static bool enabled;
        public static long ReleasedBytes { get; private set; }
        public static long RestoredQuads { get; private set; }

        public static string Install()
        {
            var get = AccessTools.DeclaredMethod(typeof(PQSCache), "GetQuad");
            var increase = AccessTools.DeclaredMethod(typeof(PQSCache), "IncreasePQCache");
            var publish = AccessTools.DeclaredMethod(typeof(PQSCache), "AddPendingQuads");
            if (!Reviewed(get, "332D884A8008BEDA0D6E78AE2FDC6BAB25DEFD76CD87421B87FE2F69E4ABAE1A") ||
                !Reviewed(increase, "18E111B5530A1ED79327022F11C7CA5EF788B5F2997836DB863917B537CE8F90") ||
                !Reviewed(publish, "62835B199DAFD4A119388EABDF5535F220ADA9F2B4D00953A180AB96445B17C7"))
                return "Requires the reviewed Retooled PQS pool publication and acquisition methods";
            var harmony = new Harmony(Owner);
            try
            {
                var before = new HarmonyMethod(typeof(RetooledDormantQuads), nameof(BeforePublish));
                var after = new HarmonyMethod(typeof(RetooledDormantQuads), nameof(AfterPublish));
                harmony.Patch(increase, prefix: before, postfix: after);
                harmony.Patch(publish, prefix: before, postfix: after);
                harmony.Patch(get, postfix: new HarmonyMethod(typeof(RetooledDormantQuads), nameof(Restore)));
                return "Installed";
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                return error.GetBaseException().Message;
            }
        }

        private static bool Reviewed(MethodInfo method, string fingerprint)
        {
            return MethodContract.Matches(method, fingerprint) && Harmony.GetPatchInfo(method) == null;
        }

        public static void SetEnabled(bool value)
        {
            enabled = value;
            if (enabled && PQSCache.Instance != null && PQSCache.Instance.cachePQUnassigned != null)
                Defer(PQSCache.Instance, PQSCache.Instance.cachePQUnassigned.Count);
        }

        private static void BeforePublish(PQSCache __instance, out int __state)
        {
            __state = __instance.cachePQUnassigned == null ? 0 : __instance.cachePQUnassigned.Count;
        }

        private static void AfterPublish(PQSCache __instance, int __state)
        {
            if (enabled && __instance.cachePQUnassigned != null)
                Defer(__instance, __instance.cachePQUnassigned.Count - __state);
        }

        private static void Defer(PQSCache owner, int count)
        {
            if (count <= 0 || PQS.cacheVerts == null || PQS.cacheNormals == null ||
                PQS.cacheVerts.Length == 0 || PQS.cacheNormals.Length == 0) return;

            var buffers = Pools.GetValue(owner, ignored => new PqsDormantBuffers(PQS.cacheVerts, PQS.cacheNormals));
            // Both Retooled publishers push completed quads at the top of the stack.
            // Pending Unity instantiation is untouched until the pool owns its results.
            foreach (var quad in owner.cachePQUnassigned)
            {
                if (count-- == 0) break;
                if (quad == null || quad.isActive || quad.isBuilt || quad.isVisible || quad.isSubdivided) continue;
                ReleasedBytes += buffers.Defer(quad);
            }
        }

        private static void Restore(PQSCache __instance, PQ __result)
        {
            PqsDormantBuffers buffers;
            if (__result == null || !Pools.TryGetValue(__instance, out buffers)) return;
            bool deferred = buffers.IsDeferred(__result);
            buffers.Restore(__result);
            if (deferred) RestoredQuads++;
        }
    }
}
