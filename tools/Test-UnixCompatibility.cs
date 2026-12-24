using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Koe.Distribution;
using Soe.Menu;
using UnityEngine;

internal static class UnixCompatibilitySmoke
{
    private static int checks;
    private static void Check(bool valid, string message)
    {
        if (!valid) throw new Exception(message);
        checks++;
    }

    public static int Main(string[] args)
    {
        string managed = args[0];
        AppDomain.CurrentDomain.AssemblyResolve += (sender, request) => {
            string path = Path.Combine(managed, new AssemblyName(request.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        return Run();
    }

    private static int Run()
    {
        var native = new[] {
            "SOE.KoeCandidate.Rendering.InstancedPointLights.dll",
            "SOE.KoeCandidate.Rendering.ShaderConstantUpdates.dll",
            "SOE.KoeCandidate.Rendering.ShadowDrawBatching.dll",
            "SOE.KoeCandidate.Stock.NativeTextureEncoder.dll",
            "KOE.Retooled.PointLights.dll",
            "KOE.Retooled.Shadow.dll"
        };
        foreach (var pair in new[] {
            Tuple.Create(RuntimePlatform.WindowsPlayer, RuntimeHost.Windows),
            Tuple.Create(RuntimePlatform.OSXPlayer, RuntimeHost.MacOS),
            Tuple.Create(RuntimePlatform.LinuxPlayer, RuntimeHost.Linux)
        })
        {
            var host = RuntimePlatformPolicy.Detect(pair.Item1);
            Check(host == pair.Item2, "Host classification");
            foreach (var dll in native)
                Check(RuntimePlatformPolicy.AllowsPlugin(host, "Plugins/" + dll) ==
                    (host == RuntimeHost.Windows), "Native routing " + dll);
            Check(RuntimePlatformPolicy.AllowsPlugin(host, "Plugins/KOE.UnixManagedLifetime.dll") ==
                (host != RuntimeHost.Windows), "Unix companion");
            foreach (var dll in new[] { "0_SoeSettings.dll", "SOE.FlightLifetime.dll", "KOE.Retooled.Cloud.dll",
                "KOE.EveMappedSdfUpload.dll", "KOE.ScattererMappedAtlasUpload.dll" })
                Check(RuntimePlatformPolicy.AllowsPlugin(host, "Plugins/" + dll), "Managed routing " + dll);
        }
        Check(RuntimePlatformPolicy.Detect(RuntimePlatform.OSXEditor) == RuntimeHost.Other, "Nonplayer host");
        string file = Path.GetTempFileName();
        try
        {
            var bytes = new byte[1024 * 1024 + 37];
            new System.Random(1125).NextBytes(bytes);
            File.WriteAllBytes(file, bytes);
            foreach (bool portable in new[] { false, true })
            {
                CloudDdsMappedStream mapping;
                using (var source = File.OpenRead(file)) mapping = new CloudDdsMappedStream(source, portable);
                using (mapping)
                {
                    Check(mapping.Length == bytes.Length, "View length");
                    var output = new byte[bytes.Length - 11];
                    mapping.Position = 11;
                    int available;
                    IntPtr pointer = mapping.Take(bytes.Length, out available);
                    Check(available == output.Length, "Clamped pointer range");
                    Marshal.Copy(pointer, output, 0, available);
                    Check(output.SequenceEqual(bytes.Skip(11)), "Mapped payload byte equality");
                    Check(mapping.Position == mapping.Length, "Position after Take");
                }
                using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                Check(true, "Mapping released");
            }
            File.WriteAllBytes(file, new byte[0]);
            Check(CloudDdsMappedStream.TryOpen(file) == null, "Empty mapping fallback");
        }
        finally { File.Delete(file); }
        Console.WriteLine("Passed " + checks + " routing and mapping checks.");
        return 0;
    }
}

