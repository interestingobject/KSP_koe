using System;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

#if !KOE_RETOOLED
[assembly: KSPAssembly("KOE.EveCloudNormalMapResidency", 0, 17, 7)]
#endif

namespace Koe.ResourceLifetime
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class EveCloudNormalMapResidency : MonoBehaviour
    {
        private const string NormalMap = "/GameData/StockVolumetricClouds/Clouds/Textures/PluginData/Kerbin/base/normals.dds";
        private const string ScaledCloudMap = "/GameData/StockVolumetricClouds/Clouds/Textures/PluginData/Kerbin/base/scaled.dds";
        private static readonly Guid VerifiedConverter = new Guid("09573e75-db1d-499a-9698-fcac8ec8b31f");

        private void Awake()
        {
            if (!StartupOptions.Enabled("eve-mapped-dds")) return;
            var converter = AccessTools.TypeByName("Utils.TextureConverter");
            if (converter == null || converter.Module.ModuleVersionId != VerifiedConverter) return;

            var load = AccessTools.DeclaredMethod(converter, "DDSToTexture",
                new[] { typeof(GameDatabase.TextureInfo), typeof(bool), typeof(Vector2), typeof(string), typeof(bool) });
            if (load == null || load.ReturnType != typeof(void)) return;

            var patch = typeof(EveCloudNormalMapResidency);
            new Harmony("koe.eve.cloud-normal-map-residency").Patch(load,
                prefix: new HarmonyMethod(patch, nameof(SelectGpuOnly)),
                postfix: new HarmonyMethod(patch, nameof(VerifyUpload)));
        }

        private static void SelectGpuOnly(GameDatabase.TextureInfo __0, string __3, out bool __state)
        {
            __state = false;
            if (__3 != null || __0?.file == null || !__0.isReadable) return;

            string path = __0.file.fullPath.Replace('\\', '/');
            __state = path.EndsWith(NormalMap, StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(ScaledCloudMap, StringComparison.OrdinalIgnoreCase);
            if (__state) __0.isReadable = false;
        }

        private static void VerifyUpload(GameDatabase.TextureInfo __0, bool __state)
        {
            if (!__state) return;
            var texture = __0.texture;
            if (texture == null || texture.isReadable)
            {
                Debug.LogWarning("[KOE EVE Cloud Normals] Expected a GPU-only texture after upload.");
                return;
            }
            Debug.Log("[KOE EVE Cloud Normals] Uploaded " + __0.file.url + " " + texture.width + "x" + texture.height + " " +
                texture.format + " with " + texture.mipmapCount + " mips. CPU copy released.");
        }
    }
}
