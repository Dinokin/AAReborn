#pragma once

#include "core/math/transform_3d.h"
#include "physics/lanes.h"

namespace
{
    namespace simd
    {
        struct rotation_arc
        {
            float magnitude, angle, sine;
        };

        struct rotation_weights
        {
            float first, last;
        };

        rotation_weights spherical_weights(float magnitude, float weight, rotation_arc* arc)
        {
            float angle, sine;
            if (arc && arc->sine != 0 && arc->magnitude == magnitude)
            {
                angle = arc->angle;
                sine = arc->sine;
            }
            else
            {
                angle = Math::acos(magnitude);
                sine = Math::sin(angle);
                if (arc)
                    *arc = {magnitude, angle, sine};
            }

            // Godot evaluates the first sine in double precision.
            return {static_cast<float>(Math::sin((1.0 - weight) * angle) / sine), Math::sin(weight * angle) / sine};
        }

        // Sparse history keeps each quaternion contiguous. Use its four components directly.
        Quaternion interpolate_rotation(const Quaternion& from, const Quaternion& to, float weight)
        {
            static_assert(sizeof(Quaternion) == 4 * sizeof(float));
            #if defined(__aarch64__) || defined(_M_ARM64)
            const auto first = vld1q_f32(&from.x); const auto last = vld1q_f32(&to.x); if (vminvq_u32(vceqq_f32(first, last)))
                return from;
            #else
            const auto first = _mm_loadu_ps(&from.x);
            const auto last = _mm_loadu_ps(&to.x);
            if (_mm_movemask_ps(_mm_cmpeq_ps(first, last)) == 0xf)
                return from;
            #endif

            const float cosine = from.dot(to);
            const float magnitude = Math::abs(cosine);
            auto weights = 1.f - magnitude > CMP_EPSILON ? spherical_weights(magnitude, weight, nullptr) : rotation_weights {1.f - weight, weight};
            if (cosine < 0)
                weights.last = -weights.last;

            Quaternion result;
            #if defined(__aarch64__) || defined(_M_ARM64)
            vst1q_f32(&result.x, vaddq_f32(vmulq_n_f32(first, weights.first), vmulq_n_f32(last, weights.last)));
            #else
            _mm_storeu_ps(&result.x, _mm_add_ps(_mm_mul_ps(first, _mm_set1_ps(weights.first)), _mm_mul_ps(last, _mm_set1_ps(weights.last))));
            #endif

            return result;
        }

        struct rotations
        {
            lane x, y, z, w;

            lane dot(const rotations& other) const
            {
                return sum(sum(sum(product_of(x, other.x), product_of(y, other.y)), product_of(z, other.z)), product_of(w, other.w));
            }

            rotations scaled(lane multiplier) const
            {
                return {product_of(x, multiplier), product_of(y, multiplier), product_of(z, multiplier), product_of(w, multiplier)};
            }

            rotations normalized() const
            {
                return scaled(quotient(splat(1), square_root(dot(*this))));
            }

            rotations interpolate(const rotations& other, lane fraction, rotation_arc* const* arcs) const
            {
                lane cosine = dot(other);
                lane opposite = less(cosine, zero_lane());
                lane magnitude = select(opposite, difference(zero_lane(), cosine), cosine);
                lane start = difference(splat(1), fraction);
                lane end = fraction;

                if (!all_lanes(less_equal(difference(splat(1), magnitude), splat(CMP_EPSILON))))
                {
                    column angles, first, last;
                    angles.write(magnitude);
                    first.write(start);
                    last.write(end);

                    for (unsigned i = 0; i < width; ++i)
                    {
                        if (1.f - angles.values[i] <= CMP_EPSILON)
                            continue;

                        const auto weights = spherical_weights(angles.values[i], last.values[i], arcs ? arcs[i] : nullptr);
                        first.values[i] = weights.first;
                        last.values[i] = weights.last;
                    }

                    start = first.read();
                    end = last.read();
                }

                rotations a = scaled(start);
                rotations b = other.scaled(select(opposite, difference(zero_lane(), end), end));

                return rotations {sum(a.x, b.x), sum(a.y, b.y), sum(a.z, b.z), sum(a.w, b.w)}.normalized();
            }
        };

        struct rotation_columns
        {
            column x, y, z, w;

            void set(unsigned index, const Quaternion& rotation)
            {
                x.values[index] = rotation.x;
                y.values[index] = rotation.y;
                z.values[index] = rotation.z;
                w.values[index] = rotation.w;
            }

