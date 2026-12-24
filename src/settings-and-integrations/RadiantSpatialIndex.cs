using System;

namespace Soe.Menu
{
    // The spatial masks contain possible occluders in the original visitation
    // order. False positives run the existing overlap calculation.
    internal sealed class RadiantSpatialIndex
    {
        private const int Bins = 32;

        internal struct Projection
        {
            internal float Left, Bottom, Right, Top, X, Y, ExtentX, ExtentY;
        }

        private struct Bounds
        {
            internal double Left, Right, Bottom, Top;
        }

        private struct CellRange
        {
            internal int FirstX, LastX, FirstY, LastY;
        }

        private Projection[] projections = new Projection[0];
        private Bounds[] bounds = new Bounds[0];
        private CellRange[] ranges = new CellRange[0];
        private double[] results = new double[0];
        private ulong[] gridX = new ulong[0], gridY = new ulong[0];
        private int count, words;

        internal void Resize(int partCount)
        {
            if (projections.Length < partCount)
            {
                int capacity = Math.Max(partCount, projections.Length * 2);
                projections = new Projection[capacity];
                bounds = new Bounds[capacity];
                ranges = new CellRange[capacity];
                results = new double[capacity];
            }
            count = partCount;
            words = (partCount + 63) / 64;
            if (gridX.Length < Bins * words)
            {
                gridX = new ulong[Bins * words];
                gridY = new ulong[Bins * words];
            }
        }

        internal void Set(int rank, Projection value) { projections[rank] = value; }
        internal double Result(int rank) { return results[rank]; }

        internal bool Evaluate(bool body)
        {
            if (!PrepareRanges()) return false;
            Array.Clear(gridX, 0, Bins * words);
            Array.Clear(gridY, 0, Bins * words);

            for (int rank = 0; rank < count; rank++)
            {
                Projection target = projections[rank];
                CellRange range = ranges[rank];
                double area = 1.0;
                for (int word = 0; word <= (rank >> 6); word++)
                {
                    ulong mask = CandidateWord(range, word);
                    while (mask != 0)
                    {
                        int index = (word << 6) + LowestBit(mask);
                        mask &= mask - 1;
                        double coverage = CoveredBy(target, projections[index], body);
                        // The original logs invalid intersections. Leave that
                        // behavior to the original pass without publishing work.
                        if (double.IsNaN(coverage)) return false;
                        area -= coverage;
#if KOE_RETOOLED_STABLE_FAR
                        if (!(area > .001))
#else
                        if (area < .001)
#endif
                        {
                            area = 0.0;
                            break;
                        }
                    }
                    if (area == 0.0) break;
                }
                results[rank] = area;
                if (!(area <= 0.0)) Insert(rank, range);
            }
            return true;
        }

        private bool PrepareRanges()
        {
            double lowX = double.PositiveInfinity, highX = double.NegativeInfinity;
            double lowY = double.PositiveInfinity, highY = double.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                Bounds box;
                if (!TryBounds(projections[i], out box)) return false;
                bounds[i] = box;
                lowX = Math.Min(lowX, box.Left); highX = Math.Max(highX, box.Right);
                lowY = Math.Min(lowY, box.Bottom); highY = Math.Max(highY, box.Top);
            }

            for (int i = 0; i < count; i++)
            {
                var box = bounds[i];
                ranges[i] = new CellRange
                {
                    FirstX = Bin(box.Left, lowX, highX), LastX = Bin(box.Right, lowX, highX),
                    FirstY = Bin(box.Bottom, lowY, highY), LastY = Bin(box.Top, lowY, highY)
                };
            }
            return true;
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }

