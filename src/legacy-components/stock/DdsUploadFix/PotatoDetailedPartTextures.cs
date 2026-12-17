using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace DdsUploadFix
{
    internal static class PotatoDetailedPartTextures
    {
        private const int Budget = 2 * 1024 * 1024;
        private static readonly HashSet<string> Priority = new HashSet<string>(StringComparer.Ordinal)
        {
            "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_BW",
            "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_D",
            "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_N",
            "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_O",
            "Squad/Parts/FuelTank/Size1_Tanks/125Tanks_W",
            "Squad/Parts/Engine/liquidEngineSSME/SSME",
            "Squad/Parts/Engine/liquidEngineSSME/SSME_NRM",
            "Squad/Parts/CompoundParts/strutConnector/EAS-4 Strut Connector",
            "Squad/Parts/CompoundParts/strutConnector/EAS-4 Strut Connector_white"
        };

        private sealed class Lease
        {
            internal Texture2D Texture;
            internal IntPtr Pointer;
            internal int Bytes;
        }

        private static readonly List<Lease> Leases = new List<Lease>();
        private static int used;
        internal static int Count => Leases.Count;
        internal static int Bytes => used;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr CreateTexture(IntPtr reference, [In] byte[] blocks, int length,
                                            int width, int height, int mips, int blockBytes, bool srgb);

        [DllImport("kernel32", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibrary(string path);

        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        private static readonly Lazy<CreateTexture> Create = new Lazy<CreateTexture>(Bind);

        internal static bool TryKeepDetail(GameDatabase.TextureInfo info, FileInfo source)
        {
            if (!PotatoMemoryProfile.KeepsSelectedPartDetail || info.file?.url == null ||
                !Priority.Contains(info.file.url) || !source.Extension.Equals(".dds", StringComparison.OrdinalIgnoreCase) ||
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                return false;

            var original = info.texture;
            if (original.format != TextureFormat.DXT1 && original.format != TextureFormat.DXT5) return false;
            Texture2D replacement = null;
            IntPtr pointer = IntPtr.Zero;
            int length = 0;
            try
            {
                ReapDestroyedTextures();
                int width, height, mips;
                byte[] blocks;
                int blockBytes = original.format == TextureFormat.DXT1 ? 8 : 16;
                using (var reader = new BinaryReader(source.OpenRead()))
                {
                    byte[] header = reader.ReadBytes(128);
                    int skip = PotatoDds.SelectDetailedMipTail(header, reader.BaseStream.Length);
                    if (skip < 0) return false;
                    int expectedCodec = blockBytes == 8 ? 0x31545844 : 0x35545844;
                    if (BitConverter.ToInt32(header, 84) != expectedCodec) return false;
                    width = BitConverter.ToInt32(header, 16);
                    height = BitConverter.ToInt32(header, 12);
                    mips = BitConverter.ToInt32(header, 28);
                    reader.BaseStream.Seek(skip, SeekOrigin.Current);
                    length = checked((int)(reader.BaseStream.Length - reader.BaseStream.Position));
                    if (length <= 0 || length > Budget - used) return false;
                    blocks = reader.ReadBytes(length);
                    if (blocks.Length != length) return false;
                }

                bool srgb = GraphicsFormatUtility.IsSRGBFormat(original.graphicsFormat);
                pointer = Create.Value(Texture2D.whiteTexture.GetNativeTexturePtr(), blocks, length,
                    width, height, mips, blockBytes, srgb);
                if (pointer == IntPtr.Zero) return false;
                replacement = Texture2D.CreateExternalTexture(width, height, original.format, true, !srgb, pointer);
                if (replacement == null || replacement.mipmapCount != mips ||
                    replacement.graphicsFormat != original.graphicsFormat)
                    return false;

                replacement.name = original.name;
                replacement.filterMode = original.filterMode;
                replacement.wrapModeU = original.wrapModeU;
                replacement.wrapModeV = original.wrapModeV;
                replacement.wrapModeW = original.wrapModeW;
                replacement.anisoLevel = original.anisoLevel;
                replacement.mipMapBias = original.mipMapBias;
                info.texture = replacement;
                Retain(replacement, pointer, length);
                pointer = IntPtr.Zero;
                replacement = null;
                UnityEngine.Object.Destroy(original);
                return true;
            }
            catch (Exception error)
            {
                Debug.LogWarning("[KOE Potato Mode] Stock texture detail unavailable for " + info.file.url +
                                 ": " + error.GetBaseException().Message);
                return false;
            }
            finally
            {
                if (replacement != null)
                {
                    Retain(replacement, pointer, length);
                    UnityEngine.Object.Destroy(replacement);
                }
                else if (pointer != IntPtr.Zero)
                    Marshal.Release(pointer);
            }
        }

        private static CreateTexture Bind()
        {
            string runtime = Path.GetDirectoryName(Path.GetDirectoryName(typeof(PotatoDetailedPartTextures).Assembly.Location));
            IntPtr module = LoadLibrary(Path.Combine(runtime, "PluginData", "Potato", "KoeStockAssetRedirect.dll"));
            IntPtr entry = module == IntPtr.Zero ? IntPtr.Zero : GetProcAddress(module, "KoeCreateDetailedPartTexture");
            if (entry == IntPtr.Zero) throw new EntryPointNotFoundException("KoeCreateDetailedPartTexture");
            return (CreateTexture)Marshal.GetDelegateForFunctionPointer(entry, typeof(CreateTexture));
        }

        private static void Retain(Texture2D texture, IntPtr pointer, int bytes)
        {
            Leases.Add(new Lease { Texture = texture, Pointer = pointer, Bytes = bytes });
            used += bytes;
        }

        internal static void ReapDestroyedTextures()
        {
            for (int i = Leases.Count - 1; i >= 0; --i)
            {
                Lease lease = Leases[i];
                if (lease.Texture != null) continue;
                Marshal.Release(lease.Pointer);
                used -= lease.Bytes;
                Leases.RemoveAt(i);
            }
        }
    }
}
