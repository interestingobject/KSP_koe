using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSPAssets.Loaders;
using Soe.Menu;
using UnityEngine;
using UnityEngine.Networking;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockGuideFileLoading : MonoBehaviour
{
    private const string Owner = "koe.potato.stock-guide-files";
    private static readonly string GuideRoot = Path.GetFullPath(Path.Combine(
        KSPUtil.ApplicationRootPath, "GameData", "Squad", "KSPedia")) + Path.DirectorySeparatorChar;
    private static readonly ConditionalWeakTable<object, DirectLoad> Local =
        new ConditionalWeakTable<object, DirectLoad>();
    private static int direct;

    private sealed class DirectLoad
    {
        internal readonly string Path;
        internal AssetBundleCreateRequest Work;
        internal DirectLoad(string path) { Path = path; }
    }

    private void Awake()
    {
        if (!StartupOptions.PotatoModeEnabled || typeof(AssetLoader).Assembly.ManifestModule.ModuleVersionId !=
            new Guid("a26f2ea6-6a0a-4bd9-9deb-1dffec173a72"))
        {
            Destroy(this);
            return;
        }

        var harmony = new Harmony(Owner);
        try
        {
            Type iterator = typeof(AssetLoader).GetNestedTypes(BindingFlags.NonPublic)
                .Single(type => type.Name.StartsWith("<LoadDefinitionsAsync>", StringComparison.Ordinal));
            harmony.Patch(AccessTools.DeclaredMethod(iterator, "MoveNext"), transpiler: Hook(nameof(Rewrite)));
            harmony.Patch(AccessTools.DeclaredMethod(iterator, "System.IDisposable.Dispose"),
                postfix: Hook(nameof(DisposeIterator)));
            GameEvents.OnGameDatabaseLoaded.Add(Summarize);
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogWarning("[KOE Potato Mode] " + error.GetBaseException().Message);
        }
    }

    private void Summarize()
    {
        GameEvents.OnGameDatabaseLoaded.Remove(Summarize);
        Debug.Log("[KOE Potato Mode] Direct KSPedia bundle reads=" + direct);
        Destroy(this);
    }

    private static HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(StockGuideFileLoading), method);

    public static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source)
    {
        var requests = new Dictionary<MethodInfo, MethodInfo>
        {
            { AccessTools.DeclaredMethod(typeof(UnityWebRequestAssetBundle), "GetAssetBundle", new[] { typeof(string) }), LocalMethod(nameof(Create)) },
            { AccessTools.DeclaredMethod(typeof(UnityWebRequest), "SendWebRequest"), LocalMethod(nameof(Send)) },
            { AccessTools.PropertyGetter(typeof(UnityWebRequest), "isDone"), LocalMethod(nameof(Done)) },
            { AccessTools.DeclaredMethod(typeof(DownloadHandlerAssetBundle), "GetContent"), LocalMethod(nameof(Content)) }
        };
        var checks = new Dictionary<MethodInfo, MethodInfo>
        {
            { AccessTools.PropertyGetter(typeof(UnityWebRequest), "isNetworkError"), LocalMethod(nameof(NetworkError)) },
            { AccessTools.PropertyGetter(typeof(UnityWebRequest), "isHttpError"), LocalMethod(nameof(HttpError)) },
            { AccessTools.PropertyGetter(typeof(UnityWebRequest), "error"), LocalMethod(nameof(Error)) }
        };
        var code = new List<CodeInstruction>();
        int routed = 0, tested = 0;
        foreach (var instruction in source)
        {
            if (instruction.operand is MethodInfo method && requests.TryGetValue(method, out var route))
            {
                var iterator = new CodeInstruction(OpCodes.Ldarg_0);
                iterator.labels.AddRange(instruction.labels);
                iterator.blocks.AddRange(instruction.blocks);
                instruction.labels.Clear();
                instruction.blocks.Clear();
                code.Add(iterator);
                instruction.opcode = OpCodes.Call;
                instruction.operand = route;
                ++routed;
            }
            else if (instruction.operand is MethodInfo check && checks.TryGetValue(check, out var replacement))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = replacement;
                ++tested;
            }
            code.Add(instruction);
        }
        if (routed != 4 || tested != 4)
            throw new NotSupportedException("Stock bundle request boundary differs");
        return code;
    }

    private static MethodInfo LocalMethod(string name) =>
        AccessTools.DeclaredMethod(typeof(StockGuideFileLoading), name);

    public static UnityWebRequest Create(string address, object iterator)
    {
        const string prefix = "file://";
        if (address.StartsWith(prefix, StringComparison.Ordinal))
        {
            string path = Path.GetFullPath(address.Substring(prefix.Length));
            if (path.StartsWith(GuideRoot, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetExtension(path), ".ksp", StringComparison.OrdinalIgnoreCase))
            {
                Local.Add(iterator, new DirectLoad(path));
                return null;
            }
        }
        return UnityWebRequestAssetBundle.GetAssetBundle(address);
    }

    public static AsyncOperation Send(UnityWebRequest request, object iterator)
    {
        if (request != null) return request.SendWebRequest();
        var local = Local.GetValue(iterator, Missing);
        local.Work = AssetBundle.LoadFromFileAsync(local.Path);
        return local.Work;
    }

    public static bool Done(UnityWebRequest request, object iterator)
    {
        if (request != null) return request.isDone;
        var work = Local.GetValue(iterator, Missing).Work;
        return work == null || work.isDone;
    }

    public static AssetBundle Content(UnityWebRequest request, object iterator)
    {
        if (request != null) return DownloadHandlerAssetBundle.GetContent(request);
        var work = Local.GetValue(iterator, Missing).Work;
        Local.Remove(iterator);
        var bundle = work?.assetBundle;
        if (bundle != null) ++direct;
        return bundle;
    }

    public static bool NetworkError(UnityWebRequest request) => request != null && request.isNetworkError;
    public static bool HttpError(UnityWebRequest request) => request != null && request.isHttpError;
    public static string Error(UnityWebRequest request) => request?.error;
    private static DirectLoad Missing(object iterator) => throw new InvalidOperationException("Missing local bundle operation");

    public static void DisposeIterator(object __instance)
    {
        if (!Local.TryGetValue(__instance, out var state)) return;
        Local.Remove(__instance);
        if (state.Work == null) return;
        if (state.Work.isDone) Release(state.Work);
        else state.Work.completed += Release;
    }

    private static void Release(AsyncOperation operation)
    {
        var result = ((AssetBundleCreateRequest)operation).assetBundle;
        if (result != null) result.Unload(true);
    }
}
