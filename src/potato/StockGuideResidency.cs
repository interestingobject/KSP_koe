using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KSPAssets;
using KSPAssets.KSPedia;
using KSPAssets.Loaders;
using Soe.Menu;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockGuideResidency : MonoBehaviour
{
    private const string Owner = "koe.potato.stock-guide-residency";
    private const long RequestBudget = 16L << 20;
    private static readonly Guid ReviewedAssets = new Guid("a26f2ea6-6a0a-4bd9-9deb-1dffec173a72");
    private static StockGuideResidency instance;
    private readonly Dictionary<string, FileInfo> deferred = new Dictionary<string, FileInfo>(StringComparer.Ordinal);
    private readonly string gameData = Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath, "GameData"))
        + Path.DirectorySeparatorChar;
    private AccessTools.FieldRef<AssetLoader, int> autoLoadCount;
    private AccessTools.FieldRef<AssetLoader, List<FileInfo>> files;
    private Action<KSPediaSpawner, string> show;
    private Coroutine loading;
    private KSPediaSpawner queued;
    private string page;

    private void Awake()
    {
        if (StartupOptions.ActivePotatoProfile != PotatoProfile.V256R1024 ||
            typeof(AssetLoader).Module.ModuleVersionId != ReviewedAssets || instance != null)
        {
            Destroy(this);
            return;
        }
        var harmony = new Harmony(Owner);
        try
        {
            autoLoadCount = AccessTools.FieldRefAccess<AssetLoader, int>("amountAutoLoadBundles");
            files = AccessTools.FieldRefAccess<AssetLoader, List<FileInfo>>("allFilesList");
            Type iterator = typeof(AssetLoader).GetNestedTypes(BindingFlags.NonPublic)
                .Single(type => type.Name.StartsWith("<LoadDefinitionsAsync>", StringComparison.Ordinal));
            harmony.Patch(AccessTools.DeclaredMethod(iterator, "MoveNext"), transpiler: Hook(nameof(DeferGuideFiles)));
            var showGuide = AccessTools.DeclaredMethod(typeof(KSPediaSpawner), "ShowKSPedia", new[] { typeof(string) });
            show = (Action<KSPediaSpawner, string>)Delegate.CreateDelegate(typeof(Action<KSPediaSpawner, string>), showGuide);
            harmony.Patch(showGuide, prefix: Hook(nameof(LoadBeforeGuide)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(KSPediaSpawner), "HideKSPedia"),
                prefix: Hook(nameof(CancelIfPending)));
            DontDestroyOnLoad(this);
            instance = this;
            GameEvents.OnGameDatabaseLoaded.Add(LogDeferred);
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogWarning("[KOE Potato Mode] " + error.GetBaseException().Message);
            Destroy(this);
        }
    }

    private static HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(StockGuideResidency), method);

    public static IEnumerable<CodeInstruction> DeferGuideFiles(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var fileList = AccessTools.DeclaredField(typeof(AssetLoader), "allFilesList");
        var assignment = code.Single(item => item.opcode == OpCodes.Stfld && Equals(item.operand, fileList));
        var filter = new CodeInstruction(OpCodes.Call,
            AccessTools.DeclaredMethod(typeof(StockGuideResidency), nameof(DeferGuideFileList)));
        filter.labels.AddRange(assignment.labels);
        assignment.labels.Clear();
        code.Insert(code.IndexOf(assignment), filter);
        return code;
    }

    public static List<FileInfo> DeferGuideFileList(List<FileInfo> all)
    {
        if (instance == null || all == null) return all;
        return all.FindAll(file => !instance.DeferGuideFile(file));
    }

    private bool DeferGuideFile(FileInfo file)
    {
        if (file == null) return false;
        string guide = Path.Combine(gameData, "Squad", "KSPedia") + Path.DirectorySeparatorChar;
        if (!file.FullName.StartsWith(guide, StringComparison.OrdinalIgnoreCase) ||
            !file.Extension.Equals(".ksp", StringComparison.OrdinalIgnoreCase)) return false;
        string name = Path.GetFileNameWithoutExtension(file.Name);
        if (name != "kspedia" && !name.StartsWith("kspedia_", StringComparison.Ordinal)) return false;
        deferred[file.FullName] = file;
        return true;
    }

    private void LogDeferred()
    {
        GameEvents.OnGameDatabaseLoaded.Remove(LogDeferred);
        Debug.Log("[KOE Potato Mode] Deferred KSPedia bundles=" + deferred.Count);
    }

    private static bool LoadBeforeGuide(KSPediaSpawner __instance, string __0)
    {
        if (instance == null || instance.deferred.Count == 0) return true;
        instance.queued = __instance;
        instance.page = __0;
        if (instance.loading == null) instance.loading = instance.StartCoroutine(instance.OpenGuide());
        return false;
    }

    private static void CancelIfPending(KSPediaSpawner __instance)
    {
        if (instance != null && instance.queued == __instance) instance.queued = null;
    }

    private IEnumerator OpenGuide()
    {
        try
        {
            while (!AssetLoader.Ready) yield return null;
            yield return ReadGuide();
            if (queued != null && deferred.Count == 0) show(queued, page);
        }
        finally
        {
            loading = null;
            queued = null;
            page = null;
        }
    }

    private IEnumerator ReadGuide()
    {
        var pending = deferred.Values.ToArray();
        var definitions = new List<BundleDefinition>(pending.Length);
        var batch = new List<AssetBundleCreateRequest>(8);
        int first = 0;
        while (first < pending.Length)
        {
            batch.Clear();
            long bytes = 0;
            for (int index = first; index < pending.Length && batch.Count < 8; ++index)
            {
                long next = pending[index].Length;
                if (batch.Count > 0 && bytes + next > RequestBudget) break;
                bytes += next;
                batch.Add(AssetBundle.LoadFromFileAsync(pending[index].FullName));
            }
            foreach (var request in batch)
                if (!request.isDone) yield return request;
            for (int index = 0; index < batch.Count; ++index)
                ReadDefinition(batch[index].assetBundle, pending[first + index], definitions);
            first += batch.Count;
        }

        var bundles = AssetLoader.CoreAndAutoloadDefinitions;
        var byUrl = new Dictionary<string, BundleDefinition>(StringComparer.Ordinal);
        // Match the stock loader's first definition when two core files declare the same URL.
        foreach (var bundle in bundles.Concat(definitions))
            if (!byUrl.ContainsKey(bundle.urlName)) byUrl.Add(bundle.urlName, bundle);
        foreach (var definition in definitions)
        {
            foreach (string name in definition.dependencyNames)
                if (byUrl.TryGetValue(name, out var dependency)) definition.dependencyBundles.Add(dependency);
            definition.dependenciesFound = definition.dependencyBundles.Count == definition.dependencyNames.Count;
            foreach (var asset in definition.assets) asset.bundle = definition;
            AssetLoader.AssetDefinitions.AddRange(definition.assets);
        }
        var loader = AssetLoader.Instance;
        bundles.AddRange(definitions);
        autoLoadCount(loader) += definitions.Count;
        files(loader).AddRange(pending);
        deferred.Clear();
        Debug.Log("[KOE Potato Mode] Materialized KSPedia definitions=" + definitions.Count);
    }

    private void ReadDefinition(AssetBundle bundle, FileInfo file, List<BundleDefinition> definitions)
    {
        if (bundle == null)
        {
            Debug.LogWarning("[KOE Potato Mode] Cannot read KSPedia bundle " + file.Name);
            return;
        }
        try
        {
            var name = Array.Find(bundle.GetAllAssetNames(),
                asset => asset.EndsWith("_bundle.xml", StringComparison.Ordinal));
            var xml = name == null ? null : bundle.LoadAsset<TextAsset>(name);
            var definition = xml == null ? null : BundleDefinition.CreateFromText(xml.text);
            if (definition == null)
            {
                Debug.LogWarning("[KOE Potato Mode] Missing KSPedia definition " + file.Name);
                return;
            }
            definition.path = file.FullName;
            definition.name = Path.ChangeExtension(file.FullName.Substring(gameData.Length), null).Replace('\\', '/');
            definitions.Add(definition);
        }
        finally { bundle.Unload(true); }
    }
}
