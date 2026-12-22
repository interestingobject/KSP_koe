#if KOE_RETOOLED
extern alias retooledTmp;
#endif
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Stopwatch = System.Diagnostics.Stopwatch;
#if !KOE_RETOOLED
using Soe.Menu;
#endif
#if KOE_RETOOLED
using TMP_FontAsset = retooledTmp::TMPro.TMP_FontAsset;
using AtlasPopulationMode = retooledTmp::TMPro.AtlasPopulationMode;
#else
using TMPro;
#endif
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

[KSPAddon(KSPAddon.Startup.MainMenu, true)]
public sealed class VerifiedFontAtlasMemory : MonoBehaviour
{
    private const string Log = "[KOE Fonts] ";
    // BCRYPT_SHA256_ALG_HANDLE from bcrypt.h, available on Windows 10 and later.
    private static readonly IntPtr Sha256Provider = new IntPtr(0x41);

    [DllImport("bcrypt.dll", ExactSpelling = true)]
    private static extern unsafe int BCryptHash(IntPtr provider, IntPtr secret, int secretLength,
        void* input, int inputLength, byte[] output, int outputLength);

    private IEnumerator Start()
    {
#if KOE_RETOOLED
        if (!Koe.Retooled.RetooledOptions.Enabled("loading") ||
            !Koe.Retooled.RetooledRuntime.IsSupported(Versioning.version_major, Versioning.version_minor,
                Application.unityVersion, AppDomain.CurrentDomain.GetAssemblies()) ||
            (Application.platform != RuntimePlatform.WindowsPlayer && Application.platform != RuntimePlatform.OSXPlayer &&
             Application.platform != RuntimePlatform.LinuxPlayer))
#else
        if (!StartupOptions.Enabled("loading") || Application.platform != RuntimePlatform.WindowsPlayer)
#endif
            yield break;
        string root = Path.GetDirectoryName(Path.GetDirectoryName(typeof(VerifiedFontAtlasMemory).Assembly.Location));
        string catalog = Path.Combine(root, "PluginData", "font-atlases.tsv");
        if (!File.Exists(catalog)) yield break;
        var reference = ReadCatalog(catalog);
        var textures = Resources.FindObjectsOfTypeAll<TMP_FontAsset>().Where(font => font != null &&
#if KOE_RETOOLED
            font.atlasPopulationMode == AtlasPopulationMode.Static && font.atlasTexture != null && font.material != null &&
            font.material.mainTexture == font.atlasTexture).Select(font => font.atlasTexture).Distinct().ToArray();
#else
            font.fontAssetType == TMP_FontAsset.FontAssetTypes.SDF && font.atlas != null && font.material != null &&
            font.material.mainTexture == font.atlas).Select(font => font.atlas).Distinct().ToArray();
#endif
        bool verify = Environment.GetEnvironmentVariable("KOE_VERIFY_STOCK_FONT") == "1";
        bool measure = verify || Environment.GetEnvironmentVariable("KOE_MEASURE_STOCK_FONT") == "1";
        long totalBytes = 0;
        foreach (var atlas in textures)
        {
            totalBytes += ReleaseKnownAtlas(atlas, reference, verify, measure);
            yield return null;
        }
        if (totalBytes > 0) Debug.Log(Log + "Released " + totalBytes + " bytes from verified stock font atlases.");
    }

    internal static Dictionary<string, string[]> ReadCatalog(string path)
    {
        var entries = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path))
        {
            var row = line.Split('\t');
            if (row.Length == 4) entries[row[0]] = row;
        }
        return entries;
    }

    internal static long ReleaseKnownAtlas(Texture2D atlas, Dictionary<string, string[]> entries, bool verify, bool measure)
    {
        string[] row;
        if (atlas == null || !atlas.isReadable || atlas.format != TextureFormat.Alpha8 || atlas.mipmapCount != 1 ||
            !entries.TryGetValue(atlas.name, out row) || row[1] != atlas.width.ToString() ||
            row[2] != atlas.height.ToString()) return 0;
        return ReleaseBacking(atlas, row[3], verify, measure);
    }

    private static unsafe long ReleaseBacking(Texture2D atlas, string signature, bool verify, bool measure)
    {
        try
        {
            var data = atlas.GetRawTextureData<byte>();
            long begin = Stopwatch.GetTimestamp();
            var digest = Hash(NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(data), data.Length);
            long hashed = Stopwatch.GetTimestamp();
            if (digest == null || !string.Equals(signature, BitConverter.ToString(digest).Replace("-", ""),
                StringComparison.OrdinalIgnoreCase)) return 0;
            byte[] before = null;
            if (verify)
            {
                before = ReadGpu(atlas);
                if (before == null) throw new InvalidOperationException("The atlas GPU bytes are unavailable.");
            }
            long original = Profiler.GetRuntimeMemorySizeLong(atlas);
            long applying = Stopwatch.GetTimestamp();
            atlas.Apply(false, true);
            long applied = Stopwatch.GetTimestamp();
            if (atlas.isReadable) throw new InvalidOperationException("The CPU backing remains readable.");
            if (verify)
            {
                var after = ReadGpu(atlas);
                if (after == null || !before.SequenceEqual(after))
                    throw new InvalidOperationException("The GPU atlas content differs.");
            }
            long released = original - Profiler.GetRuntimeMemorySizeLong(atlas);
            if (measure)
                Debug.Log(Log + atlas.name + " released " + released + " bytes. GPU parity checked=" + verify +
                    " hashMs=" + ElapsedMs(begin, hashed).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                    " applyMs=" + ElapsedMs(applying, applied).ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            return released;
        }
        catch (EntryPointNotFoundException) { return 0; }
        catch (Exception error) { Debug.LogWarning(Log + atlas.name + ": " + error); return 0; }
    }

    private static unsafe byte[] ReadGpu(Texture2D atlas)
    {
        if (!SystemInfo.supportsAsyncGPUReadback) return null;
        var read = AsyncGPUReadback.Request(atlas, 0, TextureFormat.RGBA32);
        read.WaitForCompletion();
        if (read.hasError) return null;
        var data = read.GetData<byte>();
        return Hash(NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(data), data.Length);
    }

    internal static unsafe byte[] Hash(void* input, int length)
    {
        if (Environment.OSVersion.Platform == PlatformID.Win32NT)
        {
            var output = new byte[32];
            try
            {
                if (BCryptHash(Sha256Provider, IntPtr.Zero, 0, input, length, output, output.Length) == 0)
                    return output;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }
        using (var stream = new UnmanagedMemoryStream((byte*)input, length))
        using (var sha = SHA256.Create())
            return sha.ComputeHash(stream);
    }

    private static double ElapsedMs(long start, long end)
    {
        return (end - start) * 1000d / Stopwatch.Frequency;
    }
}

#if !KOE_RETOOLED
[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class PotatoFontBacking : MonoBehaviour
{
    private static readonly HashSet<string> Fallbacks = new HashSet<string>(StringComparer.Ordinal)
    {
        "drfont_daraehand_Basic SDF Atlas", "851H-kktt01 SDF Atlas", "851H-kktt02 SDF Atlas",
        "NotoSansCJK-K01-Regular SDF Atlas", "NotoSansCJK-K02-Regular SDF Atlas",
        "NotoSansCJK02-Regular SDF Atlas", "NotoSansCJK03-Regular SDF Atlas",
        "NotoSansCJK04-Regular SDF Atlas"
    };

    private void Awake()
    {
        if (!StartupOptions.PotatoModeEnabled || !StartupOptions.Enabled("loading") ||
            Application.platform != RuntimePlatform.WindowsPlayer)
        {
            Destroy(this);
            return;
        }
        StartCoroutine(PrepareAtlases());
    }

    internal static void ReleaseStockAtlases(bool halfOnly = false)
    {
        using (var work = StockAtlases(halfOnly, stagger: false))
            while (work.MoveNext()) { }
    }

    private IEnumerator PrepareAtlases()
    {
        try
        {
            yield return null;
            using (var work = StockAtlases(halfOnly: false, stagger: true))
                while (Advance(work)) yield return work.Current;

            using (var work = PotatoStreamedFontAtlases.Compact())
                while (Advance(work)) yield return work.Current;
        }
        finally { Destroy(this); }
    }

    private static bool Advance(IEnumerator work)
    {
        try { return work.MoveNext(); }
        catch (Exception error)
        {
            Debug.LogWarning("[KOE Potato Mode] Early atlas release unavailable: " + error.Message);
            return false;
        }
    }

    internal static IEnumerator AtlasUploadBoundary()
    {
        // Unity retires the previous allocation after its queued texture upload runs.
        yield return new WaitForEndOfFrame();
        yield return null;
    }

    private static IEnumerator<object> StockAtlases(bool halfOnly, bool stagger)
    {
        string runtime = Path.GetDirectoryName(Path.GetDirectoryName(typeof(PotatoFontBacking).Assembly.Location));
        string catalog = Path.Combine(runtime, "PluginData", "font-atlases.tsv");
        var known = VerifiedFontAtlasMemory.ReadCatalog(catalog);
        bool mixed = StartupOptions.PotatoModeEnabled;
        string halfCatalog = Path.Combine(runtime, "PluginData", "Potato", "stock-1125-half-fonts.tsv");
        var half = mixed && File.Exists(halfCatalog) ? VerifiedFontAtlasMemory.ReadCatalog(halfCatalog) : known;

        long released = 0;
        long reduced = 0;
        byte[] scratch = null;
        foreach (var atlas in Resources.FindObjectsOfTypeAll<Texture2D>())
        {
            long saved = ReduceVerifiedFallback(atlas, half, mixed, ref scratch);
            reduced += saved;
            if (saved != 0 && stagger)
                yield return AtlasUploadBoundary();
            else if (saved == 0 && !halfOnly)
                released += VerifiedFontAtlasMemory.ReleaseKnownAtlas(atlas, known, false, false);
        }
        Debug.Log("[KOE Potato Mode] Early font CPU bytes released=" + released);
        Debug.Log("[KOE Potato Mode] Verified atlas pixel bytes reduced=" + reduced);
    }

    private static unsafe long ReduceVerifiedFallback(Texture2D atlas, Dictionary<string, string[]> known, bool mixed,
                                                      ref byte[] scratch)
    {
        if (atlas == null || !atlas.isReadable || atlas.format != TextureFormat.Alpha8 ||
            atlas.mipmapCount != 1 || atlas.width < 2 || atlas.height < 2 ||
            (!mixed && (!Fallbacks.Contains(atlas.name) || atlas.width != atlas.height ||
                        atlas.width != 4096 && atlas.width != 2048)) ||
            !known.TryGetValue(atlas.name, out var reference) ||
            reference[1] != atlas.width.ToString() || reference[2] != atlas.height.ToString())
            return 0;

        int width = atlas.width, height = atlas.height;
        int halfWidth = width / 2, halfHeight = height / 2;
        var source = atlas.GetRawTextureData<byte>();
        if (source.Length != width * height) return 0;
        var signature = VerifiedFontAtlasMemory.Hash(NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(source), source.Length);
        if (signature == null || !string.Equals(reference[3], BitConverter.ToString(signature).Replace("-", ""),
            StringComparison.OrdinalIgnoreCase))
            return 0;

        int pixels = halfWidth * halfHeight;
        if (scratch == null || scratch.Length < pixels) scratch = new byte[pixels];
        for (int y = 0; y < halfHeight; ++y)
        for (int x = 0; x < halfWidth; ++x)
        {
            int offset = (y * width + x) * 2;
            scratch[y * halfWidth + x] = (byte)((source[offset] + source[offset + 1] +
                source[offset + width] + source[offset + width + 1] + 2) / 4);
        }

        if (!atlas.Resize(halfWidth, halfHeight, TextureFormat.Alpha8, false)) return 0;
        var target = atlas.GetRawTextureData<byte>();
        for (int i = 0; i < pixels; ++i) target[i] = scratch[i];
        atlas.Apply(false, true);
        return width * height - pixels;
    }
}

[KSPAddon(KSPAddon.Startup.MainMenu, true)]
public sealed class PotatoHalfMenuFonts : MonoBehaviour
{
    private void Start()
    {
        if (StartupOptions.PotatoModeEnabled &&
            Application.platform == RuntimePlatform.WindowsPlayer)
            PotatoFontBacking.ReleaseStockAtlases(true);
        Destroy(this);
    }
}
#endif
