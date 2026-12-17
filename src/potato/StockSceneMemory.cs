using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using Koe.Potato;
using Soe.Menu;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed unsafe class StockSceneMemory : MonoBehaviour
{
    private const string Owner = "koe.potato.scene-maps";
    private static readonly Guid Stock = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");
    private static readonly FieldInfo Data = AccessTools.DeclaredField(typeof(MapSO), "_data");
    private static readonly Dictionary<string, SceneMapRange> Ranges = new Dictionary<string, SceneMapRange>(StringComparer.Ordinal);
    private static MemoryMappedFile file;
    private static StockTerrainLz4Archive terrainArchive;
    private static int epoch;
    [ThreadStatic] private static string recentName;
    [ThreadStatic] private static SceneMapRange recentRange;
    private CountRedirects count, countSwirl, countAtlas;
    private ReleaseCachePages releaseCachePages;
    private StockFontDemand fontDemand;
    private StockVisiblePlanetMips visiblePlanetMips;
    private StockFacilityArtDemand facilityArt;
    private bool bootFacilityArt;

    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool EnableOverlay(string original, string transformed, string swirlAlias, string swirlFile);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool EnableAtlasOverlay(string original, string projected);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CountRedirects();
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate ulong ReleaseCachePages(uint limitMiB);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibrary(string name);
    [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr name, string symbol);

    private void Awake()
    {
        if (!StartupOptions.PotatoModeEnabled || Application.platform != RuntimePlatform.WindowsPlayer)
        {
            Destroy(this);
            return;
        }

        var harmony = new Harmony(Owner);
        string bootFontSignatures = null;
        try
        {
            if (typeof(MapSO).Assembly.ManifestModule.ModuleVersionId != Stock ||
                Data == null || Data.FieldType != typeof(byte[]))
                throw new NotSupportedException("MapSO assembly is different");

            string runtime = Path.GetDirectoryName(Path.GetDirectoryName(typeof(StockSceneMemory).Assembly.Location));
            string assets = Path.Combine(runtime, "PluginData", "Potato");
            string game = KSPUtil.ApplicationRootPath;
            string data = Path.GetFullPath(Application.dataPath);
            string cache = Path.Combine(game, "KOE-cache", "potato");
            string source = Path.Combine(data, "sharedassets9.assets");
            string projected = Path.Combine(cache, StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024
                ? "stock-1125-epic-sharedassets9.assets" : "stock-1125-mixed-bc1-sharedassets9.assets");
            string swirlFile = Path.Combine(cache, "half-bc1-" + JoolSwirlProjection.Name);
            var ranges = SceneMapProjection.ReadRanges(Path.Combine(assets, "stock-1125-map-ranges.tsv"));
            var mixedCatalog = new StockMixedTextureCatalog(Path.Combine(assets, "stock-1125-mixed-mips.tsv"));
            SceneMapProjection.Prepare(source, projected, ranges, mixedCatalog.SceneEdits(source));
            JoolSwirlProjection.Prepare(source + ".resS", swirlFile);
            foreach (var range in ranges) Ranges.Add(range.Name, range);

            // Keep the file open. Read-only windows are created separately for maps in use.
            file = MemoryMappedFile.CreateFromFile(source, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            string terrainArchivePath = Environment.GetEnvironmentVariable("KOE_POTATO_TERRAIN_LZ4");
            if (StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024 && !string.IsNullOrEmpty(terrainArchivePath))
            {
                try
                {
                    terrainArchive = new StockTerrainLz4Archive(terrainArchivePath, ranges);
                    Debug.Log("[KOE Potato Mode] Terrain LZ4 maps=" + terrainArchive.MapCount);
                }
                catch (Exception error)
                {
                    Debug.LogWarning("[KOE Potato Mode] Terrain LZ4 unavailable: " + error.GetBaseException().Message);
                }
            }
            foreach (string getter in new[] {
                "GreyByte", "GreyFloat", "PixelByte", "GetPixelByte", "GetPixelFloat",
                "GetPixelColor", "GetPixelColor32", "GetPixelHeightAlpha"
            })
            {
                var method = AccessTools.DeclaredMethod(typeof(MapSO), getter, new[] { typeof(int), typeof(int) });
                if (method == null) throw new MissingMethodException("MapSO." + getter);
                harmony.Patch(method, transpiler: new HarmonyMethod(typeof(StockSceneMemory), nameof(Rewrite)));
            }
            var sizeGetter = AccessTools.PropertyGetter(typeof(MapSO), "Size");
            harmony.Patch(sizeGetter, prefix: new HarmonyMethod(typeof(StockSceneMemory), nameof(Size)));
            foreach (string compiler in new[] { "CompileGreyscale", "CompileHeightAlpha", "CompileRGB", "CompileRGBA" })
                PatchCompiler(harmony, compiler, Type.EmptyTypes);
            PatchCompiler(harmony, "CompileToTexture", new[] { typeof(byte) });
            var writer = AccessTools.DeclaredMethod(typeof(MapSO), "SetPixel", new[] { typeof(int), typeof(int), typeof(byte) });
            harmony.Patch(writer, prefix: new HarmonyMethod(typeof(StockSceneMemory), nameof(BeforeWrite)));
            var native = LoadLibrary(Path.Combine(assets, "KoeStockAssetRedirect.dll"));
            if (native == IntPtr.Zero) throw new InvalidOperationException("Asset redirect library was not loaded");
            var install = Bind<EnableOverlay>(native, "KoeEnableSceneOverlay");
            count = Bind<CountRedirects>(native, "KoeMapOverlayRedirectCount");
            countSwirl = Bind<CountRedirects>(native, "KoeSwirlRedirectCount");
            if (!install(source, projected, Path.Combine(data, JoolSwirlProjection.Name), swirlFile))
                throw new InvalidOperationException("Unity file redirect unavailable");
            InstallAtlasOverlay(native, data, cache, mixedCatalog);
            if (fontDemand != null)
                bootFontSignatures = Path.Combine(assets, "stock-1125-half-fonts.tsv");
            if (mixedCatalog != null)
            {
                var installVisual = Bind<EnableAtlasOverlay>(native, "KoeEnableVisualArchive");
                if (StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024)
                {
                    try { facilityArt = new StockFacilityArtDemand(data, cache, installVisual.Invoke, bootFacilityArt); }
                    catch (Exception error)
                    {
                        Debug.LogWarning("[KOE Potato Mode] Stock facility art retained: " + error.GetBaseException().Message);
                    }
                }
                int visualArchives = 0;
                foreach (string leaf in mixedCatalog.Names)
                {
                    if (leaf == "sharedassets0.assets" || leaf == "sharedassets9.assets") continue;
                    try
                    {
                        string archive = Path.Combine(data, leaf);
                        if (installVisual(archive, mixedCatalog.Prepare(archive, archive, cache))) ++visualArchives;
                    }
                    catch (Exception error)
                    {
                        Debug.LogWarning("[KOE Potato Mode] Retained " + leaf + ": " + error.GetBaseException().Message);
                    }
                }
                mixedCatalog.ProtectProjectedTextures(harmony);
                var visibleMips = Path.Combine(assets, "stock-1125-visible-planet-mips.tsv");
                if (new FileInfo(visibleMips).Length > 0 &&
                    SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Direct3D11)
                {
                    var createPlanetMip = Bind<StockVisiblePlanetMips.CreateTexture>(native, "KoeCreateStockPlanetMipTexture");
                    visiblePlanetMips = new StockVisiblePlanetMips(visibleMips, data, createPlanetMip);
                    StartCoroutine(visiblePlanetMips.Refresh());
                }
                Debug.Log("[KOE Potato Mode] Mixed texture mip policy registered: " + visualArchives + " additional archives");
            }
            IntPtr cacheRelease = GetProcAddress(native, "KoeReleaseWarmShaderCachePages");
            if (cacheRelease != IntPtr.Zero)
                releaseCachePages = (ReleaseCachePages)Marshal.GetDelegateForFunctionPointer(cacheRelease, typeof(ReleaseCachePages));
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(Owner);
            file?.Dispose();
            Ranges.Clear();
            Debug.LogWarning("[KOE Potato Mode] Stock scene mapping unavailable: " + error.GetBaseException().Message);
            Destroy(this);
            return;
        }
        Debug.Log("[KOE Potato Mode] Registered stock map ranges=" + Ranges.Count);
        int workers = StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024 ? 1 : 2;
        if (JobsUtility.JobWorkerCount > workers) JobsUtility.JobWorkerCount = workers;
        DontDestroyOnLoad(gameObject);
        GameEvents.onLevelWasLoadedGUIReady.Add(SceneReady);
        if (bootFontSignatures != null)
        {
            try { fontDemand.RetireBootFallbacks(bootFontSignatures); }
            catch (Exception error)
            {
                Debug.LogWarning("[KOE Potato Mode] Boot font residency unavailable: " + error.GetBaseException().Message);
            }
        }
        if (fontDemand != null) StartCoroutine(fontDemand.RetireUnused());
        if (facilityArt != null) StartCoroutine(facilityArt.RetireUnused());
        StartCoroutine(ReportRedirects());
        StartCoroutine(RetireUnusedMaps());
        if (StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024 && releaseCachePages != null)
            StartCoroutine(RetireBootShaderCache(releaseCachePages));
    }

    private void InstallAtlasOverlay(IntPtr native, string data, string cache, StockMixedTextureCatalog mixedCatalog)
    {
        string original = Path.Combine(data, "sharedassets0.assets");
        StockFontDemand demand = null;
        try
        {
            var install = Bind<EnableAtlasOverlay>(native, "KoeEnableAtlasOverlay");
            var reads = Bind<CountRedirects>(native, "KoeAtlasOverlayRedirectCount");
            try
            {
                if (!SystemInfo.SupportsTextureFormat(TextureFormat.Alpha8))
                    throw new NotSupportedException("Alpha8 uploads are unavailable");
                bool epic = StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024;
                string projected = Path.Combine(cache, "stock-1125-dormant-font-atlases.assets");
                string bank = Path.Combine(cache, "stock-1125-compact-atlases.a8");
                if (epic && StockDormantAtlasArchive.HasPreparedInput(original, bank, out bootFacilityArt))
                {
                    fontDemand = new StockFontDemand(bank);
                    Debug.Log("[KOE Potato Mode] Prepared startup font bank ready");
                    return;
                }
                StockDormantAtlasArchive.Prepare(original, projected, bank);
                projected = mixedCatalog.Prepare(original, projected, cache);
                demand = new StockFontDemand(bank);
                if (!install(original, projected)) throw new InvalidOperationException("Unity font archive redirect unavailable");
                fontDemand = demand;
                countAtlas = reads;
                Debug.Log("[KOE Potato Mode] Verified stock atlas bank ready");
                return;
            }
            catch (Exception error)
            {
                demand?.Dispose();
                Debug.LogWarning("[KOE Potato Mode] On-demand atlas startup unavailable: " + error.GetBaseException().Message);
            }

            string compact = Path.Combine(cache, "stock-1125-inline-font-atlases.assets");
            StockAtlasProjection.Prepare(original, compact);
            if (!install(original, compact)) throw new InvalidOperationException("Unity font archive redirect unavailable");
            countAtlas = reads;
        }
        catch (Exception error)
        {
            Debug.LogWarning("[KOE Potato Mode] Font archive projection unavailable: " + error.GetBaseException().Message);
        }
    }

    private static T Bind<T>(IntPtr native, string entry)
    {
        IntPtr address = GetProcAddress(native, entry);
        if (address == IntPtr.Zero) throw new MissingMethodException(entry);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
    }


    private IEnumerator ReportRedirects()
    {
        while (HighLogic.LoadedScene != GameScenes.MAINMENU)
            yield return null;
        Debug.Log("[KOE Potato Mode] Unity redirected stock scene opens=" + count() + "; Jool texture opens=" + countSwirl());
        if (countAtlas != null) Debug.Log("[KOE Potato Mode] Compact font archive opens=" + countAtlas());
    }

    private void SceneReady(GameScenes scene)
    {
        if (countAtlas != null && scene == GameScenes.SPACECENTER)
            Debug.Log("[KOE Potato Mode] Compact font archive opens at space center=" + countAtlas());
        if (scene == GameScenes.SPACECENTER || scene == GameScenes.TRACKSTATION || scene == GameScenes.MAINMENU)
            StartCoroutine(RetireEffects(scene));
        if (scene == GameScenes.MAINMENU && releaseCachePages != null)
        {
            StartCoroutine(RetireShaderCachePages(releaseCachePages));
            releaseCachePages = null;
        }
    }

    private static IEnumerator RetireShaderCachePages(ReleaseCachePages release)
    {
        var retirement = Task.Run(() =>
        {
            ulong total = 0;
            const uint chunkMiB = 64;
            const uint totalMiB = 384;
            for (int pass = 0; pass < totalMiB / chunkMiB; ++pass)
            {
                ulong released = release(chunkMiB);
                total += released;
                if (released < chunkMiB * 1048576UL) break;
            }
            return total;
        });
        while (!retirement.IsCompleted) yield return null;
        if (retirement.IsFaulted)
            Debug.LogWarning("[KOE Potato Mode] Driver cache eviction unavailable: " + retirement.Exception.GetBaseException().Message);
        else if (retirement.Result != 0)
            Debug.Log("[KOE Potato Mode] Unlocked mapped shader cache bytes=" + retirement.Result);
    }

    private static IEnumerator RetireBootShaderCache(ReleaseCachePages release)
    {
        const uint batchMiB = 64;
        const ulong batchBytes = batchMiB * 1048576UL;
        ulong total = 0;
        var interval = new WaitForSecondsRealtime(0.08f);
        for (int pass = 0; pass < 8 && HighLogic.LoadedScene == GameScenes.LOADING; ++pass)
        {
            var retirement = Task.Run(() => release(batchMiB));
            while (!retirement.IsCompleted) yield return null;
            if (retirement.IsFaulted)
            {
                Debug.LogWarning("[KOE Potato Mode] Early shader cache eviction unavailable: " +
                                 retirement.Exception.GetBaseException().Message);
                break;
            }
            total += retirement.Result;
            if (retirement.Result < batchBytes) break;
            yield return interval;
        }
        Debug.Log("[KOE Potato Mode] Unlocked boot shader cache bytes=" + total);
    }

    private static IEnumerator RetireEffects(GameScenes scene)
    {
        // Let the previous scene's transient sources finish before touching their clips.
        yield return new WaitForSecondsRealtime(2);
        if (HighLogic.LoadedScene != scene) yield break;
        var owned = new HashSet<AudioClip>();
        foreach (var source in Resources.FindObjectsOfTypeAll<AudioSource>())
            if (source != null && source.isPlaying && source.clip != null)
                owned.Add(source.clip);
        int released = 0;
        foreach (var clip in Resources.FindObjectsOfTypeAll<AudioClip>())
        {
            if (clip == null || clip.preloadAudioData || clip.loadState != AudioDataLoadState.Loaded ||
                clip.loadType != AudioClipLoadType.CompressedInMemory ||
                !StockEffectAudio.PreloadFlag.ContainsKey(clip.name) || owned.Contains(clip))
                continue;
            if (clip.UnloadAudioData()) ++released;
        }
        if (released != 0)
            Debug.Log("[KOE Potato Mode] Stock effect audio released=" + released);
    }

    private void OnDestroy()
    {
        GameEvents.onLevelWasLoadedGUIReady.Remove(SceneReady);
        fontDemand?.Dispose();
        visiblePlanetMips?.Dispose();
        facilityArt?.Dispose();
    }

    private void OnApplicationQuit()
    {
        if (terrainArchive != null)
            Debug.Log("[KOE Potato Mode] Terrain LZ4 decoded blocks=" + terrainArchive.CacheMisses +
                      " bulk restores=" + terrainArchive.BulkRestores);
    }

    private IEnumerator RetireUnusedMaps()
    {
        var delay = new WaitForSecondsRealtime(2);
        bool epic = StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024;
        int idleEpochs = epic ? 2 : 6;
        while (true)
        {
            yield return delay;
            int now = Interlocked.Increment(ref epoch);
            if (epic) StockPlanetResidency.RetainTerrainMaps(now);
            int detached = 0;
            foreach (var range in Ranges.Values)
            {
                if (range.TerrainEpoch == now || Volatile.Read(ref range.Window) == null ||
                    now - Volatile.Read(ref range.UsedInEpoch) < idleEpochs)
                    continue;
                lock (range)
                {
                    if (now - Volatile.Read(ref range.UsedInEpoch) >= idleEpochs)
                    {
                        Volatile.Write(ref range.Window, null);
                        ++detached;
                    }
                }
            }
            if (detached != 0)
                Debug.Log("[KOE Potato Mode] Terrain map windows retired=" + detached);
        }
    }

    internal static SceneMapRange[] GetTerrainMaps(PQS prefab)
    {
        if (Ranges.Count == 0) return Array.Empty<SceneMapRange>();
        var dependencies = new HashSet<SceneMapRange>();
        foreach (var modifier in prefab.GetComponentsInChildren<PQSMod>(true))
        {
            if (modifier == null) continue;
            for (var type = modifier.GetType(); type != null && type != typeof(PQSMod); type = type.BaseType)
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public |
                                                BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (typeof(MapSO).IsAssignableFrom(field.FieldType))
                    AddTerrainMap(field.GetValue(modifier) as MapSO, dependencies);
                else if (field.FieldType.IsArray && field.FieldType.GetArrayRank() == 1 &&
                         typeof(MapSO).IsAssignableFrom(field.FieldType.GetElementType()) &&
                         field.GetValue(modifier) is MapSO[] maps)
                    foreach (var map in maps) AddTerrainMap(map, dependencies);
            }
        }
        if (dependencies.Count == 0) return Array.Empty<SceneMapRange>();
        var result = new SceneMapRange[dependencies.Count];
        dependencies.CopyTo(result);
        return result;
    }

    private static void AddTerrainMap(MapSO map, HashSet<SceneMapRange> dependencies)
    {
        if (map != null && Find(map) is SceneMapRange range) dependencies.Add(range);
    }

    private static StockMapWindow WindowFor(SceneMapRange range)
    {
        int now = Volatile.Read(ref epoch);
        if (Volatile.Read(ref range.UsedInEpoch) != now)
            Volatile.Write(ref range.UsedInEpoch, now);
        var resident = Volatile.Read(ref range.Window);
        if (resident != null) return resident;
        lock (range)
        {
            if (range.Window == null)
                Volatile.Write(ref range.Window, new StockMapWindow(file, range.Offset, range.Length));
            return range.Window;
        }
    }

    private static void PatchCompiler(Harmony harmony, string name, Type[] parameters)
    {
        var method = AccessTools.DeclaredMethod(typeof(MapSO), name, parameters);
        harmony.Patch(method,
            prefix: new HarmonyMethod(typeof(StockSceneMemory), nameof(BeforeCompile)),
            finalizer: new HarmonyMethod(typeof(StockSceneMemory), nameof(AfterCompile)));
    }

    private static SceneMapRange Find(MapSO map)
    {
        string name = map.MapName;
        if (ReferenceEquals(name, recentName))
            return recentRange;
        SceneMapRange candidate;
        if (name == null || !Ranges.TryGetValue(name, out candidate) ||
            candidate.Width != map.Width || candidate.Height != map.Height || candidate.Channels != map.BitsPerPixel)
            return null;
        recentName = name;
        recentRange = candidate;
        return candidate;
    }

    public static bool Size(MapSO __instance, byte[] ____data, ref int __result)
    {
        if (____data == null || ____data.Length != 0) return true;
        var range = Find(__instance);
        if (range == null) return true;
        __result = range.Length;
        return false;
    }

    public static byte Read(byte[] data, int index, MapSO owner)
    {
        if (data != null && data.Length == 0)
        {
            var range = Find(owner);
            if (range != null)
            {
                if ((uint)index >= (uint)range.Length) throw new IndexOutOfRangeException();
                var window = WindowFor(range);
                byte value = window.Pointer[index];
                GC.KeepAlive(window);
                return value;
            }
        }
        return data[index];
    }

    public static byte ReadTerrainLz4(byte[] data, int index, MapSO owner)
    {
        if (data != null && data.Length == 0)
        {
            var range = Find(owner);
            if (range != null)
            {
                if ((uint)index >= (uint)range.Length) throw new IndexOutOfRangeException();
                if (range.ArchiveBlock >= 0) return terrainArchive.Read(range.ArchiveBlock, index);
                var window = WindowFor(range);
                byte value = window.Pointer[index];
                GC.KeepAlive(window);
                return value;
            }
        }
        return data[index];
    }

    public static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var code = new List<CodeInstruction>(instructions);
        int arrays = code.FindAll(op => op.LoadsField(Data)).Count;
        int reads = code.FindAll(op => op.opcode == OpCodes.Ldelem_U1).Count;
        if (reads == 0 || arrays != reads)
            throw new NotSupportedException("Map reader changed: " + __originalMethod.Name + " (owners="
                + string.Join(",", (IEnumerable<string>)Harmony.GetPatchInfo(__originalMethod)?.Owners ?? new string[0]) + ")");
        var read = AccessTools.DeclaredMethod(typeof(StockSceneMemory), terrainArchive == null ? nameof(Read) : nameof(ReadTerrainLz4));
        foreach (var instruction in code)
        {
            if (instruction.opcode != OpCodes.Ldelem_U1)
            {
                yield return instruction;
                continue;
            }
            var load = new CodeInstruction(OpCodes.Ldarg_0);
            load.labels.AddRange(instruction.labels);
            load.blocks.AddRange(instruction.blocks);
            yield return load;
            yield return new CodeInstruction(OpCodes.Call, read);
        }
    }

    private static byte[] Expand(MapSO map, ref byte[] backing)
    {
        if (backing == null || backing.Length != 0) return null;
        var range = Find(map);
        if (range == null) return null;
        var restored = new byte[range.Length];
        if (range.ArchiveBlock >= 0)
            terrainArchive.Copy(range.ArchiveBlock, restored);
        else
        {
            var window = WindowFor(range);
            Marshal.Copy((IntPtr)window.Pointer, restored, 0, range.Length);
            GC.KeepAlive(window);
        }
        byte[] previous = backing;
        backing = restored;
        return previous;
    }

    public static void BeforeWrite(MapSO __instance, ref byte[] ____data)
    {
        Expand(__instance, ref ____data);
    }

    public static void BeforeCompile(MapSO __instance, ref byte[] ____data, out byte[] __state)
    {
        __state = Expand(__instance, ref ____data);
    }

    public static void AfterCompile(ref byte[] ____data, byte[] __state)
    {
        if (__state != null) ____data = __state;
    }
}
