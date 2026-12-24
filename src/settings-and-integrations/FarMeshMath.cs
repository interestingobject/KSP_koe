using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Soe.Menu
{
    internal static class FarMeshMath
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Affine
        {
            internal float M00, M01, M02, M03;
            internal float M10, M11, M12, M13;
            internal float M20, M21, M22, M23;

            internal Affine(Matrix4x4 matrix)
            {
                M00 = matrix.m00; M01 = matrix.m01; M02 = matrix.m02; M03 = matrix.m03;
                M10 = matrix.m10; M11 = matrix.m11; M12 = matrix.m12; M13 = matrix.m13;
                M20 = matrix.m20; M21 = matrix.m21; M22 = matrix.m22; M23 = matrix.m23;
            }
        }

#if !KOE_RETOOLED || KOE_RETOOLED_STABLE_FAR
        [DllImport("kernel32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsProcessorFeaturePresent(uint feature);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll")]
        private static extern bool FreeLibrary(IntPtr module);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Abi();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private unsafe delegate int Transform(ref Affine matrix, Vector3* source, Vector3* destination,
            int count, out Vector3 low, out Vector3 high);
        private static Transform native;

        internal static unsafe bool BindNative()
        {
            if (native != null) return true;
            if (Application.platform != RuntimePlatform.WindowsPlayer || IntPtr.Size != 8 || !IsProcessorFeaturePresent(10))
                return false;
            string plugin = Path.GetDirectoryName(typeof(FarMeshMath).Assembly.Location);
            string runtime = string.IsNullOrEmpty(plugin) ? null : Path.GetDirectoryName(plugin);
            if (string.IsNullOrEmpty(runtime)) return false;
            string path = Path.Combine(runtime, "PluginData", "Payloads", "KoeFarGeometry.dll.bin");
            if (!File.Exists(path)) return false;
            IntPtr module = LoadLibrary(path);
            if (module == IntPtr.Zero) return false;
            try
            {
                IntPtr abi = GetProcAddress(module, "KoeFarGeometryABI");
                IntPtr target = GetProcAddress(module, "KoeFarTransform");
                if (abi == IntPtr.Zero || target == IntPtr.Zero ||
                    ((Abi)Marshal.GetDelegateForFunctionPointer(abi, typeof(Abi)))() != 0x46415231)
                    return false;
                native = (Transform)Marshal.GetDelegateForFunctionPointer(target, typeof(Transform));
                // The library remains mapped while FAR's background workers may call it.
                return true;
            }
            finally
            {
                if (native == null) FreeLibrary(module);
            }
        }
#endif

        internal static unsafe bool TryTransform(Matrix4x4 matrix, Vector3[] source, Vector3[] destination,
            out Bounds bounds, out bool usedNative)
        {
            bounds = default(Bounds);
            usedNative = false;
            if (source == null || destination == null || destination.Length == 0 || source.Length != destination.Length)
                return false;
            var affine = new Affine(matrix);
            Vector3 low, high;
#if !KOE_RETOOLED || KOE_RETOOLED_STABLE_FAR
            var kernel = native;
            if (kernel != null && source.Length >= 32)
            {
                fixed (Vector3* input = source)
                fixed (Vector3* output = destination)
                    if (kernel(ref affine, input, output, source.Length, out low, out high) == 0)
                        return false;
                usedNative = true;
            }
            else
#endif
            {
                if (!Scalar(affine, source, destination, out low, out high)) return false;
            }
            bounds = new Bounds(0.5f * (high + low), high - low);
            return true;
        }

        private static bool Scalar(Affine m, Vector3[] source, Vector3[] destination,
            out Vector3 low, out Vector3 high)
        {
            float lx = float.PositiveInfinity, ly = lx, lz = lx;
            float hx = float.NegativeInfinity, hy = hx, hz = hx;
            for (int i = 0; i < source.Length; ++i)
            {
                Vector3 v = source[i];
                float x = ((m.M00 * v.x + m.M01 * v.y) + m.M02 * v.z) + m.M03;
                float y = ((m.M10 * v.x + m.M11 * v.y) + m.M12 * v.z) + m.M13;
                float z = ((m.M20 * v.x + m.M21 * v.y) + m.M22 * v.z) + m.M23;
                float sum = x + y + z;
                if (float.IsNaN(sum) || float.IsInfinity(sum))
                {
                    low = high = default(Vector3);
                    return false;
                }
                destination[i] = new Vector3(x, y, z);
                lx = lx < x ? lx : x; ly = ly < y ? ly : y; lz = lz < z ? lz : z;
                hx = hx > x ? hx : x; hy = hy > y ? hy : y; hz = hz > z ? hz : z;
            }
            low = new Vector3(lx, ly, lz);
            high = new Vector3(hx, hy, hz);
            return true;
        }
    }
}
