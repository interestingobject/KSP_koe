using System;
using System.IO;

internal static class PotatoStockArt
{
    private static readonly string Squad = Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath,
        "GameData", "Squad")) + Path.DirectorySeparatorChar;

    internal static bool Contains(string fullPath)
    {
        if (!fullPath.StartsWith(Squad, StringComparison.OrdinalIgnoreCase)) return false;
        string relative = fullPath.Substring(Squad.Length);
        string separator = Path.DirectorySeparatorChar.ToString();
        bool parts = relative.StartsWith("Parts" + separator, StringComparison.OrdinalIgnoreCase) ||
                     relative.StartsWith("zDeprecated" + separator, StringComparison.OrdinalIgnoreCase);
        if (PotatoMemoryProfile.KeepsSelectedPartDetail) return parts;
        return parts || relative.StartsWith("Spaces" + separator, StringComparison.OrdinalIgnoreCase) ||
               relative.StartsWith("Props" + separator, StringComparison.OrdinalIgnoreCase) ||
               relative.StartsWith("Interiors" + separator, StringComparison.OrdinalIgnoreCase) ||
               relative.StartsWith("FX" + separator, StringComparison.OrdinalIgnoreCase) ||
               relative.StartsWith("MenuProps" + separator, StringComparison.OrdinalIgnoreCase);
    }
}
