// Jolt Physics (MIT), Copyright 2021 Jorrit Rouwe. See licenses/Jolt-LICENSE.txt.
#pragma once

#include "dihedral.h"

namespace
{
    constexpr auto collider_count = 11;

    namespace bending
    {
        using tapered = JPH::TaperedCapsuleShape;

        struct plane_targets
        {
            std::vector<unsigned> indices;
            unsigned count = 0;

            void bind(const JPH::Array<particle>& vertices)
            {
                indices.reserve(vertices.size() + width - 1);
                for (unsigned index = 0; index < vertices.size(); ++index)
                {
                    if (vertices[index].mInvMass > 0)
                        indices.push_back(index);
                }

                count = static_cast<unsigned>(indices.size());
                if (count % width)
                    indices.resize(count + width - count % width, indices.back());
            }

            friend bool generate_planes(const plane_targets&, JPH::SoftBodyMotionProperties&, JPH::SoftBodyUpdateContext&);
        };

        struct capsule_plane
        {
            directions normal;
            lane constant;
            lane penetration;
        };

        struct capsule_frame
        {
            const JPH::Mat44* transform;
            JPH::Mat44 inverse;
            float top, bottom, top_radius, bottom_radius, sine, tangent;

            JPH_INLINE lane local_axis(directions point, unsigned axis) const
            {
                auto xy = sum(product_of(point.x, splat(inverse(axis, 0))), product_of(point.y, splat(inverse(axis, 1))));
                auto xyz = sum(xy, product_of(point.z, splat(inverse(axis, 2))));

                return sum(xyz, splat(inverse(axis, 3)));
            }

            JPH_INLINE capsule_plane evaluate(directions point) const
            {
                const auto zero = zero_lane();
                const auto one = splat(1.0f);
                directions local {local_axis(point, 0), local_axis(point, 1), local_axis(point, 2)};
                directions upper {local.x, difference(local.y, splat(top)), local.z};
                directions lower {local.x, difference(local.y, splat(bottom)), local.z};
                lane on_top, on_cap, cap_length;
                if (sine == 0)
                {
                    // Equal radii make the cap tests independent of distance.
                    on_top = greater_equal(upper.y, zero);
                    on_cap = either(on_top, less_equal(lower.y, zero));
                    directions cap {local.x, select(on_top, upper.y, lower.y), local.z};
                    cap_length = square_root(dot(cap, cap));
                }
                else
                {
                    auto slope = splat(sine);
                    cap_length = square_root(dot(upper, upper));
                    on_top = greater_equal(upper.y, product_of(slope, cap_length));
                    on_cap = on_top;
                    if (!all_lanes(on_top))
                    {
                        auto lower_length = square_root(dot(lower, lower));
                        on_cap = either(on_top, less_equal(lower.y, product_of(slope, lower_length)));
                        cap_length = select(on_top, cap_length, lower_length);
                    }
                }
                auto at_center = equal(cap_length, zero);
                auto cap_y = select(at_center, select(on_top, one, splat(-1.0f)), select(on_top, upper.y, lower.y));
                directions normal {select(at_center, zero, local.x), cap_y, select(at_center, zero, local.z)};
                auto length = select(at_center, one, cap_length);

                if (!all_lanes(on_cap))
                {
                    // Preserve Jolt's two normalizations and its X-axis fallback on the centerline.
                    auto radial_squared = sum(product_of(local.x, local.x), product_of(local.z, local.z));
                    auto on_axis = less_equal(radial_squared, splat(FLT_MIN));
                    auto radius = square_root(select(on_axis, one, radial_squared));
                    directions side {quotient(select(on_axis, one, local.x), radius), splat(tangent), quotient(select(on_axis, zero, local.z), radius)};
                    normal = {select(on_cap, normal.x, side.x), select(on_cap, cap_y, side.y), select(on_cap, normal.z, side.z)};
                    length = select(on_cap, length, square_root(dot(side, side)));
                }

                normal = divide(normal, length);
                auto center = select(on_top, splat(top), splat(bottom));
                auto surface = scale(select(on_top, splat(top_radius), splat(bottom_radius)), normal);
                surface.y = sum(center, surface.y);
                auto sign = splat(-0.0f);
                auto constant = flip_bits(sign, dot(normal, surface));

                return {normal, constant, flip_bits(sign, sum(dot(local, normal), constant))};
            }
        };

