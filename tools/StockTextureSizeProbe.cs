using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

// Stand-only diagnostic. Native resource queries synchronize with the render thread.
[KSPAddon(KSPAddon.Startup.MainMenu, true)]
public sealed class StockTextureSizeProbe : MonoBehaviour
{
    private static Guid Texture2DInterface = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private readonly HashSet<string> completed = new HashSet<string>();
    private string file, bindingsFile, stage;
    private float stageSince;

    [StructLayout(LayoutKind.Sequential)]
    private struct Description
    {
        internal uint Width, Height, Mips, Slices, Format, Samples, Quality;
        internal uint Usage, BindFlags, CpuAccess, MiscFlags;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void Describe(IntPtr texture, out Description result);

    private void Awake()
    {
        string directory = Environment.GetEnvironmentVariable("KOE_MODPACK_BENCHMARK");
        if (string.IsNullOrEmpty(directory) || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
        {
            Destroy(this);
            return;
        }
        file = Path.Combine(directory, "LiveTextureSizes.csv");
        bindingsFile = Path.Combine(directory, "LiveTextureBindings.csv");
        File.WriteAllText(file, "stage,texture_id,name,kind,unity_width,unity_height,unity_mips,gpu_width,gpu_height,gpu_mips,gpu_slices,dxgi_format\n");
        File.WriteAllText(bindingsFile, "stage,texture_id,renderer,material,property,name\n");
        DontDestroyOnLoad(gameObject);
    }

    private void Update()
    {
        if (!HighLogic.LoadedSceneIsFlight && HighLogic.LoadedScene != GameScenes.MAINMENU &&
            HighLogic.LoadedScene != GameScenes.SPACECENTER && HighLogic.LoadedScene != GameScenes.EDITOR) return;
        string current = HighLogic.LoadedScene.ToString();
        if (HighLogic.LoadedSceneIsFlight && FlightGlobals.currentMainBody != null)
            current += "/" + FlightGlobals.currentMainBody.bodyName;
        if (current != stage)
        {
            stage = current;
            stageSince = Time.realtimeSinceStartup;
            return;
        }
        if (Time.realtimeSinceStartup - stageSince < 2 || !completed.Add(stage)) return;

        using (var output = File.AppendText(file))
            foreach (Texture texture in Resources.FindObjectsOfTypeAll<Texture>())
            {
                if (texture == null || texture.width <= 0 || texture.height <= 0) continue;
                var description = Read(texture.GetNativeTexturePtr());
                output.WriteLine($"{stage},{texture.GetInstanceID()},{Quote(texture.name)},{texture.GetType().Name},{texture.width},{texture.height}," +
                    $"{texture.mipmapCount},{description.Width},{description.Height},{description.Mips}," +
                    $"{description.Slices},{description.Format}");
            }
        using (var output = File.AppendText(bindingsFile))
        {
            var properties = new List<string>();
            WriteBindings(output, "Skybox", RenderSettings.skybox, properties);
            foreach (var renderer in FindObjectsOfType<Renderer>())
                if (renderer.enabled)
                    foreach (var material in renderer.sharedMaterials)
                        WriteBindings(output, renderer.name, material, properties);
        }
        File.AppendAllText(file + ".stages", stage + "\n");
    }

    private void WriteBindings(TextWriter output, string renderer, Material material, List<string> properties)
    {
        if (material == null) return;
        properties.Clear();
        material.GetTexturePropertyNames(properties);
        foreach (var property in properties)
        {
            Texture texture = material.GetTexture(property);
            if (texture != null)
                output.WriteLine($"{stage},{texture.GetInstanceID()},{Quote(renderer)},{Quote(material.name)}," +
                    $"{Quote(property)},{Quote(texture.name)}");
        }
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    private static Description Read(IntPtr pointer)
    {
        if (pointer == IntPtr.Zero || Marshal.QueryInterface(pointer, ref Texture2DInterface, out var texture) != 0)
            return default;
        try
        {
            IntPtr table = Marshal.ReadIntPtr(texture);
            var describe = (Describe)Marshal.GetDelegateForFunctionPointer(
                Marshal.ReadIntPtr(table, 10 * IntPtr.Size), typeof(Describe));
            describe(texture, out var result);
            return result;
        }
        finally { Marshal.Release(texture); }
    }
}
