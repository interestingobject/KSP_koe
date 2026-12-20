using System;
using UnityEngine;

namespace Soe.Menu
{
    internal static class FarStressMath
    {
        internal static bool ShouldFail(Vector3 force, double normalLimit, double planarLimit, double submergedPortion)
        {
            double factor = 1.0 + submergedPortion * 1000.0;
            if (normalLimit * factor < force.y) return true;
            if (float.IsNaN(force.x) || float.IsInfinity(force.x) ||
                float.IsNaN(force.y) || float.IsInfinity(force.y) ||
                float.IsNaN(force.z) || float.IsInfinity(force.z))
                return (double)Vector3.ProjectOnPlane(force, Vector3.up).magnitude > planarLimit * factor;
            float magnitude = (float)Math.Sqrt(force.x * force.x + force.z * force.z);
            return (double)magnitude > planarLimit * factor;
        }
    }
}
