using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;

namespace KoePersistentThrustQueries
{
    // AI-generated comment: PersistentThrust's PersistentEngine runs UniLinq queries (Sum, Average, Max, Count,
    // Any, FirstOrDefault, SelectMany(...).Any/FirstOrDefault) over arrays, lists and queues every frame and every
    // physics step; each call boxes an enumerator or allocates an iterator. Those call sites now go to the helpers
    // below. For arrays, List<T> and Queue<T> a helper walks the elements in UniLinq's order with UniLinq's
    // accumulator type and Math.Max argument order, so the results are the same bits. Any other source, or a null
    // argument, is passed to the original UniLinq method, with the same exceptions. Utils.FormatThrust, a pure
    // String.Format, is cached by the exact argument bits for the current culture.
    // KOE_PERSISTENT_THRUST_AUDIT=1 also runs every UniLinq call and counts differences.
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class Bootstrap : MonoBehaviour
    {
        const string Id = "KerbalOverEngineering.PersistentThrust.QueryAllocations";
        internal const string ReviewedHash = "ac00c0a8db0564a8a5b78201a654bce83211e2c9a8751f4259f95e1312dcd919";
        internal const string ReviewedHash1731 = "1d1c02c51352ee7e0dff99ac5a42c3de8d1c56accb8b6864f8c8d0181caf5a7c";
        public static bool Audit;
        public static long Checks, Mismatches, Rewritten;

        public void Awake()
        {
            Type engine = AccessTools.TypeByName("PersistentThrust.PersistentEngine");
            Type utilities = AccessTools.TypeByName("PersistentThrust.Utils");
            if (engine == null || utilities == null)
            {
                Destroy(this);
                return;
            }

            var harmony = new Harmony(Id);
            try
            {
                if (!IsReviewedHash(Hash(engine.Assembly.Location)))
                    throw new NotSupportedException("PersistentThrust.dll has not been reviewed for this build");
                MethodInfo format = FormatMethod(utilities);
                List<MethodInfo> targets = Targets(engine);
                foreach (MethodInfo target in targets)
                {
                    if (Harmony.GetPatchInfo(target) != null)
                        throw new NotSupportedException(target.Name + " is already patched");
                }

                if (Harmony.GetPatchInfo(format) != null)
                    throw new NotSupportedException("FormatThrust is already patched");
                Audit = Environment.GetEnvironmentVariable("KOE_PERSISTENT_THRUST_AUDIT") == "1";
                foreach (MethodInfo target in targets)
                    harmony.Patch(target, null, null, new HarmonyMethod(typeof(Bootstrap), "Rewrite"));
                harmony.Patch(format, new HarmonyMethod(typeof(Bootstrap), "BeforeFormat"), new HarmonyMethod(typeof(Bootstrap), "AfterFormat"));
                Application.quitting += Report;
                Debug.Log("[KOE PersistentThrustQueries] " + Rewritten + " query call sites in " + targets.Count + " methods; audit=" + Audit);
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Id);
                Debug.LogError("[KOE PersistentThrustQueries] Disabled: " + error.Message);
            }

            Destroy(this);
        }

        internal static bool IsReviewedHash(string hash)
        {
            return hash == ReviewedHash || hash == ReviewedHash1731;
        }

