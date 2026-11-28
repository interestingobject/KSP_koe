using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using HarmonyLib;
using KSP.Localization;
using UnityEngine;

namespace KoeCryoTanksStatus
{
    // AI-generated comment: SimpleBoiloff's ModuleCryoTank.ConsumeCharge rebuilds its part-menu status texts on
    // every physics step for every tank: BoiloffUtils.FormatRate(rate) and, for cooled tanks,
    // Localizer.Format(key, finalCoolingCost.ToString("F2")). Both are pure functions of their arguments, the
    // current culture and the current localization language. Their texts are now cached by the exact argument bits
    // and strings; every cache is dropped when the culture object or the language changes, so each returned text is
    // the one the original call would build.
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class Bootstrap : MonoBehaviour
    {
        const string Id = "KerbalOverEngineering.CryoTanks.StatusTextCache";
        internal const string ReviewedHash = "e51c8a358312d65bb7c814fdf3ca5dfb561079acfaccad2ae8da14f13d9be2d1";
        static readonly Dictionary<long, string> rates = new Dictionary<long, string>();
        static readonly Dictionary<long, string> numbers = new Dictionary<long, string>();
        static readonly Dictionary<string, Dictionary<string, string>> formats = new Dictionary<string, Dictionary<string, string>>();
        static CultureInfo culture;
        static string language;
        // AI-generated comment: Replaceable only so offline tests can run without KSP's localizer.
        internal static Func<string> CurrentLanguage = ReadLanguage;
        public static long Hits, Misses;

        public void Awake()
        {
            if (!KerbalOverEngineering.Options.Settings.Enabled("CryoTanks.StatusTextCache"))
            {
                Destroy(this);
                return;
            }

            var harmony = new Harmony(Id);
            try
            {
                Type utilities = AccessTools.TypeByName("SimpleBoiloff.BoiloffUtils");
                Type tank = AccessTools.TypeByName("SimpleBoiloff.ModuleCryoTank");
                if (utilities == null || tank == null)
                    throw new NotSupportedException("CryoTanks (SimpleBoiloff) is not installed");
                if (Hash(tank.Assembly.Location) != ReviewedHash)
                    throw new NotSupportedException("SimpleBoiloff.dll has not been reviewed for this build");
                MethodInfo rate = AccessTools.DeclaredMethod(utilities, "FormatRate", new[] { typeof(double) });
                MethodInfo consume = AccessTools.DeclaredMethod(tank, "ConsumeCharge");
                if (rate == null || rate.ReturnType != typeof(string) || consume == null)
                    throw new NotSupportedException("SimpleBoiloff members changed");
                CheckFormatRate(PatchProcessor.GetOriginalInstructions(rate));
                CheckConsumeCharge(PatchProcessor.GetOriginalInstructions(consume));
                if (Harmony.GetPatchInfo(rate) != null || Harmony.GetPatchInfo(consume) != null)
                    throw new NotSupportedException("SimpleBoiloff status methods are already patched");
                harmony.Patch(rate, new HarmonyMethod(typeof(Bootstrap), "BeforeRate"), new HarmonyMethod(typeof(Bootstrap), "AfterRate"));
                harmony.Patch(consume, null, null, new HarmonyMethod(typeof(Bootstrap), "Rewrite"));
                Application.quitting += Report;
                Debug.Log("[KOE CryoTanksStatus] Cryo tank status texts are cached by their exact inputs");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Id);
                Debug.LogError("[KOE CryoTanksStatus] Disabled: " + error.Message);
            }

            Destroy(this);
        }

