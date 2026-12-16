using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

internal static class PotatoStreamedFontAtlases
{
    private sealed class Record
    {
        internal readonly string Name, Hash;
        internal readonly int Height, Offset;
        internal Record(string name, int height, int offset, string hash)
        {
            Name = name + " SDF Atlas";
            Height = height;
            Offset = offset;
            Hash = hash;
        }
    }

    private static readonly Record[] AtlasRecords = {
        new Record("HappyZcool", 4096, 763401676, "E10BF1C9ECEC23DD5D8AB7333262556015D2AEEA1972041276C3EC7BC8F3A3DF"),
        new Record("NotoSansCJKtc-Regular", 4096, 780178892, "2AA30F14412BD9DEC39E914DA0F0B3750C1BBCCF00C7548D71A0D6ADD94CCB53"),
        new Record("NotoSansCJKjp-Regular", 2048, 801674700, "83A351CA4256A9E073DFF2AAD89A22C25D4107988047EFA86B6DC9FC2A66DAC8"),
        new Record("HappyZcool02", 2048, 810063308, "B7452422595DB6664393725E38C3D85E1ECC1F291943B1E5EFAB9D2BF5F543E4")
    };

    internal static IEnumerator<object> Compact()
    {
        var fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
        var materials = Resources.FindObjectsOfTypeAll<Material>();
        var sprites = Resources.FindObjectsOfTypeAll<Sprite>();
        var persistent = typeof(Object).GetMethod("IsPersistent", BindingFlags.Static | BindingFlags.NonPublic);
        if (persistent == null) throw new MissingMethodException("Unity texture provenance check");
        var properties = new List<int>();
        long saved = 0;
        using (var file = File.OpenRead(Path.Combine(Application.dataPath, "sharedassets0.assets.resS")))
        {
            if (file.Length != 819211580) throw new InvalidDataException("Unreviewed stock stream");
            foreach (var record in AtlasRecords)
            {
                var matching = fonts.Where(font => font != null && font.atlas != null &&
                    font.atlas.name == record.Name).ToArray();
                var textures = matching.Select(font => font.atlas).Distinct().ToArray();
                if (textures.Length != 1) continue;
                var original = textures[0];
                if (original.isReadable || original.format != TextureFormat.Alpha8 || original.mipmapCount != 1 ||
                    original.width != 4096 || original.height != record.Height || !(bool)persistent.Invoke(null, new object[] { original }) ||
                    sprites.Any(sprite => sprite != null && sprite.texture == original))
                    continue;

                var slots = new List<KeyValuePair<Material, int>>();
                foreach (var material in materials)
                {
                    if (material == null || material.shader == null) continue;
                    material.GetTexturePropertyNameIDs(properties);
                    foreach (int property in properties)
                        if (material.GetTexture(property) == original)
                            slots.Add(new KeyValuePair<Material, int>(material, property));
                }
                if (slots.Count == 0) continue;

                var replacement = BuildTexture(file, record, original);
                try
                {
                    foreach (var font in matching) font.atlas = replacement;
                    foreach (var slot in slots) slot.Key.SetTexture(slot.Value, replacement);
                    Resources.UnloadAsset(original);
                }
                catch
                {
                    if (original != null)
                    {
                        foreach (var font in matching) font.atlas = original;
                        foreach (var slot in slots) slot.Key.SetTexture(slot.Value, original);
                        Object.Destroy(replacement);
                    }
                    throw;
                }
                saved += (4096L * record.Height) * 3 / 4;
                Debug.Log("[KOE Potato Mode] Reduced " + record.Name + ", owners=" + matching.Length +
                          ", material slots=" + slots.Count);
                yield return PotatoFontBacking.AtlasUploadBoundary();
            }
        }
        Debug.Log("[KOE Potato Mode] Pixel bytes reduced=" + saved);
    }

    private static Texture2D BuildTexture(Stream file, Record record, Texture2D original)
    {
        const int stride = 4096;
        file.Position = record.Offset;
        var pixels = new byte[2048 * (record.Height / 2)];
        var rows = new byte[stride * 2];
        using (var sha = SHA256.Create())
        {
            for (int y = 0; y < record.Height / 2; ++y)
            {
                int received = 0;
                while (received < rows.Length)
                {
                    int count = file.Read(rows, received, rows.Length - received);
                    if (count == 0) throw new EndOfStreamException(record.Name);
                    received += count;
                }
                sha.TransformBlock(rows, 0, rows.Length, rows, 0);
                for (int x = 0; x < stride; x += 2)
                    pixels[y * 2048 + x / 2] = (byte)((rows[x] + rows[x + 1] + rows[x + stride] +
                        rows[x + stride + 1] + 2) / 4);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            if (BitConverter.ToString(sha.Hash).Replace("-", "") != record.Hash)
                throw new InvalidDataException(record.Name);
        }
        var texture = new Texture2D(2048, record.Height / 2, TextureFormat.Alpha8, false, true)
        {
            name = record.Name,
            filterMode = original.filterMode,
            wrapModeU = original.wrapModeU,
            wrapModeV = original.wrapModeV,
            anisoLevel = original.anisoLevel,
            mipMapBias = original.mipMapBias
        };
        texture.LoadRawTextureData(pixels);
        texture.Apply(false, true);
        return texture;
    }
}
