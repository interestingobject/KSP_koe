using System;
using System.IO.MemoryMappedFiles;

namespace Koe.Potato
{
    internal sealed unsafe class StockMapWindow
    {
        private readonly MemoryMappedViewAccessor view;
        internal readonly byte* Pointer;

        internal StockMapWindow(MemoryMappedFile file, int offset, int length)
        {
            view = file.CreateViewAccessor(offset, length, MemoryMappedFileAccess.Read);
            byte* pointer = null;
            try
            {
                view.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
                Pointer = pointer + view.PointerOffset;
            }
            catch
            {
                view.Dispose();
                throw;
            }
        }

        ~StockMapWindow()
        {
            // Read callers keep this owner alive until their last access.
            if (Pointer != null) view.SafeMemoryMappedViewHandle.ReleasePointer();
            view?.Dispose();
        }
    }
}
