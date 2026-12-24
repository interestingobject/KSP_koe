using System;
using System.Runtime.CompilerServices;

namespace Soe.Menu
{
    // Values are keyed by the input bit patterns, after the drag curve has
    // been evaluated. Intervening curve changes therefore remain observable.
    internal sealed class ExactDragPowerCache
    {
#if KOE_RETOOLED_STABLE_FAR
        private const int Capacity = 512;
#else
        private const int Capacity = 128;
#endif
        private struct Entry { internal long Basis, Exponent; internal double Result; }
        private readonly Entry[] table = new Entry[Capacity];
        private int probes = 64, hits, bypass;
        [ThreadStatic] private static ExactDragPowerCache current;

        internal static bool HasCache { get { return current != null; } }
        internal static void ReleaseThread() { current = null; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static double Evaluate(double basis, double exponent)
        {
            if (exponent == 1.0)
                return basis > 0.0 && !double.IsInfinity(basis) ? basis : Math.Pow(basis, exponent);
            return (current ?? (current = new ExactDragPowerCache())).Lookup(basis, exponent);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private double Lookup(double basis, double exponent)
        {
            // A varied set of modded drag coefficients can be cheaper to
            // calculate directly. Periodically reassess locality on this thread.
            if (bypass > 0) { bypass--; return Math.Pow(basis, exponent); }
            if (!(basis > 0.0) || double.IsInfinity(basis) || double.IsNaN(exponent) || double.IsInfinity(exponent))
                return Math.Pow(basis, exponent);
            long key = BitConverter.DoubleToInt64Bits(basis);
            long power = BitConverter.DoubleToInt64Bits(exponent);
            uint hash = unchecked((uint)(key ^ (key >> 32)) * 0x9e3779b9u);
#if KOE_RETOOLED_STABLE_FAR
            // Retooled precomputes one drag curve sample per integrator. Keep
            // entries for different simultaneous samples from evicting each other.
            hash = unchecked(hash + (uint)(power ^ (power >> 32)) * 0x85ebca6bu);
#endif
            ref Entry entry = ref table[(int)(hash ^ (hash >> 16)) & (Capacity - 1)];
            bool hit = entry.Basis == key && entry.Exponent == power;
            if (hit) hits++;
            if (--probes == 0)
            {
                if (hits < 12) bypass = 512;
                probes = 64;
                hits = 0;
            }
            if (hit) return entry.Result;
            double result = Math.Pow(basis, exponent);
            entry = new Entry { Basis = key, Exponent = power, Result = result };
            return result;
        }
    }
}
