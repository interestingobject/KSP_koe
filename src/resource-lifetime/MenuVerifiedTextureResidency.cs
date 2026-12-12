using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

[assembly: KSPAssembly("KOE.MenuVerifiedTextureResidency", 0, 17, 7)]

namespace Koe.ResourceLifetime
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class MenuVerifiedTextureResidency : MonoBehaviour
    {
        private static readonly Guid VerifiedLoader = new Guid("62bb7f54-2099-4f40-9a34-377c091e8538");
        private static readonly HashSet<string> VerifiedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MOARdV/Maps/Duna_biome_8192x4096_Vec",
            "MOARdV/Maps/Kerbin_biome_8192x4096_Vec",
            "MOARdV/Maps/Minmus_biome_8192x4096_Vec",
            "MOARdV/Maps/Mun_biome_8192x4096_Vec",
            "TundraSpaceCenter/Pads/TSC_05/TLC_05B_Mask",
            "TundraSpaceCenter/Pads/TSC_05/TLC_05_Mask",
            "TundraSpaceCenter/Pads/TSC_14/TLC_14_Mask",
            "TundraSpaceCenter/Pads/TSC_17/TLC_17_Mask",
            "TundraSpaceCenter/Pads/TSC_19/TLC_19_Mask",
            "TundraSpaceCenter/Pads/TSC_34/TLC_34_Mask",
            "TundraSpaceCenter/Pads/TSC_36/TLC_36_Mask",
            "TundraSpaceCenter/Pads/TSC_39/TLC_39_Mask",
            "TundraSpaceCenter/Pads/TSC_40/TLC_40_Mask",
            "TundraSpaceCenter/Pads/TSC_41/TLC_41_Mask",
            "TundraSpaceCenter/Pads/TSC_46/TLC_46_Mask"
        };

        private void Awake()
        {
            if (!StartupOptions.Enabled("community-textures")) return;
            var loader = AccessTools.TypeByName("KSPCommunityFixes.Performance.KSPCFFastLoader+RawAsset");
            if (loader == null || loader.Module.ModuleVersionId != VerifiedLoader) return;

            var harmony = new Harmony("koe.kspcf.menu-texture-residency");
            var postfix = new HarmonyMethod(typeof(MenuVerifiedTextureResidency), nameof(RecordDecode));
            var transpiler = new HarmonyMethod(typeof(MenuVerifiedTextureResidency), nameof(SelectUpload));
            foreach (string name in new[] { "LoadPNG", "LoadJPG" })
            {
                var method = AccessTools.DeclaredMethod(loader, name, Type.EmptyTypes);
                if (method != null && method.ReturnType == typeof(GameDatabase.TextureInfo))
                    harmony.Patch(method, postfix: postfix, transpiler: transpiler);
            }
            var cache = AccessTools.TypeByName("KSPCommunityFixes.Performance.KSPCFFastLoader+CachedTextureInfo");
            var createCached = cache == null ? null : AccessTools.DeclaredMethod(cache, "TryCreateTexture",
                new[] { typeof(byte[]), typeof(Texture2D).MakeByRefType() });
            var loadCached = AccessTools.DeclaredMethod(loader, "LoadPNGCached", Type.EmptyTypes);
            if (createCached != null && loadCached != null)
            {
                var self = typeof(MenuVerifiedTextureResidency);
                harmony.Patch(createCached, prefix: new HarmonyMethod(self, nameof(SelectCachedUpload)),
                    finalizer: new HarmonyMethod(self, nameof(RestoreCacheMetadata)));
                harmony.Patch(loadCached, postfix: postfix);
            }
        }

        private static IEnumerable<CodeInstruction> SelectUpload(IEnumerable<CodeInstruction> instructions,
            MethodBase __originalMethod)
        {
            var original = AccessTools.DeclaredMethod(typeof(ImageConversion), nameof(ImageConversion.LoadImage),
                new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });
            var field = AccessTools.DeclaredField(__originalMethod.DeclaringType, "file");
            var body = instructions.ToList();
            if (original == null || field?.FieldType != typeof(UrlDir.UrlFile)) return body;
            var decodeSites = body.Select((instruction, index) => new { instruction, index })
                .Where(entry => entry.instruction.Calls(original)).ToArray();
            if (decodeSites.Length != 2) return body;

            // The final branch does not feed cache encoding or normal-map conversion for the admitted paths.
            int indexOfDecode = decodeSites[1].index;
            var first = new CodeInstruction(OpCodes.Ldarg_0);
            first.labels.AddRange(body[indexOfDecode].labels);
            body[indexOfDecode].labels.Clear();
            body[indexOfDecode].operand = AccessTools.DeclaredMethod(typeof(MenuVerifiedTextureResidency), nameof(Decode));
            body.Insert(indexOfDecode, first);
            body.Insert(indexOfDecode + 1, new CodeInstruction(OpCodes.Ldfld, field));
            return body;
        }

        private static bool Decode(Texture2D texture, byte[] image, bool markNonReadable, UrlDir.UrlFile file)
        {
            return ImageConversion.LoadImage(texture, image, markNonReadable ||
                (file != null && VerifiedPaths.Contains(file.url)));
        }

        private static void SelectCachedUpload(string ___name, ref bool ___readable, out bool __state)
        {
            __state = ___readable && VerifiedPaths.Contains(___name);
            if (__state) ___readable = false;
        }

        private static Exception RestoreCacheMetadata(Exception __exception, ref bool ___readable, bool __state)
        {
            if (__state) ___readable = true;
            return __exception;
        }

        private static void RecordDecode(GameDatabase.TextureInfo __result)
        {
            if (__result?.file == null || __result.texture == null || !VerifiedPaths.Contains(__result.file.url)) return;
            __result.isReadable = __result.texture.isReadable;
            Debug.Log("[KOE Menu Texture Residency] path=" + __result.file.url + " readable=" + __result.isReadable +
                " size=" + __result.texture.width + "x" + __result.texture.height + " format=" + __result.texture.format);
        }
    }
}
