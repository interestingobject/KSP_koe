#include <emmintrin.h>
#include <cmath>
#include <cfloat>

namespace {
struct Snapshot {
    float matrix[16], center[3], size[3];
    double area, taper, depth;
};

struct Bounds {
    double minX, minZ, maxX, maxZ, minDepth, maxDepth;
};

struct Result {
    Bounds bounds;
    float center[3];
    double centroid, radius;
};

static_assert(sizeof(Snapshot) == 112 && sizeof(Result) == 80, "Unexpected managed layout");
using Pair = __m128d;

Pair Scale(Pair values, double scalar) {
    return _mm_mul_pd(values, _mm_set1_pd(scalar));
}

Pair SumThree(Pair x, Pair y, Pair z) {
    return _mm_add_pd(_mm_add_pd(x, y), z);
}

Pair Coordinate(Pair x, Pair y, Pair z, const float* matrix, int row) {
    Pair transformed = SumThree(Scale(x, matrix[row]), Scale(y, matrix[row + 4]), Scale(z, matrix[row + 8]));
    return _mm_add_pd(transformed, _mm_set1_pd(matrix[row + 12]));
}

bool Finite(Pair values) {
    const Pair low = _mm_set1_pd(-DBL_MAX), high = _mm_set1_pd(DBL_MAX);
    return _mm_movemask_pd(_mm_and_pd(_mm_cmpge_pd(values, low), _mm_cmple_pd(values, high))) == 3;
}

bool ProjectBounds(const Snapshot& input, const double* axis, const double* plane, Bounds& result) {
    const double dx = double(input.size[0]) * .5;
    const double dy = double(input.size[1]) * .5;
    const double dz = double(input.size[2]) * .5;
    const double xl = double(input.center[0]) - dx, xh = double(input.center[0]) + dx;
    const double yl = double(input.center[1]) - dy, yh = double(input.center[1]) + dy;
    const double zl = double(input.center[2]) - dz, zh = double(input.center[2]) + dz;

    // Preserve the selected game's managed corner order, including equal values and signed zero.
#ifdef KOE_RETOOLED_PROJECTION
    const Pair x[4] = { _mm_setr_pd(xl, xh), _mm_setr_pd(xl, xh), _mm_setr_pd(xl, xh), _mm_setr_pd(xl, xh) };
    const Pair y[4] = { _mm_set1_pd(yl), _mm_set1_pd(yh), _mm_set1_pd(yl), _mm_set1_pd(yh) };
    const Pair z[4] = { _mm_set1_pd(zl), _mm_set1_pd(zl), _mm_set1_pd(zh), _mm_set1_pd(zh) };
#else
    const Pair x[4] = { _mm_setr_pd(xl, xh), _mm_setr_pd(xl, xl), _mm_setr_pd(xh, xl), _mm_setr_pd(xh, xh) };
    const Pair y[4] = { _mm_setr_pd(yl, yh), _mm_setr_pd(yl, yh), _mm_setr_pd(yl, yh), _mm_setr_pd(yl, yh) };
    const Pair z[4] = { _mm_setr_pd(zl, zh), _mm_setr_pd(zh, zl), _mm_setr_pd(zl, zh), _mm_setr_pd(zh, zl) };
#endif
    Bounds bounds{ DBL_MAX, DBL_MAX, -DBL_MAX, -DBL_MAX, DBL_MAX, -DBL_MAX };

    for (int group = 0; group < 4; ++group) {
        Pair wx = Coordinate(x[group], y[group], z[group], input.matrix, 0);
        Pair wy = Coordinate(x[group], y[group], z[group], input.matrix, 1);
        Pair wz = Coordinate(x[group], y[group], z[group], input.matrix, 2);
        Pair depth = SumThree(Scale(wx, axis[0]), Scale(wy, axis[1]), Scale(wz, axis[2]));
        Pair rx = SumThree(Scale(wx, plane[0]), Scale(wy, plane[1]), Scale(wz, plane[2]));
        Pair rz = SumThree(Scale(wx, plane[3]), Scale(wy, plane[4]), Scale(wz, plane[5]));
        if (!Finite(depth) || !Finite(rx) || !Finite(rz)) return false;

        double depths[2], xx[2], zz[2];
        _mm_storeu_pd(depths, depth);
        _mm_storeu_pd(xx, rx);
        _mm_storeu_pd(zz, rz);
        for (int lane = 0; lane < 2; ++lane) {
            if (depths[lane] < bounds.minDepth) bounds.minDepth = depths[lane];
            if (depths[lane] > bounds.maxDepth) bounds.maxDepth = depths[lane];
            bounds.minX = bounds.minX < xx[lane] ? bounds.minX : xx[lane];
            bounds.maxX = bounds.maxX > xx[lane] ? bounds.maxX : xx[lane];
            bounds.minZ = bounds.minZ < zz[lane] ? bounds.minZ : zz[lane];
            bounds.maxZ = bounds.maxZ > zz[lane] ? bounds.maxZ : zz[lane];
        }
    }
    result = bounds;
    return true;
}
}

extern "C" __declspec(dllexport) int koe_project_full(const Snapshot* snapshots, Result* output, int count,
                                                      const double* axis, const double* plane) {
    for (int i = 0; i < count; ++i) {
        const Snapshot& input = snapshots[i];
        Result result{};
        if (!ProjectBounds(input, axis, plane, result.bounds) || !std::isfinite(input.area) || input.area < 0.0)
            return 0;

        double anchor[3];
        for (int row = 0; row < 3; ++row) {
            anchor[row] = (double(input.matrix[row]) * input.center[0] + double(input.matrix[row + 4]) * input.center[1]) +
                double(input.matrix[row + 8]) * input.center[2] + input.matrix[row + 12];
        }
        result.centroid = (anchor[0] * axis[0] + anchor[1] * axis[1]) + anchor[2] * axis[2];
        for (int row = 0; row < 3; ++row)
            result.center[row] = float(anchor[row] - result.centroid * axis[row]);
        result.radius = std::sqrt(input.area / 3.14159265358979323846);
        if (!std::isfinite(result.centroid) || !std::isfinite(result.radius) ||
            !std::isfinite(result.center[0]) || !std::isfinite(result.center[1]) || !std::isfinite(result.center[2]))
            return 0;
        output[i] = result;
    }
    return 1;
}
