#include <cmath>
#include <emmintrin.h>
#include <limits>

struct Vertex { float x, y, z; };
struct Affine
{
    float m00, m01, m02, m03;
    float m10, m11, m12, m13;
    float m20, m21, m22, m23;
};

extern "C" __declspec(dllexport) int __cdecl KoeFarGeometryABI()
{
    return sizeof(Vertex) == 12 && sizeof(Affine) == 48 ? 0x46415231 : 0;
}

extern "C" __declspec(dllexport) int __cdecl KoeFarTransform(
    const Affine* matrix, const Vertex* input, Vertex* output, int count, Vertex* minimum, Vertex* maximum)
{
    if (!matrix || !input || !output || count <= 0 || !minimum || !maximum) return 0;
    // Unity Mono's MultiplyPoint3x4 retains double intermediates on the
    // reviewed x64 runtime. Round only when storing the final float vertices.
    const __m128d a = _mm_setr_pd(matrix->m00, matrix->m10);
    const __m128d b = _mm_setr_pd(matrix->m01, matrix->m11);
    const __m128d c = _mm_setr_pd(matrix->m02, matrix->m12);
    const __m128d d = _mm_setr_pd(matrix->m03, matrix->m13);
    __m128 low = _mm_set1_ps(std::numeric_limits<float>::infinity());
    __m128 high = _mm_set1_ps(-std::numeric_limits<float>::infinity());
    for (int i = 0; i < count; ++i)
    {
        const Vertex& vertex = input[i];
        __m128d xy = _mm_mul_pd(a, _mm_set1_pd(vertex.x));
        xy = _mm_add_pd(xy, _mm_mul_pd(b, _mm_set1_pd(vertex.y)));
        xy = _mm_add_pd(xy, _mm_mul_pd(c, _mm_set1_pd(vertex.z)));
        xy = _mm_add_pd(xy, d);
        const double z = (((double)matrix->m20 * vertex.x + (double)matrix->m21 * vertex.y)
                          + (double)matrix->m22 * vertex.z) + matrix->m23;
        float lanes[4];
        _mm_storeu_ps(lanes, _mm_cvtpd_ps(xy));
        lanes[2] = static_cast<float>(z);
        const float sum = static_cast<float>((double)lanes[0] + lanes[1] + lanes[2]);
        if (!std::isfinite(sum)) return 0;
        output[i] = {lanes[0], lanes[1], lanes[2]};
        __m128 value = _mm_setr_ps(lanes[0], lanes[1], lanes[2], 0.0f);
        low = _mm_min_ps(low, value);
        high = _mm_max_ps(high, value);
    }
    float lo[4], hi[4];
    _mm_storeu_ps(lo, low);
    _mm_storeu_ps(hi, high);
    *minimum = {lo[0], lo[1], lo[2]};
    *maximum = {hi[0], hi[1], hi[2]};
    return 1;
}
