using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using KSP.Retooled.Fixes;
using UnityEngine;

namespace Koe.Retooled
{
    internal sealed class RetooledProjectionKernel : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Snapshot
        {
            internal Matrix4x4 Matrix;
            internal Vector3 Center, Size;
            internal double Area, Taper, Depth;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Envelope
        {
            internal double MinX, MinZ, MaxX, MaxZ, MinDepth, MaxDepth;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Result
        {
            internal Envelope Bounds;
            internal Vector3 Center;
            internal double Centroid, Radius;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Plane
        {
            internal double X0, X1, X2, Z0, Z1, Z2;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll")]
        private static extern bool FreeLibrary(IntPtr module);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private unsafe delegate int ProjectNative(Snapshot* inputs, Result* outputs, int count, double* direction, Plane* plane);

        private IntPtr module;
        private readonly ProjectNative project;

        private RetooledProjectionKernel(IntPtr module, ProjectNative project)
        {
            this.module = module;
            this.project = project;
        }

        internal static RetooledProjectionKernel Open(string path)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT || IntPtr.Size != 8 || !File.Exists(path)) return null;
            if (!VerifiedLayout()) return null;
            var library = LoadLibrary(path);
            if (library == IntPtr.Zero) return null;
            try
            {
                var entry = GetProcAddress(library, "koe_project_full");
                if (entry == IntPtr.Zero) { FreeLibrary(library); return null; }
                return new RetooledProjectionKernel(library, (ProjectNative)Marshal.GetDelegateForFunctionPointer(entry, typeof(ProjectNative)));
            }
            catch
            {
                FreeLibrary(library);
                throw;
            }
        }

        private static bool VerifiedLayout()
        {
            if (Marshal.SizeOf(typeof(Snapshot)) != 112 || Marshal.OffsetOf(typeof(Snapshot), "Center").ToInt32() != 64 ||
                Marshal.OffsetOf(typeof(Snapshot), "Area").ToInt32() != 88 || Marshal.SizeOf(typeof(Result)) != 80 ||
                Marshal.OffsetOf(typeof(Result), "Center").ToInt32() != 48 || Marshal.OffsetOf(typeof(Result), "Centroid").ToInt32() != 64 ||
                Marshal.SizeOf(typeof(OcclusionPointRotation)) != 72) return false;
            string[] fields = { "qx2x", "qy2y", "qz2z", "qy2x", "qz2x", "qz2y", "qx2w", "qy2w", "qz2w" };
            for (int i = 0; i < fields.Length; i++)
            {
                var field = typeof(OcclusionPointRotation).GetField(fields[i], BindingFlags.Instance | BindingFlags.NonPublic);
                if (field == null || field.FieldType != typeof(double) || Marshal.OffsetOf(typeof(OcclusionPointRotation), fields[i]).ToInt32() != i * 8)
                    return false;
            }
            return true;
        }

        internal static unsafe Plane GetPlane(OcclusionPointRotation rotation)
        {
            double* q = (double*)&rotation;
            return new Plane { X0 = 1.0 - (q[1] + q[2]), X1 = q[3] - q[8], X2 = q[4] + q[7],
                Z0 = q[4] - q[7], Z1 = q[5] + q[6], Z2 = 1.0 - (q[0] + q[1]) };
        }

        internal unsafe bool TryProject(Snapshot[] inputs, Result[] output, int begin, int end, Vector3d direction, Plane plane)
        {
            if (module == IntPtr.Zero) return false;
            double* axis = stackalloc double[3]; axis[0] = direction.x; axis[1] = direction.y; axis[2] = direction.z;
            fixed (Snapshot* input = &inputs[begin])
            fixed (Result* result = &output[begin])
                return project(input, result, end - begin, axis, &plane) == 1;
        }

        internal static Result Managed(ref Snapshot input, Vector3d axis, in OcclusionPointRotation rotation)
        {
            var value = OcclusionProjection.Compute(in input.Matrix, input.Center, input.Size, axis, in rotation);
            return new Result { Bounds = new Envelope { MinX = value.minExtents.x, MinZ = value.minExtents.y,
                MaxX = value.maxExtents.x, MaxZ = value.maxExtents.y, MinDepth = value.minimumDot, MaxDepth = value.maximumDot },
                Center = value.projectedCenter, Centroid = value.centroidDot, Radius = Math.Sqrt(input.Area / Math.PI) };
        }

        public void Dispose()
        {
            if (module != IntPtr.Zero) { FreeLibrary(module); module = IntPtr.Zero; }
        }
    }
}
