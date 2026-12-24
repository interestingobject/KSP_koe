using System;
using System.ComponentModel;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Soe.Menu
{
    // Owns the view for exactly the lifetime of the DDS reader.
    internal sealed unsafe class CloudDdsMappedStream : UnmanagedMemoryStream
    {
        private MappedView view;
        private MemoryMappedFile portableFile;
        private MemoryMappedViewAccessor portableView;
        private bool portablePointer;

        internal CloudDdsMappedStream(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Map(file, Environment.OSVersion.Platform != PlatformID.Win32NT);
        }

        internal CloudDdsMappedStream(FileStream file) : this(file, Environment.OSVersion.Platform != PlatformID.Win32NT)
        {
        }

        internal CloudDdsMappedStream(FileStream file, bool portable)
        {
            Map(file, portable);
        }

        private void Map(FileStream file, bool portable)
        {
            long length = file.Length;
            if (length <= 0) throw new IOException("Cannot map an empty texture file.");
            if (portable)
            {
                MapPortable(file, length);
                return;
            }
            using (var map = CreateFileMapping(file.SafeFileHandle, IntPtr.Zero, PageReadOnly, 0, 0, IntPtr.Zero))
            {
                if (map.IsInvalid) throw MapError();
                view = MapViewOfFile(map, FileMapRead, 0, 0, UIntPtr.Zero);
                try
                {
                    if (view.IsInvalid) throw MapError();
                    var start = (byte*)view.DangerousGetHandle();
                    Initialize(start, length, length, FileAccess.Read);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }
        }

        private void MapPortable(FileStream file, long length)
        {
            try
            {
                portableFile = MemoryMappedFile.CreateFromFile(file, null, 0,
                    MemoryMappedFileAccess.Read, HandleInheritability.None, true);
                portableView = portableFile.CreateViewAccessor(0, length, MemoryMappedFileAccess.Read);
                byte* start = null;
                portableView.SafeMemoryMappedViewHandle.AcquirePointer(ref start);
                portablePointer = true;
                Initialize(start + portableView.PointerOffset, length, length, FileAccess.Read);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal static CloudDdsMappedStream TryOpen(string path)
        {
            try { return new CloudDdsMappedStream(path); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { return null; }
            catch (TypeLoadException) { return null; }
            catch (MissingMethodException) { return null; }
        }

        internal IntPtr Take(int count, out int available)
        {
            if (count < 0) throw new ArgumentOutOfRangeException("count");
            var begin = PositionPointer;
            available = (int)Math.Min(count, Math.Max(0, Length - Position));
            Position += available;
            return (IntPtr)begin;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (view != null) { view.Dispose(); view = null; }
            if (portableView != null)
            {
                if (portablePointer) portableView.SafeMemoryMappedViewHandle.ReleasePointer();
                portablePointer = false;
                portableView.Dispose();
                portableView = null;
            }
            if (portableFile != null) { portableFile.Dispose(); portableFile = null; }
        }

        private static IOException MapError()
        {
            return new IOException("Could not map DDS file", new Win32Exception(Marshal.GetLastWin32Error()));
        }

        private const uint PageReadOnly = 0x02;
        private const uint FileMapRead = 0x04;

        [DllImport("kernel32.dll", EntryPoint = "CreateFileMappingW", SetLastError = true)]
        private static extern MappingHandle CreateFileMapping(SafeFileHandle file, IntPtr security, uint protection,
            uint sizeHigh, uint sizeLow, IntPtr name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern MappedView MapViewOfFile(MappingHandle mapping, uint access, uint offsetHigh,
            uint offsetLow, UIntPtr size);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        private static extern bool UnmapViewOfFile(IntPtr address);

        private sealed class MappingHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            private MappingHandle() : base(true) { }
            protected override bool ReleaseHandle() { return CloseHandle(handle); }
        }

        private sealed class MappedView : SafeHandleZeroOrMinusOneIsInvalid
        {
            private MappedView() : base(true) { }
            protected override bool ReleaseHandle() { return UnmapViewOfFile(handle); }
        }
    }
}
