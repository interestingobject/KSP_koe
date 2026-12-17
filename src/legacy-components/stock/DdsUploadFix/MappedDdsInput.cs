using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

namespace DdsUploadFix
{
    public sealed unsafe class MappedDdsInput : Stream
    {
        private readonly MemoryMappedFile file;
        private readonly MemoryMappedViewAccessor view;
        private readonly byte* bytes;
        private readonly byte[] header;
        private readonly int skipped;
        private readonly long length;
        private long position;
        private bool disposed;

        [ThreadStatic] private static MappedDdsInput current;
        internal static long Opened, StreamedBytes;

        private MappedDdsInput(string path, long originalLength)
        {
            file = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            byte* pointer = null;
            try
            {
                view = file.CreateViewAccessor(0, originalLength, MemoryMappedFileAccess.Read);
                view.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
                bytes = pointer + view.PointerOffset;
                length = originalLength;
                if (originalLength >= 128 && PotatoStockArt.Contains(path))
                {
                    var candidate = new byte[128];
                    Marshal.Copy((IntPtr)bytes, candidate, 0, candidate.Length);
                    skipped = PotatoDds.SelectMipTail(candidate, originalLength);
                    if (skipped > 0)
                    {
                        header = candidate;
                        length -= skipped;
                        Interlocked.Increment(ref PotatoDds.TrimmedTextures);
                        Interlocked.Add(ref PotatoDds.OmittedBytes, skipped);
                    }
                }
            }
            catch
            {
                if (pointer != null) view.SafeMemoryMappedViewHandle.ReleasePointer();
                view?.Dispose();
                file.Dispose();
                throw;
            }
        }

        public static void Begin(out MappedDdsInput __state)
        {
            __state = current;
            current = null;
        }

        public static Exception End(MappedDdsInput __state, Exception __exception)
        {
            var finished = current;
            current = __state;
            finished?.Dispose();
            return __exception;
        }

        public static Stream Open(string path)
        {
            string full = Path.GetFullPath(path);
            long originalLength = new FileInfo(full).Length;
            if (originalLength == 0) return new MemoryStream(Array.Empty<byte>(), false);
            current = new MappedDdsInput(full, originalLength);
            Interlocked.Increment(ref Opened);
            return current;
        }

        public void Upload(Texture2D texture, int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            int available = (int)Math.Min(count, Math.Max(0, length - position));
            if (header != null && position < header.Length)
                throw new InvalidDataException("DDS payload overlaps its projected header");
            texture.LoadRawTextureData((IntPtr)(bytes + position + skipped), available);
            position += available;
            Interlocked.Add(ref StreamedBytes, available);
        }

        public override bool CanRead => !disposed;
        public override bool CanSeek => !disposed;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position
        {
            get => position;
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
                position = value;
            }
        }

        public override int ReadByte()
        {
            if (position >= length) return -1;
            long at = position++;
            return header != null && at < header.Length ? header[at] : bytes[at + skipped];
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            if (offset < 0 || count < 0 || count > buffer.Length - offset)
                throw new ArgumentOutOfRangeException();
            int total = (int)Math.Min(count, Math.Max(0, length - position));
            int fromHeader = header == null ? 0 : (int)Math.Min(total, Math.Max(0, header.Length - position));
            if (fromHeader > 0)
                Buffer.BlockCopy(header, (int)position, buffer, offset, fromHeader);
            int fromFile = total - fromHeader;
            if (fromFile > 0)
                Marshal.Copy((IntPtr)(bytes + position + fromHeader + skipped), buffer, offset + fromHeader, fromFile);
            position += total;
            return total;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            switch (origin)
            {
                case SeekOrigin.Begin: Position = offset; break;
                case SeekOrigin.Current: Position = checked(position + offset); break;
                case SeekOrigin.End: Position = checked(length + offset); break;
                default: throw new ArgumentOutOfRangeException(nameof(origin));
            }
            return position;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                view.SafeMemoryMappedViewHandle.ReleasePointer();
                view.Dispose();
                file.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
