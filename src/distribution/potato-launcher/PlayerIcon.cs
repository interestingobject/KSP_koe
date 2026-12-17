using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Koe.PotatoLauncher
{
    internal static class PlayerIcon
    {
        private delegate bool ResourceName(IntPtr module, IntPtr kind, IntPtr name, IntPtr parameter);
        private delegate bool ResourceLanguage(IntPtr module, IntPtr kind, IntPtr name, ushort language, IntPtr parameter);

        internal static void Copy(string original, string player)
        {
            const uint loadAsDataFileExclusive = 0x40;
            IntPtr source = LoadLibraryExW(original, IntPtr.Zero, loadAsDataFileExclusive);
            if (source == IntPtr.Zero) throw new Win32Exception();
            try
            {
                IntPtr update = BeginUpdateResourceW(player, false);
                if (update == IntPtr.Zero) throw new Win32Exception();
                bool commit = false;
                try
                {
                    CopyKind(source, update, new IntPtr(3));  // RT_ICON
                    CopyKind(source, update, new IntPtr(14)); // RT_GROUP_ICON
                    commit = true;
                }
                finally
                {
                    if (!EndUpdateResourceW(update, !commit) && commit)
                        throw new Win32Exception();
                }
            }
            finally
            {
                FreeLibrary(source);
            }
        }

        private static void CopyKind(IntPtr source, IntPtr update, IntPtr kind)
        {
            int failure = 0;
            bool found = EnumResourceNamesW(source, kind, (module, type, name, unused) =>
            {
                bool languages = EnumResourceLanguagesW(module, type, name,
                    (handle, iconKind, iconName, language, ignored) =>
                    {
                        IntPtr resource = FindResourceExW(handle, iconKind, iconName, language);
                        uint size = resource == IntPtr.Zero ? 0 : SizeofResource(handle, resource);
                        IntPtr contents = size == 0 ? IntPtr.Zero : LoadResource(handle, resource);
                        IntPtr pointer = contents == IntPtr.Zero ? IntPtr.Zero : LockResource(contents);
                        if (pointer != IntPtr.Zero && UpdateResourceW(update, iconKind, iconName, language, pointer, size))
                            return true;
                        failure = Marshal.GetLastWin32Error();
                        if (failure == 0) failure = 13;
                        return false;
                    }, IntPtr.Zero);
                if (!languages && failure == 0) failure = Marshal.GetLastWin32Error();
                return languages;
            }, IntPtr.Zero);
            if (!found || failure != 0) throw new Win32Exception(failure != 0 ? failure : Marshal.GetLastWin32Error());
        }

        [DllImport("kernel32", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string file, IntPtr fileHandle, uint flags);
        [DllImport("kernel32", ExactSpelling = true)]
        private static extern bool FreeLibrary(IntPtr module);
        [DllImport("kernel32", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr BeginUpdateResourceW(string file, bool deleteExisting);
        [DllImport("kernel32", ExactSpelling = true, SetLastError = true)]
        private static extern bool EnumResourceNamesW(IntPtr module, IntPtr kind, ResourceName handler, IntPtr parameter);
        [DllImport("kernel32", ExactSpelling = true, SetLastError = true)]
        private static extern bool EnumResourceLanguagesW(IntPtr module, IntPtr kind, IntPtr name,
            ResourceLanguage handler, IntPtr parameter);
        [DllImport("kernel32", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr FindResourceExW(IntPtr module, IntPtr kind, IntPtr name, ushort language);
        [DllImport("kernel32", ExactSpelling = true, SetLastError = true)]
        private static extern uint SizeofResource(IntPtr module, IntPtr resource);
        [DllImport("kernel32", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);
        [DllImport("kernel32", ExactSpelling = true)]
        private static extern IntPtr LockResource(IntPtr resource);
        [DllImport("kernel32", ExactSpelling = true, SetLastError = true)]
        private static extern bool UpdateResourceW(IntPtr update, IntPtr kind, IntPtr name, ushort language,
            IntPtr data, uint length);
        [DllImport("kernel32", ExactSpelling = true, SetLastError = true)]
        private static extern bool EndUpdateResourceW(IntPtr update, bool discard);
    }
}
