using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockLegendaryMissionBanners : MonoBehaviour
{
    private const string Owner = "koe.legendary.mission-banners";
    private static readonly Dictionary<GameDatabase.TextureInfo, string> Pending =
        new Dictionary<GameDatabase.TextureInfo, string>();
    private static readonly PropertyInfo ResultProperty =
        AccessTools.DeclaredProperty(typeof(DatabaseLoader<GameDatabase.TextureInfo>), "obj");
    private static readonly PropertyInfo SuccessProperty =
        AccessTools.DeclaredProperty(typeof(DatabaseLoader<GameDatabase.TextureInfo>), "successful");
    private static string missionRoot;
    private Harmony harmony;

    private void Awake()
    {
        if (Environment.GetEnvironmentVariable("KOE_LEGENDARY_PREBOOT_SHADERS") != "1" ||
            typeof(GameDatabase).Module.ModuleVersionId != new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
        {
            Destroy(this);
            return;
        }

        missionRoot = Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "Squad", "Missions")) +
            Path.DirectorySeparatorChar;
        harmony = new Harmony(Owner);
        harmony.Patch(AccessTools.DeclaredMethod(typeof(DatabaseLoaderTexture_PNG), "Load"),
            prefix: Hook(nameof(DeferBanner)));
        foreach (var method in new[] { "GetTextureInfo", "GetTextureInfoIn" })
            harmony.Patch(AccessTools.DeclaredMethod(typeof(GameDatabase), method), postfix: Hook(nameof(UseBanner)));
        foreach (var method in new[] { "GetAllTexturesInFolder", "GetAllTexturesInFolderType" })
            harmony.Patch(AccessTools.DeclaredMethod(typeof(GameDatabase), method), postfix: Hook(nameof(UseFolder)));
        DontDestroyOnLoad(gameObject);
    }

    private static HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(StockLegendaryMissionBanners), method);

    private static bool DeferBanner(DatabaseLoaderTexture_PNG __instance, UrlDir.UrlFile __0, FileInfo __1,
                                    ref IEnumerator __result)
    {
        string path = __1.FullName;
        if (!path.StartsWith(missionRoot, StringComparison.OrdinalIgnoreCase)) return true;
        const string bannerFolder = "\\Banners\\";
        if (path.IndexOf(bannerFolder, missionRoot.Length - 1, StringComparison.OrdinalIgnoreCase) < 0 ||
            !HasStockBannerShape(path))
            return true;

        __result = PublishPlaceholder(__instance, __0, path);
        return false;
    }

    private static bool HasStockBannerShape(string path)
    {
        using (var stream = File.OpenRead(path))
        using (var reader = new BinaryReader(stream))
        {
            // These stock banners are non-block-aligned 496 × 279 PNGs and are uploaded uncompressed.
            return stream.Length >= 33 && reader.ReadUInt64() == 0x0A1A0A0D474E5089UL &&
                reader.ReadUInt64() == 0x524448490D000000UL &&
                reader.ReadUInt32() == 0xF0010000U && reader.ReadUInt32() == 0x17010000U;
        }
    }

    private static IEnumerator PublishPlaceholder(DatabaseLoaderTexture_PNG loader, UrlDir.UrlFile file, string path)
    {
        var image = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        image.SetPixel(0, 0, Color.clear);
        image.Apply(false, false);
        var entry = new GameDatabase.TextureInfo(file, image, false, true, true);
        Pending.Add(entry, path);
        ResultProperty.SetValue(loader, entry, null);
        SuccessProperty.SetValue(loader, true, null);
        yield break;
    }

    private static void UseBanner(GameDatabase.TextureInfo __result)
    {
        if (__result == null || !Pending.TryGetValue(__result, out string path)) return;
        if (!ImageConversion.LoadImage(__result.texture, File.ReadAllBytes(path), false))
            throw new InvalidDataException("Could not restore a stock mission banner: " + path);
        Pending.Remove(__result);
    }

    private static void UseFolder(List<GameDatabase.TextureInfo> __result)
    {
        if (__result == null || Pending.Count == 0) return;
        foreach (var entry in __result) UseBanner(entry);
    }

    private void OnDestroy()
    {
        if (harmony == null) return;
        harmony.UnpatchAll(Owner);
        Pending.Clear();
    }
}
