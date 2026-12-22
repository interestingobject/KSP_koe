var retail = Versioning.version_minor == 12;
var expected = retail ? "1.12.5" : "Retooled-1.13";
string runtimeRoot = System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "KOE-cache");
if (!retail)
{
    string stableIndex = System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "KerbalOverEngineering",
        "PluginData", "Runtimes", "Retooled-1.13-Stable", "files.tsv");
    if (System.IO.File.Exists(stableIndex))
    {
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            string digest = BitConverter.ToString(sha.ComputeHash(System.IO.File.ReadAllBytes(stableIndex))).Replace("-", "");
            string selected = System.IO.File.ReadAllText(System.IO.Path.Combine(runtimeRoot, "retooled", "active.txt")).Trim();
            if (string.Equals(selected, digest, StringComparison.OrdinalIgnoreCase)) expected = "Retooled-1.13-Stable";
        }
    }
}
string selectedPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(runtimeRoot, retail ? "stock" : "retooled"))
    + System.IO.Path.DirectorySeparatorChar;
string otherPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(runtimeRoot, retail ? "retooled" : "stock"))
    + System.IO.Path.DirectorySeparatorChar;
var registered = AssemblyLoader.loadedAssemblies.Where(entry => entry.assembly != null).ToArray();
var active = registered.Where(entry => entry.assembly.Location.StartsWith(selectedPath, StringComparison.OrdinalIgnoreCase)).ToArray();
if (registered.Any(entry => entry.assembly.Location.StartsWith(otherPath, StringComparison.OrdinalIgnoreCase)))
    throw new InvalidOperationException("The other KOE runtime was registered.");
string required = Versioning.version_minor == 12 ? "StockOverEngineering" : "KOE.Retooled";
if (!active.Any(entry => entry.assembly.GetName().Name == required))
    throw new InvalidOperationException("The selected core plugin was not registered: " + required);
if (AppDomain.CurrentDomain.GetAssemblies().Any(assembly => !assembly.IsDynamic &&
    assembly.Location.StartsWith(otherPath, StringComparison.OrdinalIgnoreCase)))
    throw new InvalidOperationException("The other KOE runtime was loaded.");
if (retail && !System.IO.File.Exists(System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "GameData",
    "KerbalOverEngineering", "PluginData", "RingTiles", "KOE.SharedTextureTiles.dll.bin")))
    throw new InvalidOperationException("The stock cloud and ring tile module was not published.");
if (retail)
{
    string pluginData = System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "KerbalOverEngineering", "PluginData");
    var cacheFiles = new[] { "SoeTextureCacheD3D11.dll", "stock-render-texture-catalog.tsv", "stock-worker-texture-catalog.tsv",
        "stock-unobserved-texture-catalog.tsv", "stock-mip-lineage.tsv", "texture-cache-blacklist.txt" };
    foreach (string file in cacheFiles)
        if (!System.IO.File.Exists(System.IO.Path.Combine(pluginData, file)))
            throw new InvalidOperationException("The stock texture cache file was not published: " + file);
}
return new { game = Versioning.GetVersionStringWithPrerelease(), unity = Application.unityVersion,
    lane = expected, plugins = active.Select(entry => entry.assembly.GetName().Name).OrderBy(name => name).ToArray() };
