using System;
using System.IO;

internal static class PotatoMemoryProfile
{
    internal const string Key = "potato-mode";
    internal const string First = "V512R2048";
    internal const long RamBytes = 2048L * 1024 * 1024;
    internal const int LoadingWorkers = 2;

    internal static readonly bool Enabled = Read();

    private static bool Read()
    {
        string runtime = Path.GetDirectoryName(Path.GetDirectoryName(typeof(PotatoMemoryProfile).Assembly.Location));
        if (runtime == null) return false;
        try
        {
            string value = "";
            foreach (string line in File.ReadLines(Path.Combine(runtime, "PluginData", "options.cfg")))
            {
                int delimiter = line.IndexOf('=');
                if (delimiter > 0 && line.Substring(0, delimiter).Trim() == Key)
                    value = line.Substring(delimiter + 1).Trim();
            }
            return value == First;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
