using System;
using UnityEngine;

namespace Soe.Menu
{
    internal static class FarCrossFlowMath
    {
        private static FloatCurve reynolds;

        internal static bool Bind(FloatCurve machCurve, FloatCurve reynoldsCurve)
        {
            if (machCurve == null || reynoldsCurve == null) return false;
            var mach = machCurve.Curve.keys;
            if (mach.Length != 10 ||
                mach[0].time != 0f || mach[0].value != 1.2f || mach[0].outTangent != 0f ||
                mach[1].time != 0.3f || mach[1].value != 1.2f || mach[1].inTangent != 0f)
                return false;
            reynolds = reynoldsCurve;
            return true;
        }

        internal static bool TryEvaluate(float mach, float crossFlowReynolds, out float result)
        {
            result = 0f;
            if (!(mach >= 0f && mach <= 0.3f) || reynolds == null)
                return false;
            float coefficient = reynolds.Evaluate(crossFlowReynolds);
            result = ((coefficient - 1f) * 1f + 1f) * 1.2f;
            return true;
        }
    }
}
