using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

namespace Koe.Retooled
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class RetooledAtomicSaveRetry : MonoBehaviour
    {
        private const string Owner = "koe.retooled.atomic-save-retry";
        private const string SaveContract = "1D1E3E127D89DE625B8F7B2BEC17FC96AD4A8936D345C30D3A81721107B880A6";

        private void Awake()
        {
            try
            {
                if (Application.platform != RuntimePlatform.WindowsPlayer ||
                    !RetooledRuntime.IsStableAssembly(typeof(ConfigNode).Assembly) ||
                    !RetooledOptions.Enabled("save-load")) return;

                var save = AccessTools.DeclaredMethod(typeof(ConfigNode), "Save", new[] { typeof(string), typeof(string) });
                if (!MethodContract.Matches(save, SaveContract) || Harmony.GetPatchInfo(save) != null)
                    return;
                var harmony = new Harmony(Owner);
                try
                {
                    harmony.Patch(save, transpiler: new HarmonyMethod(typeof(RetooledAtomicSaveRetry), "Rewrite"));
                    Debug.Log("[KOE Retooled Save] Bounded atomic replacement retry installed.");
                }
                catch
                {
                    harmony.UnpatchAll(Owner);
                    throw;
                }
            }
            catch (Exception error) { Debug.LogWarning("[KOE Retooled Save] " + error.GetBaseException().Message); }
            finally { Destroy(this); }
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
        {
            var original = AccessTools.DeclaredMethod(typeof(File), "Replace",
                new[] { typeof(string), typeof(string), typeof(string) });
            var retry = AccessTools.DeclaredMethod(typeof(AtomicSaveReplace), "Replace");
            var result = new List<CodeInstruction>();
            int replacements = 0;
            foreach (var instruction in instructions)
            {
                var copy = new CodeInstruction(instruction);
                if (copy.Calls(original))
                {
                    copy.opcode = OpCodes.Call;
                    copy.operand = retry;
                    replacements++;
                }
                result.Add(copy);
            }
            if (replacements != 1) throw new NotSupportedException("The stable save commit path changed.");
            return result;
        }
    }

    internal static class AtomicSaveReplace
    {
        // File.Replace remains the only commit operation. Retry a transient
        // Windows lock only while both original file names still exist.
        internal static void Replace(string source, string destination, string backup)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.Replace(source, destination, backup);
                    return;
                }
                catch (IOException error)
                {
                    int code = error.HResult & 0xffff;
                    if (attempt == 4 || backup != null ||
                        (code != 32 && code != 33 && code != 1175) ||
                        !File.Exists(source) || !File.Exists(destination)) throw;
                    Thread.Sleep(20 << attempt);
                }
            }
        }
    }
}
