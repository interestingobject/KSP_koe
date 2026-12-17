using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace DdsUploadFix
{
    internal static class PotatoLargePartTexture
    {
        internal static int Resized;
        internal static int Fallbacks;

        internal static void AfterLoad(DatabaseLoader<GameDatabase.TextureInfo> __instance, FileInfo __1,
                                       ref IEnumerator __result)
        {
            if (__result != null && __1 != null && PotatoStockArt.Contains(__1.FullName))
                __result = ResizeAfterImport(__instance, __1, __result);
        }

        private static IEnumerator ResizeAfterImport(DatabaseLoader<GameDatabase.TextureInfo> loader, FileInfo source,
                                                     IEnumerator import)
        {
            try
            {
                while (import.MoveNext())
                    yield return import.Current;
                if (loader.successful && loader.obj?.texture != null &&
                    !PotatoDetailedPartTextures.TryKeepDetail(loader.obj, source))
                    Resize(loader.obj);
            }
            finally
            {
                (import as IDisposable)?.Dispose();
            }
        }

        private static void Resize(GameDatabase.TextureInfo info)
        {
            Texture2D original = info.texture;
            int side = Math.Max(original.width, original.height);
            int limit = PotatoMemoryProfile.MaxTextureSide;
            if (side <= limit) return;

            var active = RenderTexture.active;
            RenderTexture reduced = null;
            Texture2D replacement = null;
            bool srgbWrite = GL.sRGBWrite;
            try
            {
                bool linear = !GraphicsFormatUtility.IsSRGBFormat(original.graphicsFormat);
                var readWrite = linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB;
                int width = Math.Max(1, (int)Math.Round(original.width * (double)limit / side));
                int height = Math.Max(1, (int)Math.Round(original.height * (double)limit / side));
                Texture source = original;
                GL.sRGBWrite = !linear && QualitySettings.activeColorSpace == ColorSpace.Linear;
                while (source.width > width || source.height > height)
                {
                    var next = RenderTexture.GetTemporary(Math.Max(width, source.width / 2),
                        Math.Max(height, source.height / 2), 0, RenderTextureFormat.ARGB32, readWrite);
                    next.filterMode = FilterMode.Bilinear;
                    RenderTexture previous = reduced;
                    reduced = next;
                    try { Graphics.Blit(source, next); }
                    finally { if (previous != null) RenderTexture.ReleaseTemporary(previous); }
                    source = next;
                }
                RenderTexture.active = reduced;
                replacement = new Texture2D(width, height, TextureFormat.RGBA32, false, linear)
                {
                    name = original.name,
                    filterMode = original.filterMode,
                    wrapModeU = original.wrapModeU,
                    wrapModeV = original.wrapModeV,
                    wrapModeW = original.wrapModeW,
                    anisoLevel = original.anisoLevel,
                    mipMapBias = original.mipMapBias
                };
                replacement.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                replacement.Compress(true);
                replacement.Apply(false, true);
                info.texture = replacement;
                replacement = null;
                UnityEngine.Object.Destroy(original);
                ++Resized;
            }
            catch (Exception error)
            {
                ++Fallbacks;
                Debug.LogWarning("[KOE Potato Mode] Large part texture retained: " + original.name +
                                 " (" + error.GetBaseException().Message + ")");
            }
            finally
            {
                GL.sRGBWrite = srgbWrite;
                RenderTexture.active = active;
                if (reduced != null) RenderTexture.ReleaseTemporary(reduced);
                if (replacement != null) UnityEngine.Object.Destroy(replacement);
            }
        }
    }
}
