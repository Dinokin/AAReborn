// Jolt Physics (MIT), Copyright 2021 Jorrit Rouwe. See licenses/Jolt-LICENSE.txt.
#pragma once

#include "particle_simd.h"

namespace
{
    namespace cloth_solver
    {
        constexpr unsigned corners = 4;

        struct alignas(32) packet
        {
            unsigned vertex[corners][width];
            float inverse_mass[corners][width];
            float angle[width];
            float compliance[width];
        };

        JPH_INLINE lane angle_error(lane cosine, lane orientation, lane rest)
        {
            // Match Jolt's ACosApproximate and signed angle wrapping, including the operation order.
            constexpr auto acos_slope = 0.175394f;
            auto zero = zero_lane();
            auto one = splat(1);
            auto pi = splat(JPH::JPH_PI);
            auto turn = splat(2 * JPH::JPH_PI);
            auto sign_bit = splat(-0.f);
            auto magnitude = minimum(clear_bits(sign_bit, cosine), one);
            auto slope = difference(splat(JPH::JPH_PI / 2), product_of(splat(acos_slope), magnitude));
            auto acute = product_of(square_root(difference(one, magnitude)), slope);
            auto angle = select(less(cosine, zero), difference(pi, acute), acute);
            auto sign = select(less(orientation, zero), sign_bit, zero);
            auto error = difference(flip_bits(sign, angle), rest);
            auto negative = less(error, splat(-JPH::JPH_PI));

            return select(less(pi, error), difference(error, turn), select(negative, sum(error, turn), error));
        }

        void solve(particle* particles, const packet* __restrict packets, unsigned count, float inverse_step_squared)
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
                auto orientation = dot(cross(normal_right, normal_left), edge);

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
                auto error = angle_error(cosine, orientation, load_values(bends.angle));
                auto impulse = quotient(error, select(skip, one, denominator));

                correction {product_of(impulse, start_weight), skip}.apply(particles, bends.vertex[0], start, start_gradient);
                correction {product_of(impulse, end_weight), skip}.apply(particles, bends.vertex[1], end, end_gradient);
                correction {product_of(impulse, left_weight), skip}.apply(particles, bends.vertex[2], left, left_gradient);
                correction {product_of(impulse, right_weight), skip}.apply(particles, bends.vertex[3], right, right_gradient);
            }
        }
    }
}
