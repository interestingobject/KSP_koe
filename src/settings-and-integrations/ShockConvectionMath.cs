using System;
using System.Collections.Generic;

#if !KOE_RETOOLED
namespace Soe.Menu
{
    // The reviewed convection pass appends cones and never mutates an earlier
    // cone during that pass. Copy each appended cone's numeric fields once.
    internal sealed class ShockConvectionMath
    {
        private struct Cone
        {
            internal double X, Y, Z, Radius, Nose, Slope;
            internal double OffsetX, OffsetY, ExtentX, ExtentY;
            internal double ShockTemperature, ShockCoefficient, OccludeTemperature, OccludeCoefficient, OccludeArea;
        }

        private readonly Func<double, double, double, double> intersection;
        private Cone[] samples = new Cone[0];
        private readonly HashSet<OcclusionCone> seen = new HashSet<OcclusionCone>();
        private OcclusionCone[] previous;
        private int populated;
        private bool invalid;

        internal ShockConvectionMath(Func<double, double, double, double> intersection)
        {
            this.intersection = intersection;
        }

        internal void Begin()
        {
            previous = null;
            populated = 0;
            invalid = false;
            seen.Clear();
        }

        internal bool TryBlend(OcclusionData target, OcclusionCone[] cones, int count,
            out double temperature, out double coefficient, out double area)
        {
            temperature = coefficient = area = 1.0;
            if (target == null || cones == null || count < 0 || count > cones.Length) return false;
            if (!ReferenceEquals(previous, cones) || count == 0)
            {
                Begin();
                previous = cones;
            }
            if (count < populated) invalid = true;
            if (invalid) return false;
            if (samples.Length < count) Array.Resize(ref samples, Math.Max(count, samples.Length * 2));
            for (int i = populated; i < count; ++i)
            {
                var cone = cones[i];
                // A shared cone would be mutated again by Setup and invalidate
                // the earlier snapshot. Retain the original path for that pass.
                if (cone == null || !seen.Add(cone))
                {
                    invalid = true;
                    return false;
                }
                samples[i] = new Cone
                {
                    X = cone.center.x, Y = cone.center.y, Z = cone.center.z,
                    Radius = cone.radius, Nose = cone.shockNoseDot, Slope = cone.shockAngle,
                    OffsetX = cone.offset.x, OffsetY = cone.offset.y,
                    ExtentX = cone.extents.x, ExtentY = cone.extents.y,
                    ShockTemperature = cone.shockConvectionTempMult, ShockCoefficient = cone.shockConvectionCoeffMult,
                    OccludeTemperature = cone.occludeConvectionTempMult, OccludeCoefficient = cone.occludeConvectionCoeffMult,
                    OccludeArea = cone.occludeConvectionAreaMult
                };
            }
            populated = count;

            double targetLeft = target.minExtents.x, targetRight = target.maxExtents.x;
            double targetBottom = target.minExtents.y, targetTop = target.maxExtents.y;
            double centerX = target.projectedCenter.x, centerY = target.projectedCenter.y, centerZ = target.projectedCenter.z;
            double depth = target.centroidDot, radius = target.projectedRadius;
            for (int i = 0; i < count; ++i)
            {
                ref Cone cone = ref samples[i];
                double left = cone.OffsetX + targetLeft, right = cone.OffsetX + targetRight;
                double minusX = 0.0 - cone.ExtentX;
                double covered = 0.0;
                if (right >= minusX && left <= cone.ExtentX)
                {
                    double bottom = cone.OffsetY + targetBottom, top = cone.OffsetY + targetTop;
                    double minusY = 0.0 - cone.ExtentY;
                    if (top >= minusY && bottom <= cone.ExtentY)
                    {
                        double size = (right - left) * (top - bottom);
                        if (size != 0.0)
                        {
                            double x = Math.Min(cone.ExtentX, right) - Math.Max(minusX, left);
                            double y = Math.Min(cone.ExtentY, top) - Math.Max(minusY, bottom);
                            if (x < 0.0) x = 0.0;
                            if (y < 0.0) y = 0.0;
                            covered = x * y / size;
                        }
                    }
                }
                // The original method emits a diagnostic for invalid overlap.
                if (double.IsNaN(covered)) return false;

                double shock;
                if (covered >= .99)
                {
                    covered = 1.0;
                    shock = 1.0;
                }
                else
                {
                    double shockRadius = cone.Radius + (cone.Nose - depth) * cone.Slope;
                    double x = centerX - cone.X, y = centerY - cone.Y, z = centerZ - cone.Z;
                    double distance = x * x + y * y + z * z;
                    double totalRadius = shockRadius + radius;
                    // Exact early outcomes from the original circle intersection.
                    if (radius == 0.0) shock = !(distance >= shockRadius * shockRadius) ? 1.0 : 0.0;
                    else if (distance >= totalRadius * totalRadius || shockRadius == 0.0) shock = 0.0;
                    else if (shockRadius >= Math.Sqrt(distance) + radius) shock = 1.0;
                    else shock = intersection(shockRadius, radius, distance);
                }

                double outside = 1.0 - shock, inside = shock - covered;
                temperature = outside * temperature + inside * cone.ShockTemperature + covered * cone.OccludeTemperature;
                coefficient = outside * coefficient + inside * cone.ShockCoefficient + covered * cone.OccludeCoefficient;
                area *= 1.0 - covered + covered * cone.OccludeArea;
                if (area < .001)
                {
                    area = 0.0;
                    break;
                }
            }
            return true;
        }
    }
}
#endif