        private static bool TryBounds(Projection part, out Bounds box)
        {
            box = default(Bounds);
            if (!Finite(part.Left) || !Finite(part.Right) || !Finite(part.Bottom) || !Finite(part.Top) ||
                !Finite(part.X) || !Finite(part.Y) || !Finite(part.ExtentX) || !Finite(part.ExtentY) ||
                part.Left > part.Right || part.Bottom > part.Top || part.ExtentX < 0f || part.ExtentY < 0f)
                return false;

            // The original rectangle and the cylinder reconstructed from its
            // float centre/extents may have slightly different boundaries.
            // Cover both, with outward padding greater than double rounding.
            double padX = Math.Max(1.0, Math.Max(Math.Max(Math.Abs((double)part.Left), Math.Abs((double)part.Right)),
                Math.Abs((double)part.X) + part.ExtentX)) * 1e-12;
            double padY = Math.Max(1.0, Math.Max(Math.Max(Math.Abs((double)part.Bottom), Math.Abs((double)part.Top)),
                Math.Abs((double)part.Y) + part.ExtentY)) * 1e-12;
            box.Left = Math.Min(part.Left, (double)part.X - part.ExtentX) - padX;
            box.Right = Math.Max(part.Right, (double)part.X + part.ExtentX) + padX;
            box.Bottom = Math.Min(part.Bottom, (double)part.Y - part.ExtentY) - padY;
            box.Top = Math.Max(part.Top, (double)part.Y + part.ExtentY) + padY;
            return true;
        }

        private static int Bin(double value, double low, double high)
        {
            if (high == low) return 0;
            return Math.Max(0, Math.Min(Bins - 1, (int)((value - low) / (high - low) * Bins)));
        }

        private void Insert(int rank, CellRange range)
        {
            ulong bit = 1UL << (rank & 63);
            int word = rank >> 6;
            for (int bin = range.FirstX; bin <= range.LastX; bin++) gridX[bin * words + word] |= bit;
            for (int bin = range.FirstY; bin <= range.LastY; bin++) gridY[bin * words + word] |= bit;
        }

        private ulong CandidateWord(CellRange range, int word)
        {
            ulong x = 0, y = 0;
            for (int bin = range.FirstX; bin <= range.LastX; bin++) x |= gridX[bin * words + word];
            for (int bin = range.FirstY; bin <= range.LastY; bin++) y |= gridY[bin * words + word];
            return x & y;
        }

        private static int LowestBit(ulong value)
        {
            int bit = 0;
            if ((value & 0xffffffffUL) == 0) { value >>= 32; bit += 32; }
            if ((value & 0xffffUL) == 0) { value >>= 16; bit += 16; }
            if ((value & 0xffUL) == 0) { value >>= 8; bit += 8; }
            if ((value & 0xfUL) == 0) { value >>= 4; bit += 4; }
            if ((value & 3UL) == 0) { value >>= 2; bit += 2; }
            if ((value & 1UL) == 0) bit++;
            return bit;
        }

        private static double CoveredBy(Projection target, Projection occluder, bool body)
        {
            double left = (double)(-occluder.X) + target.Left;
            double right = (double)(-occluder.X) + target.Right;
            double minusX = 0.0 - (double)occluder.ExtentX;
#if KOE_RETOOLED_STABLE_FAR
            double bottom = (double)(-occluder.Y) + target.Bottom;
            double top = (double)(-occluder.Y) + target.Top;
            double minusY = 0.0 - (double)occluder.ExtentY;
            double size = (right - left) * (top - bottom);
            if (right < minusX || left > occluder.ExtentX || top < minusY || bottom > occluder.ExtentY || size == 0.0)
                return 0.0;
            double x = Math.Max(0.0, Math.Min(occluder.ExtentX, right) - Math.Max(minusX, left));
            double y = Math.Max(0.0, Math.Min(occluder.ExtentY, top) - Math.Max(minusY, bottom));
            return x * y / size;
#else
            if ((!(right >= minusX) || !(left <= (double)occluder.ExtentX)) && (!body || right < minusX || left > (double)occluder.ExtentX))
                return 0.0;
            double bottom = (double)(-occluder.Y) + target.Bottom;
            double top = (double)(-occluder.Y) + target.Top;
            double minusY = 0.0 - (double)occluder.ExtentY;
            if ((!(top >= minusY) || !(bottom <= (double)occluder.ExtentY)) && (!body || top < minusY || bottom > (double)occluder.ExtentY))
                return 0.0;
            double size = (right - left) * (top - bottom);
            if (size == 0.0) return 0.0;
            double x = Math.Min(occluder.ExtentX, right) - Math.Max(body && occluder.ExtentX == 0f ? 0.0 : minusX, left);
            double y = Math.Min(occluder.ExtentY, top) - Math.Max(body && occluder.ExtentY == 0f ? 0.0 : minusY, bottom);
            if (x < 0.0) x = 0.0;
            if (y < 0.0) y = 0.0;
            return x * y / size;
#endif
        }
    }
}
