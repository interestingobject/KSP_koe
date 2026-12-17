#if KOE_POTATO_MODE
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using UnityEngine;

namespace PngPipelineFix
{
    internal static class PotatoStockPng
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
        private delegate int ScalePng(string source, string target, uint width, uint height);

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string path);

        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr library, string name);

        private static readonly Lazy<ScalePng> Scale = new Lazy<ScalePng>(FindScaler);
        internal static bool Enabled => PotatoMemoryProfile.Enabled && Application.platform == RuntimePlatform.WindowsPlayer;
        private static int trimmed, failures;
        private static long sourcePixels, preparedPixels;

        internal static string ProjectUrl(string original)
        {
            string protocol = KSPUtil.ApplicationFileProtocol;
            if (!original.StartsWith(protocol, StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                string source = Path.GetFullPath(original.Substring(protocol.Length));
                if (!PotatoStockArt.Contains(source) || !TrySize(source, out int width, out int height)) return null;
                bool tankSkin = PotatoMemoryProfile.KeepsSelectedPartDetail &&
                    Path.GetDirectoryName(source).EndsWith(
                        Path.Combine("Parts", "FuelTank", "Size3Tanks"), StringComparison.OrdinalIgnoreCase);
                double scale = tankSkin ? Math.Min(1.0, 512.0 / Math.Max(width, height)) :
                    PotatoMemoryProfile.TextureScale(width, height);
                if (scale >= 1.0) return null;

                int projectedWidth = Math.Max(1, (int)Math.Round(width * scale));
                int projectedHeight = Math.Max(1, (int)Math.Round(height * scale));
                string projection = Prepare(source, projectedWidth, projectedHeight);
                ++trimmed;
                sourcePixels += (long)width * height;
                preparedPixels += (long)projectedWidth * projectedHeight;
                return protocol + projection;
            }
            catch (Exception error)
            {
                if (++failures <= 3)
                    Debug.LogWarning("[KOE Potato Mode] Stock PNG retained: " + error.GetBaseException().Message);
                return null;
            }
        }

        internal static void Report()
        {
            if (trimmed != 0 || failures != 0)
                Debug.Log("[KOE Potato Mode] Stock PNG resized=" + trimmed + " pixels=" + sourcePixels +
                          " -> " + preparedPixels + " fallbacks=" + failures);
        }

        private static string Prepare(string source, int width, int height)
        {
            string hash;
            using (var stream = File.OpenRead(source))
            using (var sha = SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");

            string cache = Path.Combine(KSPUtil.ApplicationRootPath, "KOE-cache", "potato", "png-v1");
            Directory.CreateDirectory(cache);
            string projected = Path.Combine(cache, hash + "-" + width + "x" + height + ".png");
            if (File.Exists(projected) && TrySize(projected, out int savedWidth, out int savedHeight) &&
                savedWidth == width && savedHeight == height) return projected;

            string pending = projected + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                int result = Scale.Value(source, pending, (uint)width, (uint)height);
                if (result < 0) Marshal.ThrowExceptionForHR(result);
                if (!TrySize(pending, out int outputWidth, out int outputHeight) ||
                    outputWidth != width || outputHeight != height)
                    throw new InvalidDataException("Unexpected stock PNG size for " + Path.GetFileName(source));
                if (File.Exists(projected)) File.Replace(pending, projected, null);
                else File.Move(pending, projected);
                return projected;
            }
            finally
            {
                if (File.Exists(pending)) File.Delete(pending);
            }
        }

        private static bool TrySize(string path, out int width, out int height)
        {
            width = height = 0;
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 33 || reader.ReadUInt64() != 0x0A1A0A0D474E5089UL ||
                    reader.ReadUInt32() != 0x0D000000U || reader.ReadUInt32() != 0x52444849U) return false;
                width = BigEndian(reader);
                height = BigEndian(reader);
                return width > 0 && width <= 8192 && height > 0 && height <= 8192 && reader.ReadByte() == 8;
            }
        }

        private static int BigEndian(BinaryReader reader) =>
            (reader.ReadByte() << 24) | (reader.ReadByte() << 16) | (reader.ReadByte() << 8) | reader.ReadByte();

        private static ScalePng FindScaler()
        {
            string runtime = Path.GetDirectoryName(Path.GetDirectoryName(typeof(PotatoStockPng).Assembly.Location));
            var dll = LoadLibrary(Path.Combine(runtime, "PluginData", "Potato", "KoeStockAssetRedirect.dll"));
            if (dll == IntPtr.Zero) throw new DllNotFoundException("KOE stock asset library");
            var address = GetProcAddress(dll, "KoeScaleStockPng");
            if (address == IntPtr.Zero) throw new EntryPointNotFoundException("KoeScaleStockPng");
            return (ScalePng)Marshal.GetDelegateForFunctionPointer(address, typeof(ScalePng));
        }
    }
}
#endif
