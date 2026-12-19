#pragma once

#include "core/math/transform_3d.h"
#include "physics/lanes.h"
#include <cstring>

namespace aa
{
    // Treat translation as a fourth column. All four dot products keep Godot's addition order.
    inline Transform3D compose(const Transform3D& parent, const Transform3D& local)
    {
        static_assert(sizeof(Transform3D) == sizeof(float) * 12);
        Transform3D result;
        #if defined(__aarch64__) || defined(_M_ARM64)
        float32x4_t x = vsetq_lane_f32(local.origin.x, vld1q_f32(&local.basis[0].x), 3);
        float32x4_t y = vsetq_lane_f32(local.origin.y, vld1q_f32(&local.basis[1].x), 3);
        float32x4_t z = vsetq_lane_f32(local.origin.z, vld1q_f32(&local.basis[2].x), 3);

        for (int row = 0; row < 3; ++row)
        {
            const Vector3& axis = parent.basis[row];
            float32x4_t product = vaddq_f32(vaddq_f32(vmulq_n_f32(x, axis.x), vmulq_n_f32(y, axis.y)), vmulq_n_f32(z, axis.z));
            vst1_f32(&result.basis[row].x, vget_low_f32(product));
            result.basis[row].z = vgetq_lane_f32(product, 2);
            result.origin[row] = vgetq_lane_f32(product, 3) + parent.origin[row];
        }
        #else
        __m128 x = _mm_insert_ps(_mm_loadu_ps(&local.basis[0].x), _mm_load_ss(&local.origin.x), 0x30);
        __m128 y = _mm_insert_ps(_mm_loadu_ps(&local.basis[1].x), _mm_load_ss(&local.origin.y), 0x30);
        __m128 z = _mm_insert_ps(_mm_loadu_ps(&local.basis[2].x), _mm_load_ss(&local.origin.z), 0x30);
        __m256 rows = _mm256_set_m128(_mm_loadu_ps(&parent.basis[1].x), _mm_loadu_ps(&parent.basis[0].x));
        __m256 first = _mm256_mul_ps(_mm256_set_m128(x, x), _mm256_permute_ps(rows, 0x00));
        __m256 second = _mm256_mul_ps(_mm256_set_m128(y, y), _mm256_permute_ps(rows, 0x55));
        __m256 third = _mm256_mul_ps(_mm256_set_m128(z, z), _mm256_permute_ps(rows, 0xaa));
        __m256 pair = _mm256_add_ps(_mm256_add_ps(first, second), third);
        __m128 top = _mm256_castps256_ps128(pair);
        __m128 middle = _mm256_extractf128_ps(pair, 1);
        const auto& axis = parent.basis[2];
        __m128 bottom = _mm_add_ps(_mm_add_ps(_mm_mul_ps(x, _mm_set1_ps(axis.x)), _mm_mul_ps(y, _mm_set1_ps(axis.y))), _mm_mul_ps(z, _mm_set1_ps(axis.z)));
        _mm_storeu_ps(&result.basis[0].x, top);
        _mm_storeu_ps(&result.basis[1].x, middle);
        _mm_storeu_ps(&result.basis[2].x, bottom);
        __m128 translations = _mm_shuffle_ps(_mm_unpackhi_ps(top, middle), bottom, _MM_SHUFFLE(3, 3, 3, 2));
        __m128 origin = _mm_add_ps(translations, _mm_set_ps(0, parent.origin.z, parent.origin.y, parent.origin.x));
        std::memcpy(&result.origin, &origin, sizeof(Vector3));
        #endif

        return result;
    }
}