        static string Hash(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        static void Report()
        {
            Debug.Log("[KOE PersistentThrustQueries] checks=" + Checks + " mismatches=" + Mismatches);
        }

        // AI-generated comment: FormatThrust must still only call String.Format and read no field.
        internal static MethodInfo FormatMethod(Type utilities)
        {
            MethodInfo format = AccessTools.DeclaredMethod(utilities, "FormatThrust", new[] { typeof(double) });
            if (format == null || format.ReturnType != typeof(string) || !format.IsStatic)
                throw new NotSupportedException("Utils.FormatThrust(double) changed");
            foreach (CodeInstruction instruction in PatchProcessor.GetOriginalInstructions(format))
            {
                if (instruction.opcode == OpCodes.Ldsfld || instruction.opcode == OpCodes.Ldfld
                    || instruction.opcode == OpCodes.Stsfld || instruction.opcode == OpCodes.Stfld)
                    throw new NotSupportedException("FormatThrust uses a field");
                var method = instruction.operand as MethodInfo;
                if (method != null && !(method.DeclaringType == typeof(string) && method.Name == "Format"))
                    throw new NotSupportedException("FormatThrust calls " + method.Name);
            }

            return format;
        }

        internal static List<MethodInfo> Targets(Type engine)
        {
            var types = new List<Type>();
            types.Add(engine);
            types.AddRange(engine.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
            var targets = new List<MethodInfo>();
            BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (Type type in types)
            {
                foreach (MethodInfo method in type.GetMethods(all))
                {
                    if (method.GetMethodBody() == null || method.IsGenericMethodDefinition || method.ContainsGenericParameters)
                        continue;
                    if (CountSites(PatchProcessor.GetOriginalInstructions(method)) > 0)
                        targets.Add(method);
                }
            }

            if (targets.Count == 0)
                throw new NotSupportedException("No UniLinq call sites found in PersistentEngine");
            return targets;
        }

        static bool IsUniLinq(MethodInfo method)
        {
            return method != null && method.DeclaringType != null && method.DeclaringType.FullName == "UniLinq.Enumerable";
        }

        static bool IsFunc(Type type, int arguments)
        {
            return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Func<,>) && type.GetGenericArguments().Length == arguments;
        }

        // AI-generated comment: The helper for a UniLinq call, or null when the overload is not handled.
        internal static string Helper(MethodInfo method)
        {
            if (!IsUniLinq(method))
                return null;
            ParameterInfo[] parameters = method.GetParameters();
            if (method.Name == "Count")
                return parameters.Length == 1 && method.IsGenericMethod ? "CountN" : null;
            if (method.Name == "Max")
                return parameters.Length == 1 && parameters[0].ParameterType == typeof(IEnumerable<float>) ? "MaxF" : null;
            if (method.Name == "Average" && parameters.Length == 1)
                return parameters[0].ParameterType == typeof(IEnumerable<float>) ? "AverageF" : null;
            if ((method.Name == "Sum" || method.Name == "Average") && parameters.Length == 2 && IsFunc(parameters[1].ParameterType, 2))
            {
                Type result = parameters[1].ParameterType.GetGenericArguments()[1];
                if (method.Name == "Sum" && result == typeof(float))
                    return "SumF";
                if (method.Name == "Sum" && result == typeof(double))
                    return "SumD";
                if (method.Name == "Average" && result == typeof(float))
                    return "AverageSelectF";
                return null;
            }

            if (method.Name == "Any" || method.Name == "FirstOrDefault")
            {
                bool predicate = parameters.Length == 2 && IsFunc(parameters[1].ParameterType, 2);
                if (parameters.Length == 1)
                    return method.Name == "Any" ? "Any" : "First";
                if (predicate)
                    return method.Name == "Any" ? "AnyWhere" : "FirstWhere";
            }

            return null;
        }

        static bool IsSelectMany(MethodInfo method)
        {
            return IsUniLinq(method)
                && method.Name == "SelectMany"
                && method.GetGenericArguments().Length == 2
                && method.GetParameters().Length == 2
                && IsFunc(method.GetParameters()[1].ParameterType, 2);
        }

        static bool IsSingleArgumentAnyOrFirst(MethodInfo method)
        {
            return IsUniLinq(method)
                && method.GetParameters().Length == 1
                && (method.Name == "Any" || method.Name == "FirstOrDefault");
        }

        internal static int CountSites(List<CodeInstruction> code)
        {
            int sites = 0;
            for (int i = 0; i < code.Count; i++)
            {
                var method = code[i].operand as MethodInfo;
                if (method == null)
                    continue;
                if (IsSelectMany(method))
                {
                    if (i + 1 < code.Count && IsSingleArgumentAnyOrFirst(code[i + 1].operand as MethodInfo))
                        sites++;
                }
                else if (Helper(method) != null)
                {
                    sites++;
                }
            }

            return sites;
        }

        public static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source)
        {
            var code = new List<CodeInstruction>(source);
            for (int i = 0; i < code.Count; i++)
            {
                var method = code[i].operand as MethodInfo;
                if (method == null || (code[i].opcode != OpCodes.Call && code[i].opcode != OpCodes.Callvirt))
                    continue;
                if (IsSelectMany(method))
                {
                    var next = i + 1 < code.Count ? code[i + 1].operand as MethodInfo : null;
                    if (IsSingleArgumentAnyOrFirst(next) && code[i + 1].labels.Count == 0)
                    {
                        string name = next.Name == "Any" ? "SelectManyAny" : "SelectManyFirst";
                        code[i].opcode = OpCodes.Call;
                        code[i].operand = AccessTools.Method(typeof(Queries), name).MakeGenericMethod(method.GetGenericArguments());
                        code[i + 1].opcode = OpCodes.Nop;
                        code[i + 1].operand = null;
                        Rewritten++;
                    }

                    continue;
                }

                string helper = Helper(method);
                if (helper == null)
                    continue;
                MethodInfo replacement = AccessTools.Method(typeof(Queries), helper);
                if (replacement.IsGenericMethodDefinition)
                    replacement = replacement.MakeGenericMethod(method.GetGenericArguments());
                code[i].opcode = OpCodes.Call;
                code[i].operand = replacement;
                Rewritten++;
            }

            return code;
        }

