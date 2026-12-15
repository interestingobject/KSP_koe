using System;
using System.IO;

namespace DdsUploadFix
{
    internal static class PotatoDds
    {
        private const int HeaderSize = 128;
        private static int MaxSide => PotatoMemoryProfile.TextureSide;
        private static readonly string GameData = Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath, "GameData"));
        private static readonly string Squad = Path.Combine(GameData, "Squad") + Path.DirectorySeparatorChar;
        internal static bool Enabled { get { return PotatoMemoryProfile.Enabled; } }
        internal static int TrimmedTextures;
        internal static long OmittedBytes;

        internal static bool IsStockArt(string full)
        {
            if (!full.StartsWith(Squad, StringComparison.OrdinalIgnoreCase))
                return false;

            string relative = full.Substring(Squad.Length);
            return relative.StartsWith("Parts" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("Spaces" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("Props" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("Interiors" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("zDeprecated" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        internal static int SelectMipTail(byte[] header, long length)
        {
            if (length < HeaderSize || header.Length != HeaderSize
                || BitConverter.ToUInt32(header, 0) != 0x20534444 // DDS magic
                || BitConverter.ToUInt32(header, 4) != 124
                || BitConverter.ToUInt32(header, 76) != 32
                || (BitConverter.ToUInt32(header, 80) & 4) == 0
                || BitConverter.ToUInt32(header, 112) != 0
                || BitConverter.ToUInt32(header, 24) > 1)
                return 0;

            uint codec = BitConverter.ToUInt32(header, 84);
            int blockBytes;
            if (codec == 0x31545844) blockBytes = 8; // DXT1
            else if (codec == 0x35545844) blockBytes = 16; // DXT5
            else return 0;

            int height = BitConverter.ToInt32(header, 12);
            int width = BitConverter.ToInt32(header, 16);
            int count = BitConverter.ToInt32(header, 28);
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || count <= 1 || count > 15)
                return 0;

            int skip = 0, skippedBytes = 0, payloadBytes = 0;
            int baseWidth = width, baseHeight = height;
            for (int level = 0; level < count; ++level)
            {
                if ((width == 1 && height == 1) != (level == count - 1)) return 0;
                int bytes = LevelSize(width, height, blockBytes);
                payloadBytes += bytes;
                if (Math.Max(width, height) > MaxSide)
                {
                    skip++;
                    skippedBytes += bytes;
                    baseWidth = Math.Max(1, width / 2);
                    baseHeight = Math.Max(1, height / 2);
                }
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
            }
            if (skip == 0 || count - skip < 2 ||
                length != HeaderSize + (long)payloadBytes)
                return 0;

            WriteInt(header, 12, baseHeight);
            WriteInt(header, 16, baseWidth);
            WriteInt(header, 20, LevelSize(baseWidth, baseHeight, blockBytes));
            WriteInt(header, 28, count - skip);
            return skippedBytes;
        }

        private static int LevelSize(int width, int height, int blockBytes)
        {
            return ((width + 3) / 4) * ((height + 3) / 4) * blockBytes;
        }

        private static void WriteInt(byte[] target, int offset, int value)
        {
            Buffer.BlockCopy(BitConverter.GetBytes(value), 0, target, offset, sizeof(int));
        }

    }
}