            rotations read() const
            {
                return {x.read(), y.read(), z.read(), w.read()};
            }

            void write(const rotations& result)
            {
                x.write(result.x);
                y.write(result.y);
                z.write(result.z);
                w.write(result.w);
            }

            Quaternion get(unsigned index) const
            {
                return Quaternion(x.values[index], y.values[index], z.values[index], w.values[index]);
            }
        };

        struct endpoints : rotation_columns
        {
            column position[3], scale[3];

            void set(unsigned index, const Quaternion& rotation, const Vector3& origin, const Vector3& stretch)
            {
                rotation_columns::set(index, rotation);

                for (auto axis = 0; axis < 3; ++axis)
                {
                    position[axis].values[index] = origin[axis];
                    scale[axis].values[index] = stretch[axis];
                }
            }
        };

        lane lerp(lane a, lane b, lane weight)
        {
            return sum(a, product_of(difference(b, a), weight));
        }

        struct key_intervals
        {
            column starts, spans;

            void set(unsigned index, int first, int last)
            {
                starts.values[index] = static_cast<float>(first);
                spans.values[index] = static_cast<float>(last - first);
            }

            lane weights(float frame) const
            {
                const lane span = spans.read();
                const lane fixed = equal(span, zero_lane());
                const lane offset = difference(splat(frame), starts.read());
                const lane fraction = quotient(offset, select(fixed, splat(1), span));

                return select(fixed, zero_lane(), fraction);
            }
        };

        struct pose_packet
        {
            endpoints first, last;
            column weights;

            static void crossfade(Transform3D* poses, const Transform3D* incoming, float weight)
            {
                pose_packet packet;
                packet.weights.write(splat(weight));

                for (unsigned i = 0; i < width; ++i)
                {
                    const Transform3D& start = poses[i];
                    const Transform3D& end = incoming[i];
                    packet.first.set(i, start.basis.get_rotation_quaternion(), start.origin, start.basis.get_scale());
                    packet.last.set(i, end.basis.get_rotation_quaternion(), end.origin, end.basis.get_scale());
                }

                packet.evaluate(poses);
            }

            template <bool normalize_keys = false>
            void evaluate(Transform3D* poses, rotation_arc* const* arcs = nullptr) const
            {
                rotations start = first.read();
                rotations end = last.read();
                if constexpr (normalize_keys)
                {
                    start = start.normalized();
                    end = end.normalized();
                }

                lane weight = weights.read();
                rotations q = start.interpolate(end, weight, arcs);
                lane factor = quotient(splat(2), q.dot(q));
                rotations doubled = q.scaled(factor);
                lane xx = product_of(q.x, doubled.x);
                lane xy = product_of(q.x, doubled.y);
                lane xz = product_of(q.x, doubled.z);
                lane yy = product_of(q.y, doubled.y);
                lane yz = product_of(q.y, doubled.z);
                lane zz = product_of(q.z, doubled.z);
                lane wx = product_of(q.w, doubled.x);
                lane wy = product_of(q.w, doubled.y);
                lane wz = product_of(q.w, doubled.z);
                lane scale[3];
                column matrix[3][3], origin[3];

                for (auto axis = 0; axis < 3; ++axis)
                {
                    scale[axis] = lerp(first.scale[axis].read(), last.scale[axis].read(), weight);
                    origin[axis].write(lerp(first.position[axis].read(), last.position[axis].read(), weight));
                }

                matrix[0][0].write(product_of(difference(splat(1), sum(yy, zz)), scale[0]));
                matrix[0][1].write(product_of(difference(xy, wz), scale[1]));
                matrix[0][2].write(product_of(sum(xz, wy), scale[2]));
                matrix[1][0].write(product_of(sum(xy, wz), scale[0]));
                matrix[1][1].write(product_of(difference(splat(1), sum(xx, zz)), scale[1]));
                matrix[1][2].write(product_of(difference(yz, wx), scale[2]));
                matrix[2][0].write(product_of(difference(xz, wy), scale[0]));
                matrix[2][1].write(product_of(sum(yz, wx), scale[1]));
                matrix[2][2].write(product_of(difference(splat(1), sum(xx, yy)), scale[2]));

                for (unsigned i = 0; i < width; ++i)
                {
                    for (auto axis = 0; axis < 3; ++axis)
                    {
                        poses[i].basis[axis] = Vector3(matrix[axis][0].values[i], matrix[axis][1].values[i], matrix[axis][2].values[i]);
                        poses[i].origin[axis] = origin[axis].values[i];
                    }
                }
            }
        };
    }
}