        static readonly Dictionary<long, string> formatted = new Dictionary<long, string>();
        static CultureInfo formatCulture;

        static bool BeforeFormat(double __0, ref string __result, out bool __state)
        {
            if (!ReferenceEquals(CultureInfo.CurrentCulture, formatCulture))
            {
                formatted.Clear();
                formatCulture = CultureInfo.CurrentCulture;
            }

            string text;
            if (!Audit && formatted.TryGetValue(BitConverter.DoubleToInt64Bits(__0), out text))
            {
                __result = text;
                __state = false;
                return false;
            }

            __state = true;
            return true;
        }

        static void AfterFormat(double __0, string __result, bool __state)
        {
            if (!__state)
                return;
            long key = BitConverter.DoubleToInt64Bits(__0);
            string cached;
            if (Audit && formatted.TryGetValue(key, out cached))
            {
                Checks++;
                if (cached != __result)
                    Mismatches++;
            }

            if (formatted.Count >= 256)
                formatted.Clear();
            formatted[key] = __result;
        }
    }

    // AI-generated comment: Allocation-free equivalents of the UniLinq overloads PersistentEngine calls.
    public static class Queries
    {
        static bool SameFloat(float left, float right)
        {
            return BitConverter.ToInt32(BitConverter.GetBytes(left), 0) == BitConverter.ToInt32(BitConverter.GetBytes(right), 0);
        }

        static bool SameDouble(double left, double right)
        {
            return BitConverter.DoubleToInt64Bits(left) == BitConverter.DoubleToInt64Bits(right);
        }

        static void Check(bool same)
        {
            Bootstrap.Checks++;
            if (!same)
                Bootstrap.Mismatches++;
        }

        public static float SumF<T>(IEnumerable<T> source, Func<T, float> selector)
        {
            float result = SumFDirect(source, selector);
            if (Bootstrap.Audit)
                Check(SameFloat(result, UniLinq.Enumerable.Sum(source, selector)));
            return result;
        }

        public static double SumD<T>(IEnumerable<T> source, Func<T, double> selector)
        {
            double result = SumDDirect(source, selector);
            if (Bootstrap.Audit)
                Check(SameDouble(result, UniLinq.Enumerable.Sum(source, selector)));
            return result;
        }

        public static float AverageSelectF<T>(IEnumerable<T> source, Func<T, float> selector)
        {
            float result = AverageSelectFDirect(source, selector);
            if (Bootstrap.Audit)
                Check(SameFloat(result, UniLinq.Enumerable.Average(source, selector)));
            return result;
        }

        public static float MaxF(IEnumerable<float> source)
        {
            float result = MaxFDirect(source);
            if (Bootstrap.Audit)
                Check(SameFloat(result, UniLinq.Enumerable.Max(source)));
            return result;
        }

        public static float AverageF(IEnumerable<float> source)
        {
            float result = AverageFDirect(source);
            if (Bootstrap.Audit)
                Check(SameFloat(result, UniLinq.Enumerable.Average(source)));
            return result;
        }

        public static int CountN<T>(IEnumerable<T> source)
        {
            int result = CountNDirect(source);
            if (Bootstrap.Audit)
                Check(result == UniLinq.Enumerable.Count(source));
            return result;
        }

        public static bool AnyWhere<T>(IEnumerable<T> source, Func<T, bool> predicate)
        {
            bool result = AnyWhereDirect(source, predicate);
            if (Bootstrap.Audit)
                Check(result == UniLinq.Enumerable.Any(source, predicate));
            return result;
        }

        public static bool Any<T>(IEnumerable<T> source)
        {
            bool result = AnyDirect(source);
            if (Bootstrap.Audit)
                Check(result == UniLinq.Enumerable.Any(source));
            return result;
        }

        public static T FirstWhere<T>(IEnumerable<T> source, Func<T, bool> predicate)
        {
            T result = FirstWhereDirect(source, predicate);
            if (Bootstrap.Audit)
                Check(EqualityComparer<T>.Default.Equals(result, UniLinq.Enumerable.FirstOrDefault(source, predicate)));
            return result;
        }

        public static T First<T>(IEnumerable<T> source)
        {
            T result = FirstDirect(source);
            if (Bootstrap.Audit)
                Check(EqualityComparer<T>.Default.Equals(result, UniLinq.Enumerable.FirstOrDefault(source)));
            return result;
        }

        public static bool SelectManyAny<TSource, TResult>(IEnumerable<TSource> source, Func<TSource, IEnumerable<TResult>> selector)
        {
            bool result = SelectManyAnyDirect(source, selector);
            if (Bootstrap.Audit)
                Check(result == UniLinq.Enumerable.Any(UniLinq.Enumerable.SelectMany(source, selector)));
            return result;
        }

        public static TResult SelectManyFirst<TSource, TResult>(IEnumerable<TSource> source, Func<TSource, IEnumerable<TResult>> selector)
        {
            TResult result = SelectManyFirstDirect(source, selector);
            if (Bootstrap.Audit)
                Check(EqualityComparer<TResult>.Default.Equals(result, UniLinq.Enumerable.FirstOrDefault(UniLinq.Enumerable.SelectMany(source, selector))));
            return result;
        }

        internal static float SumFDirect<T>(IEnumerable<T> source, Func<T, float> selector)
        {
            T[] array = source as T[];
            List<T> list = source as List<T>;
            if (selector == null || (array == null && list == null))
                return UniLinq.Enumerable.Sum(source, selector);
            float sum = 0f;
            int count = array != null ? array.Length : list.Count;
            for (int i = 0; i < count; i++)
                sum = sum + selector(array != null ? array[i] : list[i]);
            return sum;
        }

        internal static double SumDDirect<T>(IEnumerable<T> source, Func<T, double> selector)
        {
            T[] array = source as T[];
            List<T> list = source as List<T>;
            if (selector == null || (array == null && list == null))
                return UniLinq.Enumerable.Sum(source, selector);
            double sum = 0.0;
            int count = array != null ? array.Length : list.Count;
            for (int i = 0; i < count; i++)
                sum = sum + selector(array != null ? array[i] : list[i]);
            return sum;
        }

        // AI-generated comment: UniLinq: float sum, long count, sum / (float)count; it throws on an empty source,
        // so an empty source is passed to it.
        internal static float AverageSelectFDirect<T>(IEnumerable<T> source, Func<T, float> selector)
        {
            T[] array = source as T[];
            List<T> list = source as List<T>;
            int count = array != null ? array.Length : (list != null ? list.Count : 0);
            if (selector == null || count == 0)
                return UniLinq.Enumerable.Average(source, selector);
            float sum = 0f;
            long n = 0;
            for (int i = 0; i < count; i++)
            {
                sum = sum + selector(array != null ? array[i] : list[i]);
                n++;
            }

            return sum / (float)n;
        }

        internal static float MaxFDirect(IEnumerable<float> source)
        {
            Queue<float> queue = source as Queue<float>;
            if (queue != null && queue.Count > 0)
            {
                float max = float.MinValue;
                foreach (float value in queue)
                    max = Math.Max(value, max);
                return max;
            }

            float[] array = source as float[];
            if (array != null && array.Length > 0)
            {
                float max = float.MinValue;
                for (int i = 0; i < array.Length; i++)
                    max = Math.Max(array[i], max);
                return max;
            }

            List<float> list = source as List<float>;
            if (list != null && list.Count > 0)
            {
                float max = float.MinValue;
                for (int i = 0; i < list.Count; i++)
                    max = Math.Max(list[i], max);
                return max;
            }

            return UniLinq.Enumerable.Max(source);
        }

        internal static float AverageFDirect(IEnumerable<float> source)
        {
            Queue<float> queue = source as Queue<float>;
            if (queue != null && queue.Count > 0)
            {
                float sum = 0f;
                long n = 0;
                foreach (float value in queue)
                {
                    sum = sum + value;
                    n++;
                }

                return sum / (float)n;
            }

            float[] array = source as float[];
            if (array != null && array.Length > 0)
            {
                float sum = 0f;
                long n = 0;
                for (int i = 0; i < array.Length; i++)
                {
                    sum = sum + array[i];
                    n++;
                }

                return sum / (float)n;
            }

            List<float> list = source as List<float>;
            if (list != null && list.Count > 0)
            {
                float sum = 0f;
                long n = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    sum = sum + list[i];
                    n++;
                }

                return sum / (float)n;
            }

            return UniLinq.Enumerable.Average(source);
        }

        // AI-generated comment: Queue<T> is not an ICollection<T>, so UniLinq counts it through its enumerator;
        // its Count property is the same number.
        internal static int CountNDirect<T>(IEnumerable<T> source)
        {
            Queue<T> queue = source as Queue<T>;
            if (queue != null)
                return queue.Count;
            ICollection<T> collection = source as ICollection<T>;
            if (collection != null)
                return collection.Count;
            return UniLinq.Enumerable.Count(source);
        }

        internal static bool AnyWhereDirect<T>(IEnumerable<T> source, Func<T, bool> predicate)
        {
            T[] array = source as T[];
            List<T> list = source as List<T>;
            if (predicate == null || (array == null && list == null))
                return UniLinq.Enumerable.Any(source, predicate);
            int count = array != null ? array.Length : list.Count;
            for (int i = 0; i < count; i++)
            {
                if (predicate(array != null ? array[i] : list[i]))
                    return true;
            }

            return false;
        }

        internal static bool AnyDirect<T>(IEnumerable<T> source)
        {
            T[] array = source as T[];
            if (array != null)
                return array.Length > 0;
            List<T> list = source as List<T>;
            if (list != null)
                return list.Count > 0;
            return UniLinq.Enumerable.Any(source);
        }

        internal static T FirstWhereDirect<T>(IEnumerable<T> source, Func<T, bool> predicate)
        {
            T[] array = source as T[];
            List<T> list = source as List<T>;
            if (predicate == null || (array == null && list == null))
                return UniLinq.Enumerable.FirstOrDefault(source, predicate);
            int count = array != null ? array.Length : list.Count;
            for (int i = 0; i < count; i++)
            {
                T item = array != null ? array[i] : list[i];
                if (predicate(item))
                    return item;
            }

            return default(T);
        }

        internal static T FirstDirect<T>(IEnumerable<T> source)
        {
            T[] array = source as T[];
            if (array != null)
                return array.Length > 0 ? array[0] : default(T);
            List<T> list = source as List<T>;
            if (list != null)
                return list.Count > 0 ? list[0] : default(T);
            return UniLinq.Enumerable.FirstOrDefault(source);
        }

        internal static bool SelectManyAnyDirect<TSource, TResult>(IEnumerable<TSource> source, Func<TSource, IEnumerable<TResult>> selector)
        {
            TSource[] array = source as TSource[];
            List<TSource> list = source as List<TSource>;
            if (selector == null || (array == null && list == null))
                return UniLinq.Enumerable.Any(UniLinq.Enumerable.SelectMany(source, selector));
            int count = array != null ? array.Length : list.Count;
            for (int i = 0; i < count; i++)
            {
                IEnumerable<TResult> inner = selector(array != null ? array[i] : list[i]);
                if (inner == null)
                    throw new NullReferenceException();
                if (NotEmpty(inner))
                    return true;
            }

            return false;
        }

        internal static TResult SelectManyFirstDirect<TSource, TResult>(IEnumerable<TSource> source, Func<TSource, IEnumerable<TResult>> selector)
        {
            TSource[] array = source as TSource[];
            List<TSource> list = source as List<TSource>;
            if (selector == null || (array == null && list == null))
                return UniLinq.Enumerable.FirstOrDefault(UniLinq.Enumerable.SelectMany(source, selector));
            int count = array != null ? array.Length : list.Count;
            for (int i = 0; i < count; i++)
            {
                IEnumerable<TResult> inner = selector(array != null ? array[i] : list[i]);
                if (inner == null)
                    throw new NullReferenceException();
                List<TResult> innerList = inner as List<TResult>;
                if (innerList != null)
                {
                    if (innerList.Count > 0)
                        return innerList[0];
                    continue;
                }

                TResult[] innerArray = inner as TResult[];
                if (innerArray != null)
                {
                    if (innerArray.Length > 0)
                        return innerArray[0];
                    continue;
                }

                using (IEnumerator<TResult> items = inner.GetEnumerator())
                {
                    if (items.MoveNext())
                        return items.Current;
                }
            }

            return default(TResult);
        }

        static bool NotEmpty<TResult>(IEnumerable<TResult> inner)
        {
            List<TResult> list = inner as List<TResult>;
            if (list != null)
                return list.Count > 0;
            TResult[] array = inner as TResult[];
            if (array != null)
                return array.Length > 0;
            using (IEnumerator<TResult> items = inner.GetEnumerator())
                return items.MoveNext();
        }
    }
}
