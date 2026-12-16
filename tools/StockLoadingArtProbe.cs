using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

// Records the artwork bound to loading canvases on the isolated test stand.
[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockLoadingArtProbe : MonoBehaviour
{
    private readonly HashSet<string> recorded = new HashSet<string>();
    private string file;
    private float nextSample;

    private void Awake()
    {
        var folder = Environment.GetEnvironmentVariable("KOE_MODPACK_BENCHMARK");
        if (string.IsNullOrEmpty(folder))
        {
            Destroy(this);
            return;
        }
        file = Path.Combine(folder, "LoadingArtwork.csv");
        File.WriteAllText(file, "viewport_width,viewport_height,image,texture_width,texture_height,source_width,source_height,rect_width,rect_height,preserve_aspect\n");
        DontDestroyOnLoad(gameObject);
    }

    private void Update()
    {
        if (HighLogic.LoadedScene != GameScenes.LOADING && HighLogic.LoadedScene != GameScenes.LOADINGBUFFER)
            return;
        if (Time.realtimeSinceStartup < nextSample) return;
        nextSample = Time.realtimeSinceStartup + 1f;
        foreach (var image in FindObjectsOfType<Image>())
        {
            var sprite = image.overrideSprite;
            if (image.isActiveAndEnabled && sprite != null)
                Record(sprite.texture, sprite.rect.width, sprite.rect.height, image.rectTransform.rect, image.preserveAspect);
        }
        foreach (var image in FindObjectsOfType<RawImage>())
            if (image.isActiveAndEnabled && image.texture != null)
                Record(image.texture, image.texture.width * image.uvRect.width,
                    image.texture.height * image.uvRect.height, image.rectTransform.rect, false);
    }

    private void Record(Texture texture, float sourceWidth, float sourceHeight, Rect rect, bool preserveAspect)
    {
        if (sourceWidth < 640 || sourceHeight < 360) return;
        string name = "\"" + texture.name.Replace("\"", "\"\"") + "\"";
        string row = FormattableString.Invariant($"{Screen.width},{Screen.height},{name},{texture.width},{texture.height},{sourceWidth},{sourceHeight},{rect.width},{rect.height},{preserveAspect}");
        if (recorded.Add(row)) File.AppendAllText(file, row + "\n");
    }
}