        struct contact_set
        {
            capsule_frame frames[collider_count];
            unsigned count;

            void apply(const plane_targets& targets, particle* vertices) const
            {
                for (unsigned start = 0; start < targets.count; start += width)
                {
                    const auto* indices = targets.indices.data() + start;
                    auto point = gather(vertices, indices).xyz;
                    auto best = frames[0].evaluate(point);
                    auto winner = zero_indices();
                    for (unsigned index = 1; index < count; ++index)
                    {
                        auto next = frames[index].evaluate(point);
                        // Equal penetration keeps the first collider in Jolt's traversal order.
                        auto closer = greater(next.penetration, best.penetration);
                        if (!any_lane(closer))
                            continue;

                        best.normal.x = select(closer, next.normal.x, best.normal.x);
                        best.normal.y = select(closer, next.normal.y, best.normal.y);
                        best.normal.z = select(closer, next.normal.z, best.normal.z);
                        best.constant = select(closer, next.constant, best.constant);
                        best.penetration = select(closer, next.penetration, best.penetration);
                        winner = update_index(winner, index, closer);
                    }

                    alignas(32) int selected[width];
                    alignas(32) float x[width], y[width], z[width], constant[width], depth[width];
                    store_indices(selected, winner);
                    store_values(x, best.normal.x);
                    store_values(y, best.normal.y);
                    store_values(z, best.normal.z);
                    store_values(constant, best.constant);
                    store_values(depth, best.penetration);
                    for (unsigned slot = 0; slot < std::min(width, targets.count - start); ++slot)
                    {
                        auto& vertex = vertices[indices[slot]];
                        vertex.mLargestPenetration = depth[slot];
                        vertex.mCollidingShapeIndex = selected[slot];
                        JPH::Plane plane(JPH::Vec3(x[slot], y[slot], z[slot]), constant[slot]);
                        vertex.mCollisionPlane = plane.GetTransformed(*frames[selected[slot]].transform);
                    }
                }
            }
        };

        // The private sheet world contains only single, unscaled, non-sensor colliders.
        // Read Jolt's stored slopes directly to avoid recomputing them with different rounding.
        template <auto Shapes, auto Start, auto Top, auto Bottom, auto Sine, auto Tangent>
        struct plane_adapter
        {
            friend bool generate_planes(const plane_targets& targets, JPH::SoftBodyMotionProperties& body, JPH::SoftBodyUpdateContext& context)
            {
                const auto& shapes = body.*Shapes;
                if (shapes.empty() || shapes.size() > collider_count)
                    return false;

                contact_set contacts;
                contacts.count = static_cast<unsigned>(shapes.size());
                for (unsigned index = 0; index < contacts.count; ++index)
                {
                    const auto& leaves = shapes[index].mShapes;
                    if (leaves.size() != 1)
                        return false;

                    const auto& leaf = leaves.front();
                    if (leaf.mShape->GetSubType() != JPH::EShapeSubType::TaperedCapsule || leaf.mScale != JPH::Vec3::sOne())
                        return false;

                    const auto& shape = static_cast<const tapered&>(*leaf.mShape);
                    contacts.frames[index] = {&leaf.mTransform, leaf.mTransform.InversedRotationTranslation(), shape.*Top, shape.*Bottom, shape.GetTopRadius(), shape.GetBottomRadius(), shape.*Sine, shape.*Tangent};
                }

                contacts.apply(targets, body.GetVertices().data());
                (body.*Start)(context);
                return true;
            }
        };

        template struct plane_adapter<&JPH::SoftBodyMotionProperties::mCollidingShapes, &JPH::SoftBodyMotionProperties::StartFirstIteration, &tapered::mTopCenter, &tapered::mBottomCenter, &tapered::mSinAlpha, &tapered::mTanAlpha>;
    }
}
