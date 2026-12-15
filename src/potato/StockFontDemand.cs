using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace Koe.Potato
{
    internal sealed unsafe class StockFontDemand : IDisposable
    {
        private const string Owner = "koe.potato.stock-font-demand";
        private static readonly byte[] Blank = new byte[1];
        private static StockFontDemand current;
        private readonly Harmony harmony = new Harmony(Owner);
        private readonly MemoryMappedFile bank;
        private readonly Dictionary<string, StockDormantAtlasArchive.Record> known =
            StockDormantAtlasArchive.Atlases.ToDictionary(item => item.Name, StringComparer.Ordinal);
        private readonly Dictionary<Texture2D, AtlasUse> atlases = new Dictionary<Texture2D, AtlasUse>();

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
            int width = definition.Width / 2, height = definition.Height / 2;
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
                    if (texts.Any(text => Uses(text, texture)) || !texture.Resize(1, 1, TextureFormat.Alpha8, false)) continue;
                    texture.LoadRawTextureData(Blank);
                    texture.Apply(false, false);
                }
            }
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
