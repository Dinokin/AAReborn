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

                // Keep Godot's spherical weights, including its double precision first sine.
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

                        rotation_arc* arc = arcs ? arcs[i] : nullptr;
                        float omega, denominator;
                        if (arc && arc->sine != 0 && arc->magnitude == angles.values[i])
                        {
                            omega = arc->angle;
                            denominator = arc->sine;
                        }
                        else
                        {
                            omega = Math::acos(angles.values[i]);
                            denominator = Math::sin(omega);
                            if (arc)
                                *arc = {angles.values[i], omega, denominator};
                        }
                        float weight = last.values[i];
                        first.values[i] = float(Math::sin((1.0 - weight) * omega) / denominator);
                        last.values[i] = Math::sin(weight * omega) / denominator;
                    }

                    start = first.read();
                    end = last.read();
                }

                rotations a = scaled(start);
                rotations b = other.scaled(select(opposite, difference(zero_lane(), end), end));

                return rotations{sum(a.x, b.x), sum(a.y, b.y), sum(a.z, b.z), sum(a.w, b.w)}.normalized();
            }
        };

        struct endpoints
        {
            column x, y, z, w;
            column position[3], scale[3];

            void set(unsigned index, const Quaternion& rotation, const Vector3& origin, const Vector3& stretch)
            {
                x.values[index] = rotation.x;
                y.values[index] = rotation.y;
                z.values[index] = rotation.z;
                w.values[index] = rotation.w;

                for (int axis = 0; axis < 3; ++axis)
                {
                    position[axis].values[index] = origin[axis];
                    scale[axis].values[index] = stretch[axis];
                }
            }

            rotations read() const { return {x.read(), y.read(), z.read(), w.read()}; }
        };

        inline lane lerp(lane a, lane b, lane weight)
        {
            return sum(a, product_of(difference(b, a), weight));
        }

        struct key_intervals
        {
            column starts, spans;

            void set(unsigned index, int first, int last)
            {
                starts.values[index] = float(first);
                spans.values[index] = float(last - first);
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

            template<bool normalize_keys = false>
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

                for (int axis = 0; axis < 3; ++axis)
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
                    for (int axis = 0; axis < 3; ++axis)
                    {
                        poses[i].basis[axis] = Vector3(matrix[axis][0].values[i], matrix[axis][1].values[i], matrix[axis][2].values[i]);
                        poses[i].origin[axis] = origin[axis].values[i];
                    }
                }
            }
        };
    }
}
