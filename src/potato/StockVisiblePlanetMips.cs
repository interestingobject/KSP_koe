using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Koe.Potato
{
    internal sealed class StockVisiblePlanetMips : IDisposable
    {
        private const int Limit = 8 * 1024 * 1024;
        private readonly string root;
        private readonly CreateTexture create;
        private readonly Dictionary<(string name, int width, int height, int format), Entry> index =
            new Dictionary<(string name, int width, int height, int format), Entry>();
        private readonly HashSet<(string name, int width, int height, int format)> ambiguous =
            new HashSet<(string name, int width, int height, int format)>();
        private readonly List<Binding> active = new List<Binding>();
        private readonly List<Binding> pendingRelease = new List<Binding>();

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate IntPtr CreateTexture(IntPtr reference, [In] byte[] bytes, int length,
                                              int width, int height, int mips);

        private sealed class Entry
        {
            internal int Width, Height, Levels, Format, Length, SourceWidth, SourceHeight, SourceLevels;
            internal long Offset;
            internal string File;
        }

        private sealed class Binding
        {
            internal Entry Entry;
            internal Texture2D Original, Detailed;
            internal IntPtr Pointer;
            internal readonly List<(Material material, int property)> Slots = new List<(Material material, int property)>();
        }

        internal StockVisiblePlanetMips(string catalog, string root, CreateTexture create)
        {
            this.root = root;
            this.create = create;
            foreach (string line in File.ReadLines(catalog))
            {
                string[] values = line.Split('	');
                if (values.Length != 11 || Path.GetFileName(values[5]) != values[5]) continue;
                if (values[0].IndexOf("GalaxyTex", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    values[0].IndexOf("Skybox", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var entry = new Entry
                {
                    Width = int.Parse(values[1]), Height = int.Parse(values[2]), Levels = int.Parse(values[3]),
                    Format = int.Parse(values[4]), File = values[5], Offset = long.Parse(values[6]),
                    Length = int.Parse(values[7]), SourceWidth = int.Parse(values[8]),
                    SourceHeight = int.Parse(values[9]), SourceLevels = int.Parse(values[10])
                };
                if (entry.Width <= 0 || entry.Height <= 0 || entry.Levels < 2 ||
                    entry.Length <= 0 || entry.Length > Limit || entry.Offset < 0)
                    continue;
                Add((values[0], entry.Width, entry.Height, entry.Format), entry);
                Add((values[0], entry.SourceWidth, entry.SourceHeight, entry.Format), entry);
            }
        }

        private void Add((string name, int width, int height, int format) key, Entry entry)
        {
            if (index.TryGetValue(key, out var old))
            {
                if (old.File != entry.File || old.Offset != entry.Offset) ambiguous.Add(key);
            }
            else index.Add(key, entry);
        }

        internal IEnumerator Refresh()
        {
            var pause = new WaitForSecondsRealtime(.15f);
            CelestialBody previous = null;
            GameScenes previousScene = GameScenes.LOADING;
            int attempts = 0;
            while (true)
            {
                yield return pause;
                ReleaseDestroyed();
                var scene = HighLogic.LoadedScene;
                bool menu = scene == GameScenes.MAINMENU;
                CelestialBody body = HighLogic.LoadedSceneIsFlight ? FlightGlobals.currentMainBody : null;
                if (previous != body || previousScene != scene)
                {
                    Restore();
                    previous = body;
                    previousScene = scene;
                    attempts = 0;
                    yield return null;
                }
                if ((!menu && body == null) || active.Count != 0 || attempts >= 8) continue;
                ++attempts;
                var bindings = FindBindings(body, menu);
                if (bindings.Count == 0) continue;
                var read = Task.Run(() => Read(bindings));
                while (!read.IsCompleted) yield return null;
                if (read.IsFaulted)
                {
                    Debug.LogWarning("[KOE Potato Mode] Planet mip read unavailable: " +
                                     read.Exception.GetBaseException().Message);
                    continue;
                }
                if (HighLogic.LoadedScene != scene || (!menu && FlightGlobals.currentMainBody != body)) continue;
                for (int i = 0; i < bindings.Count; ++i)
                    Install(bindings[i], read.Result[i], menu ? "MainMenu" : body.bodyName);
            }
        }

        private List<Binding> FindBindings(CelestialBody body, bool menu)
        {
            var result = new List<Binding>();
            Renderer[] renderers;
            if (menu) renderers = UnityEngine.Object.FindObjectsOfType<Renderer>();
            else if (body.scaledBody == null) return result;
            else renderers = body.scaledBody.GetComponentsInChildren<Renderer>();
            var found = new Dictionary<Texture2D, Binding>();
            var materials = new HashSet<Material>();
            var properties = new List<int>();
            int resident = 0;
            foreach (var renderer in renderers)
            {
                if (renderer == null || !renderer.enabled || (menu && !renderer.isVisible)) continue;
                foreach (var material in renderer.sharedMaterials)
                    if (material != null && material.shader != null) materials.Add(material);
            }
            foreach (var material in materials)
            {
                properties.Clear();
                material.GetTexturePropertyNameIDs(properties);
                foreach (int property in properties)
                {
                    var texture = material.GetTexture(property) as Texture2D;
                    if (texture == null) continue;
                    if (!found.TryGetValue(texture, out var binding))
                    {
                        var key = (texture.name, texture.width, texture.height, (int)texture.format);
                        if (ambiguous.Contains(key) || !index.TryGetValue(key, out var entry) ||
                            (texture.mipmapCount != entry.Levels && texture.mipmapCount != entry.SourceLevels) ||
                            entry.Length > Limit - resident)
                            continue;
                        binding = new Binding { Entry = entry, Original = texture };
                        found.Add(texture, binding);
                        result.Add(binding);
                        resident += entry.Length;
                    }
                    binding.Slots.Add((material, property));
                }
            }
            return result;
        }

        private byte[][] Read(List<Binding> bindings)
        {
            var payloads = new byte[bindings.Count][];
            for (int i = 0; i < bindings.Count; ++i)
            {
                Entry entry = bindings[i].Entry;
                using (var reader = new BinaryReader(File.OpenRead(Path.Combine(root, entry.File))))
                {
                    reader.BaseStream.Position = entry.Offset;
                    var data = reader.ReadBytes(entry.Length);
                    if (data.Length != entry.Length) throw new EndOfStreamException(entry.File);
                    payloads[i] = data;
                }
            }
            return payloads;
        }

        private void Install(Binding binding, byte[] bytes, string body)
        {
            var original = binding.Original;
            if (original == null) return;
            Texture2D detailed = null;
            IntPtr pointer = IntPtr.Zero;
            try
            {
                var entry = binding.Entry;
                pointer = create(original.GetNativeTexturePtr(), bytes, bytes.Length, entry.Width, entry.Height, entry.Levels);
                if (pointer == IntPtr.Zero) return;
                bool linear = !GraphicsFormatUtility.IsSRGBFormat(original.graphicsFormat);
                detailed = Texture2D.CreateExternalTexture(entry.Width, entry.Height, original.format, true, linear, pointer);
                if (detailed == null || detailed.mipmapCount != entry.Levels ||
                    detailed.graphicsFormat != original.graphicsFormat) return;
                detailed.name = original.name;
                detailed.filterMode = original.filterMode;
                detailed.wrapModeU = original.wrapModeU;
                detailed.wrapModeV = original.wrapModeV;
                detailed.anisoLevel = original.anisoLevel;
                detailed.mipMapBias = original.mipMapBias;
                binding.Detailed = detailed;
                binding.Pointer = pointer;
                active.Add(binding);
                detailed = null;
                pointer = IntPtr.Zero;
                bool applied = false;
                foreach (var slot in binding.Slots)
                {
                    if (slot.material == null || slot.material.GetTexture(slot.property) != original) continue;
                    slot.material.SetTexture(slot.property, binding.Detailed);
                    applied = true;
                }
                if (applied)
                    Debug.Log("[KOE Potato Mode] Active planet " + body + " Q2 " + original.name +
                              " " + entry.Width + "x" + entry.Height + " BC bytes=" + entry.Length);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[KOE Potato Mode] Planet mip retained: " + error.GetBaseException().Message);
            }
            finally
            {
                if (detailed != null) UnityEngine.Object.Destroy(detailed);
                if (pointer != IntPtr.Zero) Marshal.Release(pointer);
            }
        }

        private void Restore()
        {
            foreach (Binding binding in active)
            {
                foreach (var slot in binding.Slots)
                    if (slot.material != null && slot.material.GetTexture(slot.property) == binding.Detailed)
                        slot.material.SetTexture(slot.property, binding.Original);
                if (binding.Detailed != null) UnityEngine.Object.Destroy(binding.Detailed);
                pendingRelease.Add(binding);
            }
            active.Clear();
        }

        private void ReleaseDestroyed()
        {
            for (int i = pendingRelease.Count - 1; i >= 0; --i)
            {
                var binding = pendingRelease[i];
                if (binding.Detailed != null) continue;
                Marshal.Release(binding.Pointer);
                pendingRelease.RemoveAt(i);
            }
        }

        public void Dispose()
        {
            Restore();
            foreach (var binding in pendingRelease) Marshal.Release(binding.Pointer);
            pendingRelease.Clear();
        }
    }
}
