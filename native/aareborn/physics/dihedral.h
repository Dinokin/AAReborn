// Jolt Physics (MIT), Copyright 2021 Jorrit Rouwe. See licenses/Jolt-LICENSE.txt.
#pragma once

#include "lanes.h"

namespace
{
    namespace bending
    {
        using namespace simd;

        constexpr unsigned corners = 4;

        struct alignas(32) packet
        {
            unsigned vertex[corners][width];
            float inverse_mass[corners][width];
            float angle[width];
            float compliance[width];
        };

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

        JPH_INLINE lane angle_error(lane cosine, lane orientation, lane rest)
        {
            // Match Jolt's ACosApproximate and signed angle wrapping, including the operation order.
            constexpr auto acos_slope = 0.175394f;
            auto zero = zero_lane();
            auto one = splat(1);
            auto pi = splat(JPH::JPH_PI);
            auto turn = splat(2 * JPH::JPH_PI);
            auto magnitude = minimum(clear_bits(splat(-0.f), cosine), one);
            auto slope = difference(splat(JPH::JPH_PI / 2), product_of(splat(acos_slope), magnitude));
            auto acute = product_of(square_root(difference(one, magnitude)), slope);
            auto angle = select(less(cosine, zero), difference(pi, acute), acute);
            auto sign = select(less(orientation, zero), splat(-1), one);
            auto error = difference(product_of(sign, angle), rest);
            auto negative = less(error, splat(-JPH::JPH_PI));

            return select(less(pi, error), difference(error, turn), select(negative, sum(error, turn), error));
        }

        void solve(particle* particles, const packet* packets, unsigned count, float inverse_step_squared)
        {
            constexpr auto minimum_edge = 1e-6f;
            constexpr auto minimum_normal_product = 1e-24f;
            constexpr auto minimum_denominator = 1e-12f;
            auto one = splat(1);
            auto zero = zero_lane();

            for (unsigned index = 0; index < count; ++index)
            {
                const auto& bends = packets[index];
                auto start = gather(particles, bends.vertex[0]);
                auto end = gather(particles, bends.vertex[1]);
                auto left = gather(particles, bends.vertex[2]);
                auto right = gather(particles, bends.vertex[3]);
                auto edge = subtract(end.xyz, start.xyz);
                auto length = square_root(dot(edge, edge));
                auto to_left = subtract(left.xyz, end.xyz);
                auto to_right = subtract(right.xyz, end.xyz);
                auto normal_left = cross(subtract(left.xyz, start.xyz), to_left);
                auto normal_right = cross(to_right, subtract(right.xyz, start.xyz));
                auto left_squared = dot(normal_left, normal_left);
                auto right_squared = dot(normal_right, normal_right);
                auto product = product_of(left_squared, right_squared);
                auto invalid = either(less(length, splat(minimum_edge)), less(product, splat(minimum_normal_product)));
                length = select(invalid, one, length);
                auto cosine = quotient(dot(normal_left, normal_right), square_root(select(invalid, one, product)));
                auto error = angle_error(cosine, dot(cross(normal_right, normal_left), edge), load_values(bends.angle));

                normal_left = divide(normal_left, select(invalid, one, left_squared));
                normal_right = divide(normal_right, select(invalid, one, right_squared));
                auto start_gradient = divide(add(scale(dot(to_left, edge), normal_left), scale(dot(to_right, edge), normal_right)), length);
                auto left_gradient = scale(length, normal_left);
                auto right_gradient = scale(length, normal_right);
                auto end_gradient = subtract(subtract(subtract({zero, zero, zero}, start_gradient), left_gradient), right_gradient);

                auto start_weight = load_values(bends.inverse_mass[0]);
                auto end_weight = load_values(bends.inverse_mass[1]);
                auto left_weight = load_values(bends.inverse_mass[2]);
                auto right_weight = load_values(bends.inverse_mass[3]);
                auto denominator = product_of(start_weight, dot(start_gradient, start_gradient));
                denominator = sum(denominator, product_of(end_weight, dot(end_gradient, end_gradient)));
                denominator = sum(denominator, product_of(left_weight, dot(left_gradient, left_gradient)));
                denominator = sum(denominator, product_of(right_weight, dot(right_gradient, right_gradient)));
                denominator = sum(denominator, product_of(load_values(bends.compliance), splat(inverse_step_squared)));
                auto skip = either(invalid, less(denominator, splat(minimum_denominator)));
                auto impulse = quotient(error, select(skip, one, denominator));

                correction {product_of(impulse, start_weight), skip}.apply(particles, bends.vertex[0], start, start_gradient);
                correction {product_of(impulse, end_weight), skip}.apply(particles, bends.vertex[1], end, end_gradient);
                correction {product_of(impulse, left_weight), skip}.apply(particles, bends.vertex[2], left, left_gradient);
                correction {product_of(impulse, right_weight), skip}.apply(particles, bends.vertex[3], right, right_gradient);
            }
        }
    }
}
