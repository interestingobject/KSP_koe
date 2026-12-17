using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using HarmonyLib;
using KSP.Localization;
using TMPro;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Koe.Potato
{
    internal sealed unsafe class StockFontDemand : IDisposable
    {
        private const string Owner = "koe.potato.stock-font-demand";
        private static readonly byte[] Blank = new byte[1];
        private static readonly IntPtr Sha256Provider = new IntPtr(0x41);
        private static StockFontDemand current;
        private readonly Harmony harmony = new Harmony(Owner);
        private readonly MemoryMappedFile bank;
        private readonly Dictionary<string, StockDormantAtlasArchive.Record> known =
            StockDormantAtlasArchive.Atlases.ToDictionary(item => item.Name, StringComparer.Ordinal);
        private readonly Dictionary<Texture2D, AtlasUse> atlases = new Dictionary<Texture2D, AtlasUse>();

        [DllImport("bcrypt.dll", ExactSpelling = true)]
        private static extern int BCryptHash(IntPtr provider, IntPtr secret, int secretLength,
            void* input, int inputLength, byte[] output, int outputLength);

        private sealed class AtlasUse
        {
            internal readonly StockDormantAtlasArchive.Record Record;
            internal float LastUse;

            internal AtlasUse(StockDormantAtlasArchive.Record record) { Record = record; }
        }

        internal StockFontDemand(string path)
        {
            if (current != null) throw new InvalidOperationException("Stock font bank is already active");
            bank = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            try
            {
                foreach (var parameters in new[] {
                    new[] { typeof(TMP_FontAsset), typeof(int), typeof(TMP_Glyph).MakeByRefType() },
                    new[] { typeof(List<TMP_FontAsset>), typeof(int), typeof(TMP_Glyph).MakeByRefType() }
                })
                    harmony.Patch(AccessTools.DeclaredMethod(typeof(TMP_FontUtilities), "SearchForGlyph", parameters),
                                  postfix: Hook(nameof(FoundGlyph)));
                foreach (var owner in new[] { typeof(TextMeshProUGUI), typeof(TextMeshPro) })
                    harmony.Patch(AccessTools.DeclaredMethod(owner, "GenerateTextMesh"), prefix: Hook(nameof(PrimaryFont)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(TMP_Text), "ValidateHtmlTag"),
                              postfix: Hook(nameof(TaggedFont)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(FontSettings), nameof(FontSettings.ChangeLanguage),
                    Type.EmptyTypes), prefix: Hook(nameof(UseCurrentLanguage)));
                current = this;
            }
            catch
            {
                harmony.UnpatchAll(Owner);
                bank.Dispose();
                throw;
            }
        }

        private static HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(StockFontDemand), method);
        public static void FoundGlyph(TMP_FontAsset __result) => current?.Demand(__result);
        public static void PrimaryFont(TMP_Text __instance) => current?.Demand(__instance.font);
        public static void TaggedFont(bool __result, TMP_FontAsset ___m_currentFontAsset)
        {
            if (__result) current?.Demand(___m_currentFontAsset);
        }

        private static bool UseCurrentLanguage(FontSettings __instance, ref bool __result)
        {
            if (__instance.Font == null) return true;
            string locale = Localizer.Instance == null ? Localizer.GetLanguageIdFromFile() : Localizer.CurrentLanguage;
            if (string.IsNullOrEmpty(locale)) locale = "en-us";
            __result = __instance.ChangeLanguage(locale) ||
                       (locale != "en-us" && __instance.ChangeLanguage("en-us"));
            if (!__result) __instance.Font.fallbackFontAssets?.Clear();
            return false;
        }

        internal void RetireBootFallbacks(string signatures)
        {
            var hashes = File.ReadLines(signatures).Select(line => line.Split('\t'))
                .Where(fields => fields.Length == 4 && known.ContainsKey(fields[0]))
                .ToDictionary(fields => fields[0], fields => fields[3], StringComparer.Ordinal);
            var texts = Resources.FindObjectsOfTypeAll<TMP_Text>().Where(text => text.isActiveAndEnabled).ToArray();
            var fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            var digest = new byte[32];
            int count = 0;
            int streamed = 0;
            foreach (var texture in fonts.Select(font => font.atlas).Where(atlas => atlas != null).Distinct())
            {
                if (texture.format != TextureFormat.Alpha8 || texture.mipmapCount != 1 ||
                    !known.TryGetValue(texture.name, out var record) ||
                    texture.width != record.Width || texture.height != record.Height ||
                    !hashes.TryGetValue(texture.name, out string expected) || texts.Any(text => Uses(text, texture)))
                    continue;
                if (!texture.isReadable)
                {
                    if (record.Streamed && ReplaceStreamed(texture, record, expected, fonts)) ++streamed;
                    continue;
                }
                var raw = texture.GetRawTextureData<byte>();
                if (raw.Length != record.Width * record.Height ||
                    BCryptHash(Sha256Provider, IntPtr.Zero, 0, NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(raw),
                        raw.Length, digest, digest.Length) != 0 ||
                    !string.Equals(expected, BitConverter.ToString(digest).Replace("-", ""), StringComparison.OrdinalIgnoreCase))
                    continue;

                atlases.Add(texture, new AtlasUse(record));
                if (Retire(texture)) ++count;
                else atlases.Remove(texture);
            }
            Debug.Log($"[KOE Potato Mode] Deferred {count + streamed} verified boot fallback atlases ({streamed} streamed)");
        }

        private bool ReplaceStreamed(Texture2D original, StockDormantAtlasArchive.Record record,
                                     string expected, TMP_FontAsset[] fonts)
        {
            var persistent = typeof(UnityEngine.Object).GetMethod("IsPersistent", BindingFlags.Static | BindingFlags.NonPublic);
            if (persistent == null || !(bool)persistent.Invoke(null, new object[] { original }) ||
                Resources.FindObjectsOfTypeAll<Sprite>().Any(sprite => sprite != null && sprite.texture == original))
                return false;
            if (!MatchesSource(record, expected)) return false;

            var owners = fonts.Where(font => font != null && font.atlas == original).ToArray();
            var slots = new List<KeyValuePair<Material, int>>();
            var properties = new List<int>();
            foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (material == null || material.shader == null) continue;
                properties.Clear();
                material.GetTexturePropertyNameIDs(properties);
                foreach (int property in properties)
                    if (material.GetTexture(property) == original)
                        slots.Add(new KeyValuePair<Material, int>(material, property));
            }
            if (owners.Length == 0 || slots.Count == 0) return false;

            var stub = new Texture2D(1, 1, TextureFormat.Alpha8, false, true)
            {
                name = original.name,
                filterMode = original.filterMode,
                anisoLevel = original.anisoLevel,
                wrapModeU = original.wrapModeU,
                wrapModeV = original.wrapModeV,
                mipMapBias = original.mipMapBias
            };
            stub.LoadRawTextureData(Blank);
            stub.Apply(false, false);
            atlases.Add(stub, new AtlasUse(record));
            try
            {
                foreach (var font in owners) font.atlas = stub;
                foreach (var slot in slots) slot.Key.SetTexture(slot.Value, stub);
                Resources.UnloadAsset(original);
                return true;
            }
            catch
            {
                if (original != null)
                {
                    foreach (var font in owners) font.atlas = original;
                    foreach (var slot in slots) slot.Key.SetTexture(slot.Value, original);
                    atlases.Remove(stub);
                    UnityEngine.Object.Destroy(stub);
                }
                throw;
            }
        }

        private static bool MatchesSource(StockDormantAtlasArchive.Record record, string expected)
        {
            using (var source = File.OpenRead(Path.Combine(Application.dataPath, "sharedassets0.assets.resS")))
            using (var sha = SHA256.Create())
            {
                source.Position = record.StreamOffset;
                var buffer = new byte[64 * 1024];
                int remaining = record.Width * record.Height;
                while (remaining > 0)
                {
                    int read = source.Read(buffer, 0, Math.Min(buffer.Length, remaining));
                    if (read == 0) return false;
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    remaining -= read;
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return string.Equals(expected, BitConverter.ToString(sha.Hash).Replace("-", ""),
                                     StringComparison.OrdinalIgnoreCase);
            }
        }

        private void Demand(TMP_FontAsset font)
        {
            if (font == null || font.atlas == null) return;
            var texture = font.atlas;
            if (!atlases.TryGetValue(texture, out var item))
            {
                if (texture.width != 1 || texture.height != 1 || !texture.isReadable ||
                    texture.format != TextureFormat.Alpha8 || !known.TryGetValue(texture.name, out var record)) return;
                atlases.Add(texture, item = new AtlasUse(record));
            }
            item.LastUse = Time.realtimeSinceStartup;
            if (texture.width != 1) return;

            var definition = item.Record;
            int width = definition.LoadedWidth, height = definition.LoadedHeight;
            using (var view = bank.CreateViewAccessor(definition.BankOffset, width * height, MemoryMappedFileAccess.Read))
            {
                byte* bytes = null;
                view.SafeMemoryMappedViewHandle.AcquirePointer(ref bytes);
                try
                {
                    if (!texture.Resize(width, height, TextureFormat.Alpha8, false))
                        throw new InvalidOperationException("Unable to restore " + definition.Name);
                    texture.LoadRawTextureData((IntPtr)(bytes + view.PointerOffset), width * height);
                    texture.Apply(false, false);
                }
                finally { view.SafeMemoryMappedViewHandle.ReleasePointer(); }
            }
        }

        internal IEnumerator RetireUnused()
        {
            var interval = new WaitForSecondsRealtime(6);
            while (current == this)
            {
                yield return interval;
                float now = Time.realtimeSinceStartup;
                foreach (var dead in atlases.Keys.Where(texture => texture == null).ToArray()) atlases.Remove(dead);
                var candidates = atlases.Where(entry => entry.Key.width != 1 && now - entry.Value.LastUse >= 18).ToArray();
                if (candidates.Length == 0) continue;
                var texts = Resources.FindObjectsOfTypeAll<TMP_Text>();
                foreach (var entry in candidates)
                {
                    var texture = entry.Key;
                    if (!texts.Any(text => Uses(text, texture))) Retire(texture);
                }
            }
        }

        private static bool Retire(Texture2D texture)
        {
            if (!texture.Resize(1, 1, TextureFormat.Alpha8, false)) return false;
            texture.LoadRawTextureData(Blank);
            texture.Apply(false, false);
            return true;
        }

        private static bool Uses(TMP_Text text, Texture2D texture)
        {
            if (text == null) return false;
            if (text.font?.atlas == texture) return true;
            var info = text.textInfo;
            if (info?.characterInfo == null) return false;
            for (int i = 0; i < Math.Min(info.characterCount, info.characterInfo.Length); ++i)
                if (info.characterInfo[i].fontAsset?.atlas == texture) return true;
            return false;
        }

        public void Dispose()
        {
            if (current != this) return;
            current = null;
            harmony.UnpatchAll(Owner);
            bank.Dispose();
            atlases.Clear();
        }
    }
}
