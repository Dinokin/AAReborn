#pragma once

#if defined(JPH_USE_NEON)
#include <arm_neon.h>
#else
#include <immintrin.h>
#endif

namespace
{
    namespace bending
    {
        #if defined(JPH_USE_NEON)
        using lane = float32x4_t;
        using indices_lane = int32x4_t;
        constexpr unsigned width = sizeof(lane) / sizeof(float);

        JPH_INLINE lane sum(lane a, lane b)
        {
            return vaddq_f32(a, b);
        }

        JPH_INLINE lane difference(lane a, lane b)
        {
            return vsubq_f32(a, b);
        }

        JPH_INLINE lane product_of(lane a, lane b)
        {
            return vmulq_f32(a, b);
        }

        JPH_INLINE lane quotient(lane a, lane b)
        {
            return vdivq_f32(a, b);
        }

        JPH_INLINE lane either(lane a, lane b)
        {
            return vreinterpretq_f32_u32(vorrq_u32(vreinterpretq_u32_f32(a), vreinterpretq_u32_f32(b)));
        }

        JPH_INLINE lane flip_bits(lane a, lane b)
        {
            return vreinterpretq_f32_u32(veorq_u32(vreinterpretq_u32_f32(a), vreinterpretq_u32_f32(b)));
        }

        JPH_INLINE lane clear_bits(lane a, lane b)
        {
            return vreinterpretq_f32_u32(vbicq_u32(vreinterpretq_u32_f32(b), vreinterpretq_u32_f32(a)));
        }

        JPH_INLINE lane minimum(lane a, lane b)
        {
            return vbslq_f32(vcltq_f32(a, b), a, b);
        }

        JPH_INLINE lane splat(float a)
        {
            return vdupq_n_f32(a);
        }

        JPH_INLINE lane square_root(lane a)
        {
            return vsqrtq_f32(a);
        }

        JPH_INLINE lane load_values(const float* a)
        {
            return vld1q_f32(a);
        }

        JPH_INLINE lane zero_lane()
        {
            return vdupq_n_f32(0);
        }

        JPH_INLINE void store_values(float* a, lane b)
        {
            vst1q_f32(a, b);
        }

        JPH_INLINE indices_lane zero_indices()
        {
            return vdupq_n_s32(0);
        }

        JPH_INLINE lane less(lane a, lane b)
        {
            return vreinterpretq_f32_u32(vcltq_f32(a, b));
        }

        JPH_INLINE lane
        less_equal(lane a, lane b)
        {
            return vreinterpretq_f32_u32(vcleq_f32(a, b));
        }

        JPH_INLINE lane greater(lane a, lane b)
        {
            return vreinterpretq_f32_u32(vcgtq_f32(a, b));
        }

        JPH_INLINE lane greater_equal(lane a, lane b)
        {
            return vreinterpretq_f32_u32(vcgeq_f32(a, b));
        }

        JPH_INLINE lane equal(lane a, lane b)
        {
            return vreinterpretq_f32_u32(vceqq_f32(a, b));
        }

        JPH_INLINE lane select(lane mask, lane yes, lane no)
        {
            return vbslq_f32(vreinterpretq_u32_f32(mask), yes, no);
        }

        JPH_INLINE bool all_lanes(lane mask)
        {
            return vminvq_u32(vreinterpretq_u32_f32(mask)) == UINT32_MAX;
        }

        JPH_INLINE indices_lane update_index(indices_lane previous, unsigned index, lane mask)
        {
            return vbslq_s32(vreinterpretq_u32_f32(mask), vdupq_n_s32(index), previous);
        }

        JPH_INLINE void store_indices(int* output, indices_lane selected)
        {
            vst1q_s32(output, selected);
        }
        #else
        using lane = __m256;
        using indices_lane = __m256i;
        constexpr unsigned width = sizeof(lane) / sizeof(float);

        JPH_INLINE lane sum(lane a, lane b)
        {
            return _mm256_add_ps(a, b);
        }

        JPH_INLINE lane difference(lane a, lane b)
        {
            return _mm256_sub_ps(a, b);
        }

        JPH_INLINE lane product_of(lane a, lane b)
        {
            return _mm256_mul_ps(a, b);
        }

        JPH_INLINE lane quotient(lane a, lane b)
        {
            return _mm256_div_ps(a, b);
        }

        JPH_INLINE lane either(lane a, lane b)
        {
            return _mm256_or_ps(a, b);
        }

        JPH_INLINE lane flip_bits(lane a, lane b)
        {
            return _mm256_xor_ps(a, b);
        }

        JPH_INLINE lane clear_bits(lane a, lane b)
        {
            return _mm256_andnot_ps(a, b);
        }

        JPH_INLINE lane minimum(lane a, lane b)
        {
            return _mm256_min_ps(a, b);
        }

        JPH_INLINE lane splat(float a)
        {
            return _mm256_set1_ps(a);
        }

        JPH_INLINE lane square_root(lane a)
        {
            return _mm256_sqrt_ps(a);
        }

        JPH_INLINE lane load_values(const float* a)
        {
            return _mm256_load_ps(a);
        }

        JPH_INLINE lane zero_lane()
        {
            return _mm256_setzero_ps();
        }

        JPH_INLINE void store_values(float* a, lane b)
        {
            _mm256_store_ps(a, b);
        }

        JPH_INLINE indices_lane zero_indices()
        {
            return _mm256_setzero_si256();
        }

        JPH_INLINE lane less(lane a, lane b)
        {
            return _mm256_cmp_ps(a, b, _CMP_LT_OQ);
        }

        JPH_INLINE lane less_equal(lane a, lane b)
        {
            return _mm256_cmp_ps(a, b, _CMP_LE_OQ);
        }

        JPH_INLINE lane greater(lane a, lane b)
        {
            return _mm256_cmp_ps(a, b, _CMP_GT_OQ);
        }

        JPH_INLINE lane greater_equal(lane a, lane b)
        {
            return _mm256_cmp_ps(a, b, _CMP_GE_OQ);
        }

        JPH_INLINE lane equal(lane a, lane b)
        {
            return _mm256_cmp_ps(a, b, _CMP_EQ_OQ);
        }

        JPH_INLINE lane select(lane mask, lane yes, lane no)
        {
            return _mm256_blendv_ps(no, yes, mask);
        }

        JPH_INLINE bool all_lanes(lane mask)
        {
            return _mm256_movemask_ps(mask) == (1 << width) - 1;
        }

        JPH_INLINE indices_lane update_index(indices_lane previous, unsigned index, lane mask)
        {
            return _mm256_blendv_epi8(previous, _mm256_set1_epi32(index), _mm256_castps_si256(mask));
        }

        JPH_INLINE void store_indices(int* output, indices_lane selected)
        {
            _mm256_store_si256(reinterpret_cast<__m256i*>(output), selected);
        }
        #endif
    }
}