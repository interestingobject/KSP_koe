using System;
using System.IO;

internal static class PotatoMemoryProfile
{
    internal const string Key = "potato-mode";
    internal const string First = "V512R2048";
    internal const string Second = "V256R1024";

    private static readonly string Profile = Read();
    internal static bool Enabled => Profile == First || IsEpic;
    internal static bool IsEpic => Profile == Second;
    internal static bool KeepsSelectedPartDetail => Enabled;
    internal static long RamBytes => (Profile == Second ? 1024L : 2048L) * 1024 * 1024;
    internal static int LoadingWorkers => Profile == Second ? 1 : 2;
    internal const int MaxTextureSide = 512;
    internal static double TextureScale(int width, int height)
    {
        return Math.Min(1.0, (double)MaxTextureSide / Math.Max(width, height));
    }

    private static string Read()
    {
        string runtime = Path.GetDirectoryName(Path.GetDirectoryName(typeof(PotatoMemoryProfile).Assembly.Location));
        if (runtime == null) return "";
        try
        {
            string value = "";
            foreach (string line in File.ReadLines(Path.Combine(runtime, "PluginData", "options.cfg")))
            {
                int delimiter = line.IndexOf('=');
                if (delimiter > 0 && line.Substring(0, delimiter).Trim() == Key)
                    value = line.Substring(delimiter + 1).Trim();
            }
            return value;
        }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }
}
