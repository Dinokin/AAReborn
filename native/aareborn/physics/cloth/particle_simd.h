// Jolt Physics (MIT), Copyright 2021 Jorrit Rouwe. See licenses/Jolt-LICENSE.txt.
#pragma once

#include "../../simd/lanes.h"

namespace
{
    namespace cloth_solver
    {
        using namespace simd;

        using particle = JPH::SoftBodyVertex;

        struct directions
        {
            lane x, y, z;
        };

        struct positions
        {
            directions xyz;
            lane w;
        };

        JPH_INLINE directions subtract(directions a, directions b)
        {
            return {difference(a.x, b.x), difference(a.y, b.y), difference(a.z, b.z)};
        }

        JPH_INLINE directions add(directions a, directions b)
        {
            return {sum(a.x, b.x), sum(a.y, b.y), sum(a.z, b.z)};
        }

        JPH_INLINE directions scale(lane factor, directions axis)
        {
            return {product_of(factor, axis.x), product_of(factor, axis.y), product_of(factor, axis.z)};
        }

        JPH_INLINE directions divide(directions axis, lane divisor)
        {
            return {quotient(axis.x, divisor), quotient(axis.y, divisor), quotient(axis.z, divisor)};
        }

        JPH_INLINE directions cross(directions a, directions b)
        {
            return subtract({product_of(a.y, b.z), product_of(a.z, b.x), product_of(a.x, b.y)}, {product_of(a.z, b.y), product_of(a.x, b.z), product_of(a.y, b.x)});
        }

        JPH_INLINE lane dot(directions a, directions b)
        {
            return sum(sum(product_of(a.x, b.x), product_of(a.y, b.y)), product_of(a.z, b.z));
        }

        #if defined(JPH_USE_NEON)
        JPH_INLINE positions transpose(lane first, lane second, lane third, lane fourth)
        {
            auto xy = vtrnq_f32(first, second);
            auto zw = vtrnq_f32(third, fourth);

            return {{vcombine_f32(vget_low_f32(xy.val[0]), vget_low_f32(zw.val[0])), vcombine_f32(vget_low_f32(xy.val[1]), vget_low_f32(zw.val[1])), vcombine_f32(vget_high_f32(xy.val[0]), vget_high_f32(zw.val[0]))}, vcombine_f32(vget_high_f32(xy.val[1]), vget_high_f32(zw.val[1]))};
        } JPH_INLINE positions gather(const particle* particles, const unsigned* indices)
        {
            return transpose(particles[indices[0]].mPosition.mValue, particles[indices[1]].mPosition.mValue, particles[indices[2]].mPosition.mValue, particles[indices[3]].mPosition.mValue);
        } JPH_INLINE void scatter(particle* particles, const unsigned* indices, positions corrected)
        {
            auto rows = transpose(corrected.xyz.x, corrected.xyz.y, corrected.xyz.z, corrected.w);
            particles[indices[0]].mPosition.mValue = rows.xyz.x;
            particles[indices[1]].mPosition.mValue = rows.xyz.y;
            particles[indices[2]].mPosition.mValue = rows.xyz.z;
            particles[indices[3]].mPosition.mValue = rows.w;
        }
        #else
        JPH_INLINE positions gather(const particle* particles, const unsigned* indices)
        {
            auto first = particles[indices[0]].mPosition.mValue;
            auto second = particles[indices[1]].mPosition.mValue;
            auto third = particles[indices[2]].mPosition.mValue;
            auto fourth = particles[indices[3]].mPosition.mValue;
            _MM_TRANSPOSE4_PS(first, second, third, fourth);
            auto fifth = particles[indices[4]].mPosition.mValue;
            auto sixth = particles[indices[5]].mPosition.mValue;
            auto seventh = particles[indices[6]].mPosition.mValue;
            auto eighth = particles[indices[7]].mPosition.mValue;
            _MM_TRANSPOSE4_PS(fifth, sixth, seventh, eighth);

            return {{_mm256_set_m128(fifth, first), _mm256_set_m128(sixth, second), _mm256_set_m128(seventh, third)}, _mm256_set_m128(eighth, fourth)};
        }

        template <int half>
        JPH_INLINE void scatter(particle* particles, const unsigned* indices, positions corrected)
        {
            auto x = _mm256_extractf128_ps(corrected.xyz.x, half);
            auto y = _mm256_extractf128_ps(corrected.xyz.y, half);
            auto z = _mm256_extractf128_ps(corrected.xyz.z, half);
            auto w = _mm256_extractf128_ps(corrected.w, half);
            _MM_TRANSPOSE4_PS(x, y, z, w);
            particles[indices[0]].mPosition.mValue = x;
            particles[indices[1]].mPosition.mValue = y;
            particles[indices[2]].mPosition.mValue = z;
            particles[indices[3]].mPosition.mValue = w;
        }

        #endif

        struct correction
        {
            lane multiplier, skip;

            JPH_INLINE void apply(particle* particles, const unsigned* indices, positions original, directions gradient) const
            {
                auto displacement = scale(multiplier, gradient);
                auto moved = subtract(original.xyz, displacement);
                // Cross products replicate Z into W, but the original position can have a distinct W.
                positions corrected {{select(skip, original.xyz.x, moved.x), select(skip, original.xyz.y, moved.y), select(skip, original.xyz.z, moved.z)}, select(skip, original.w, difference(original.w, displacement.z))};
                #if defined(JPH_USE_NEON)
                scatter(particles, indices, corrected);
                #else
                scatter<0>(particles, indices, corrected);
                // A repeated index across the midpoint means the entire upper half is padding.
                if (indices[width / 2 - 1] != indices[width / 2])
                    scatter<1>(particles, indices + width / 2, corrected);
                #endif
            }
        };
    }
}