        static string Hash(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        static void Report()
        {
            Debug.Log("[KOE CryoTanksStatus] hits=" + Hits + " misses=" + Misses);
        }

        // AI-generated comment: FormatRate may only use its argument, constants, Localizer.Format and
        // Double/Object.ToString; it reads and writes no field.
        internal static void CheckFormatRate(List<CodeInstruction> code)
        {
            foreach (CodeInstruction instruction in code)
            {
                if (instruction.opcode == OpCodes.Ldfld || instruction.opcode == OpCodes.Ldsfld
                    || instruction.opcode == OpCodes.Stfld || instruction.opcode == OpCodes.Stsfld
                    || instruction.opcode == OpCodes.Ldflda || instruction.opcode == OpCodes.Ldsflda)
                    throw new NotSupportedException("FormatRate uses a field");
                var method = instruction.operand as MethodInfo;
                if (method == null)
                    continue;
                bool allowed = (method.DeclaringType == typeof(Localizer) && method.Name == "Format")
                    || (method.DeclaringType == typeof(double) && method.Name == "ToString")
                    || (method.DeclaringType == typeof(object) && method.Name == "ToString");
                if (!allowed)
                    throw new NotSupportedException("FormatRate calls " + method.Name);
            }
        }

        internal static bool IsNumberText(MethodInfo method)
        {
            return method != null
                && method.DeclaringType == typeof(double)
                && method.Name == "ToString"
                && method.GetParameters().Length == 1
                && method.GetParameters()[0].ParameterType == typeof(string);
        }

        internal static bool IsFormat(MethodInfo method)
        {
            return method != null
                && method.DeclaringType == typeof(Localizer)
                && method.Name == "Format"
                && method.GetParameters().Length == 2
                && method.GetParameters()[1].ParameterType == typeof(string[]);
        }

        internal static void CheckConsumeCharge(List<CodeInstruction> code)
        {
            int numberTexts = 0;
            int formatsWithArguments = 0;
            foreach (CodeInstruction instruction in code)
            {
                var method = instruction.operand as MethodInfo;
                if (IsNumberText(method))
                    numberTexts++;
                if (IsFormat(method))
                    formatsWithArguments++;
            }

            if (numberTexts != 1 || formatsWithArguments != 1)
                throw new NotSupportedException("ConsumeCharge cooling text changed");
        }

        static string ReadLanguage()
        {
            return Localizer.CurrentLanguage;
        }

        static void CheckLocale()
        {
            string current = CurrentLanguage();
            if (!ReferenceEquals(CultureInfo.CurrentCulture, culture) || current != language)
            {
                rates.Clear();
                numbers.Clear();
                formats.Clear();
                culture = CultureInfo.CurrentCulture;
                language = current;
            }
        }

        static bool BeforeRate(double __0, ref string __result, out bool __state)
        {
            CheckLocale();
            string text;
            if (rates.TryGetValue(BitConverter.DoubleToInt64Bits(__0), out text))
            {
                Hits++;
                __result = text;
                __state = false;
                return false;
            }

            Misses++;
            __state = true;
            return true;
        }

        static void AfterRate(double __0, string __result, bool __state)
        {
            if (!__state)
                return;
            if (rates.Count > 4096)
                rates.Clear();
            rates[BitConverter.DoubleToInt64Bits(__0)] = __result;
        }

        // AI-generated comment: Replaces "call double.ToString(string)" on an address; same argument order.
        public static string NumberText(ref double value, string format)
        {
            if (format != "F2")
                return value.ToString(format);
            CheckLocale();
            long key = BitConverter.DoubleToInt64Bits(value);
            string text;
            if (!numbers.TryGetValue(key, out text))
            {
                if (numbers.Count > 4096)
                    numbers.Clear();
                text = value.ToString(format);
                numbers[key] = text;
            }

            return text;
        }

        // AI-generated comment: Replaces Localizer.Format(key, args) for exactly one non-null argument.
        public static string Format(string key, string[] arguments)
        {
            if (key == null || arguments == null || arguments.Length != 1 || arguments[0] == null)
                return Localizer.Format(key, arguments);
            CheckLocale();
            Dictionary<string, string> byArgument;
            if (!formats.TryGetValue(key, out byArgument))
            {
                byArgument = new Dictionary<string, string>(StringComparer.Ordinal);
                formats[key] = byArgument;
            }

            string text;
            if (!byArgument.TryGetValue(arguments[0], out text))
            {
                if (byArgument.Count > 1024)
                    byArgument.Clear();
                text = Localizer.Format(key, arguments);
                byArgument[arguments[0]] = text;
            }

            return text;
        }

        public static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source)
        {
            var code = new List<CodeInstruction>(source);
            int replaced = 0;
            foreach (CodeInstruction instruction in code)
            {
                var method = instruction.operand as MethodInfo;
                if (IsNumberText(method))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(Bootstrap), "NumberText");
                    replaced++;
                }
                else if (IsFormat(method))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(Bootstrap), "Format");
                    replaced++;
                }
            }

            if (replaced != 2)
                throw new NotSupportedException("Expected two cooling text calls to replace, found " + replaced);
            return code;
        }
    }
}
