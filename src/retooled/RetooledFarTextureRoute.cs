using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Koe.Retooled
{
    internal static class RetooledFarTextureRoute
    {
        private const string Root = "FerramAerospaceResearch/";
        private static string reported;
        internal static string UnavailableReason { get; private set; }

        internal static bool Check()
        {
            var database = GameDatabase.Instance;
            if (database == null) return Fail("The Retooled texture database is unavailable.");
            var textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in database.databaseTexture)
            {
                if (entry == null || entry.name == null || !entry.name.StartsWith(Root, StringComparison.OrdinalIgnoreCase)) continue;
                var texture = entry.texture;
                if (texture == null || texture.isReadable || !GraphicsFormatUtility.IsCompressedFormat(texture.graphicsFormat))
                    return Fail("A FAR texture has an uncompressed or readable backing in this installation.");
                Texture2D previous;
                if (textures.TryGetValue(entry.name, out previous) && !ReferenceEquals(previous, texture))
                    return Fail("The Retooled loader registered duplicate FAR textures.");
                textures[entry.name] = texture;
            }
            if (textures.Count == 0) return Fail("No FAR textures are registered in the Retooled database.");
            UnavailableReason = null;
            string message = textures.Count + " FAR textures use the built-in compressed, non-readable Retooled loader.";
            if (reported != message) Debug.Log("[KOE Retooled FAR Textures] " + message);
            reported = message;
            return true;
        }

        private static bool Fail(string reason)
        {
            UnavailableReason = reason;
            return false;
        }
    }
}
