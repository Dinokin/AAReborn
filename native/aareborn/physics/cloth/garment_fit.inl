namespace cloth
{
    constexpr auto metres = .0875f;
    static_assert(collider_count == 2 * contacts_per_leg + 1);

    using point3 = fit_math::vector;
    using joint_matrix = fit_math::joint;

    struct surface_contact
    {
        point3 start;
        point3 end;
        float first_radius;
        float last_radius;
    };

    struct collider_fit
    {
        int bone;
        surface_contact shape;
    };

    struct collider_input
    {
        joint_matrix frame;
        int count;
    };

    point3 xyz(const Vector3& v)
    {
        return {v.x, v.y, v.z};
    }

    Vector3 vector(point3 v)
    {
        return {v.x, v.y, v.z};
    }

    joint_matrix transform(const Transform3D& source)
    {
        return {{xyz(source.basis[0]), xyz(source.basis[1]), xyz(source.basis[2])}, xyz(source.origin)};
    }

    int update_contacts(AACharacterRig& rig, const collider_input& input, const collider_fit* fit, surface_contact* output)
    {
        joint_matrix segment {};
        int last = -1;
        for (auto index = 0; index < input.count; ++index)
        {
            auto& binding = fit[index];
            if (index == 0 || binding.bone != last)
            {
                if (binding.bone < 0 || binding.bone >= rig.get_bone_count())
                    return 0;

                last = binding.bone;
                auto local = transform(rig.get_bone_global_pose(last));
                segment = {input.frame.basis * local.basis, input.frame.basis * local.origin + input.frame.origin};
            }

            auto& shape = binding.shape;
            output[index] = {segment.basis * shape.start + segment.origin, segment.basis * shape.end + segment.origin, shape.first_radius, shape.last_radius};
        }

        return 1;
    }

    point3 point(const Float3& p)
    {
        return {p.x, p.y, p.z};
    }

    Float3 packed(point3 p)
    {
        return {p.x, p.y, p.z};
    }

    float squared(point3 v)
    {
        return v.dot(v);
    }

    struct leg_joints
    {
        int hip, knee, foot;
    };

    struct section
    {
        point3 center;
        float radius, band;
        float radius_squared = 0;
    };

    struct spatial_bounds
    {
        point3 low, high;

        float distance_squared(point3 p) const
        {
            point3 nearest {std::clamp(p.x, low.x, high.x), std::clamp(p.y, low.y, high.y), std::clamp(p.z, low.z, high.z)};
            return squared(p - nearest);
        }

        void expand(point3 p)
        {
            low = {std::min(low.x, p.x), std::min(low.y, p.y), std::min(low.z, p.z)};
            high = {std::max(high.x, p.x), std::max(high.y, p.y), std::max(high.z, p.z)};
        }
    };

    struct body_samples
    {
        struct sample
        {
            point3 position;
            int bone;
        };

        std::vector<sample> visible, covered;

        template <size_t count>
        void fit_sections(int bone, point3 axis, std::array<section*, count> cuts) const
        {
            // Encounter rest poses can be seated or inverted. Slice across the limb, in its own skin group.
            size_t active = count;
            for (const auto* samples : {&visible, &covered})
            {
                for (const auto& vertex : *samples)
                {
                    if (vertex.bone != bone)
                        continue;

                    for (size_t i = 0; i < active; ++i)
                    {
                        auto& cut = *cuts[i];
                        auto delta = vertex.position - cut.center;
                        float along = delta.dot(axis);
                        if (std::abs(along) <= cut.band)
                            cut.radius_squared = std::max(cut.radius_squared, squared(delta) - along * along);
                    }
                }

                size_t remaining = 0;
                for (size_t i = 0; i < active; ++i)
                {
                    auto& cut = *cuts[i];
                    if (cut.radius_squared > 0)
                        cut.radius = std::sqrt(cut.radius_squared);
                    else
                        cuts[remaining++] = &cut;
                }

                if (!remaining)
                    return;

                active = remaining;
            }
        }

        surface_contact foot(point3 ankle, int bone, float length) const
        {
            point3 toe = ankle;
            float reach = 0;
            for (const auto& vertex : visible)
            {
                if (vertex.bone != bone)
                    continue;

                float distance = squared(vertex.position - ankle);
                if (distance > reach)
                {
                    reach = distance;
                    toe = vertex.position;
                }
            }

            float radius = length * .14f;
            auto end = ankle + (toe - ankle) * .8f;
            return {ankle, end, radius, radius};
        }

        struct leg_samples
        {
            point3 upper, knee, ankle;
        };

        void fit_leg(collider_fit* out, leg_joints joints, leg_samples leg) const
        {
            auto [upper,knee,ankle] = leg;
            float length = (upper - knee).length();
            float band = length * .09f;
            auto femur = (knee - upper).normalized();
            auto shin_axis = (ankle - knee).normalized();
            section thigh {upper + (knee - upper) * thigh_start, length * .21f, band};
            section lower {upper + (knee - upper) * thigh_end, length * .15f, band};
            section joint {knee, length * .13f, band};
            section calf {knee + (ankle - knee) * .32f, length * .13f, band};
            section shin {ankle, length * .09f, band * .5f};
            fit_sections(joints.hip, femur, std::array {&thigh, &lower});
            fit_sections(joints.knee, shin_axis, std::array {&joint, &calf, &shin});
            out[0] = {joints.hip, {thigh.center, lower.center, thigh.radius, lower.radius}};
            out[1] = {joints.hip, {lower.center, joint.center, lower.radius, joint.radius}};
            out[2] = {joints.knee, {joint.center, calf.center, joint.radius, calf.radius}};
            out[3] = {joints.knee, {calf.center, shin.center, calf.radius, shin.radius}};
            out[4] = {joints.foot, foot(ankle, joints.foot, length)};
        }

        surface_contact pelvis(point3 left, point3 right, point3 up, int waist) const
        {
            float span = (left - right).length();
            auto center = (left + right) * .5f;
            auto side = (left - right).normalized();
            auto forward = side.cross(up).normalized();
            float band = span * .24f;
            for (const auto* samples : {&visible, &covered})
            {
                spatial_bounds bounds {{FLT_MAX,FLT_MAX,FLT_MAX}, {-FLT_MAX, -FLT_MAX, -FLT_MAX}};
                for (const auto& vertex : *samples)
                {
                    auto delta = vertex.position - center;
                    if (vertex.bone == waist && std::abs(delta.dot(up)) <= band)
                        bounds.expand({delta.dot(side), 0, delta.dot(forward)});
                }

                if (bounds.high.z <= bounds.low.z)
                    continue;

                float radius = (bounds.high.z - bounds.low.z) * .5f;
                center = center + forward * ((bounds.high.z + bounds.low.z) * .5f);
                auto lateral = side * std::max(0.f, (bounds.high.x - bounds.low.x) * .5f - radius);
                return {center - lateral, center + lateral, radius, radius};
            }

            float radius = span * .55f;
            auto lateral = side * (radius * .75f);
            return {center - lateral, center + lateral, radius, radius};
        }
    };

    struct hip_envelope
    {
        static constexpr auto directions = 24, levels = 12;
        static constexpr auto band = .025f, clearance = .008f;

        static_assert(directions % simd::width == 0);

        struct axes
        {
            alignas(32) float x[directions], z[directions];

            simd::lane project(point3 p, int i) const
            {
                using namespace simd;
                return sum(product_of(splat(p.x), load_values(x + i)), product_of(splat(p.z), load_values(z + i)));
            }
        };

        struct gap
        {
            point3 point;
            float depth;
        };

        alignas(32) std::array<float, directions * levels> limits;
        float top;

        explicit hip_envelope(float pivot) : top(pivot + levels * band * .5f)
        {
            limits.fill(-std::numeric_limits<float>::infinity());
        }

        static const axes& normals()
        {
            static const auto support = []
            {
                axes result;
                constexpr auto tau = 6.283185307179586f;
                for (auto i = 0; i < directions; ++i)
                {
                    float angle = tau * i / directions;
                    result.x[i] = std::cos(angle);
                    result.z[i] = std::sin(angle);
                }

                return result;
            }();

            return support;
        }

        void sample(point3 p)
        {
            auto level = static_cast<int>(std::floor((top - p.y) / band));
            if (static_cast<unsigned>(level) >= levels)
                return;

            using namespace simd;
            const auto& support = normals();
            for (auto i = 0; i < directions; i += width)
            {
                auto* limit = limits.data() + level * directions + i;
                auto prior = load_values(limit);
                auto projected = sum(support.project(p, i), splat(clearance));
                store_values(limit, select(less(prior, projected), projected, prior));
            }
        }

        float distance(point3 p) const
        {
            auto level = static_cast<int>(std::floor((top - p.y) / band));
            if (static_cast<unsigned>(level) >= levels)
                return 0;

            using namespace simd;
            constexpr float infinity = std::numeric_limits<float>::infinity();
            auto nearest = splat(infinity);
            auto direction = point3 {p.x, 0, p.z}.normalized();
            const auto& support = normals();
            for (auto i = 0; i < directions; i += width)
            {
                auto gap = difference(load_values(limits.data() + level * directions + i), support.project(p, i));
                if (any_lane(less_equal(gap, zero_lane())))
                    return 0;

                auto alignment = support.project(direction, i);
                auto valid = greater(alignment, zero_lane());
                auto candidate = quotient(gap, select(valid, alignment, splat(1)));
                nearest = minimum(select(valid, candidate, splat(infinity)), nearest);
            }

            alignas(32) float depths[width];
            store_values(depths, nearest);
            float depth = depths[0];
            for (unsigned i = 1; i < width; ++i)
                depth = std::min(depth, depths[i]);

            return std::isfinite(depth) ? depth : 0;
        }

        void fit(std::vector<mesh_vertex>& vertices, std::vector<gap>& contacts) const
        {
            contacts.clear();
            for (auto& vertex : vertices)
            {
                if (!vertex.influence)
                    continue;

                auto p = point(vertex.point);
                float gap = distance(p);
                if (gap > 0)
                    contacts.push_back({p, gap});
            }

            if (contacts.empty())
                return;

            std::sort(contacts.begin(), contacts.end(), [](const gap& a, const gap& b)
            {
                return a.depth > b.depth;
            });
            constexpr size_t block_size = 16;
            std::vector<spatial_bounds> blocks;
            if (contacts.size() >= block_size * 2)
            {
                blocks.reserve((contacts.size() - 1) / block_size);
                for (size_t start = block_size; start < contacts.size(); start += block_size)
                {
                    auto& bounds = blocks.emplace_back(spatial_bounds {contacts[start].point, contacts[start].point});
                    auto end = std::min(start + block_size, contacts.size());
                    for (size_t i = start + 1; i < end; ++i)
                        bounds.expand(contacts[i].point);
                }
            }

            for (auto& vertex : vertices)
            {
                if (!vertex.influence)
                    continue;

                auto p = point(vertex.point);
                constexpr auto slope = .2f;
                float offset = 0;
                size_t end = blocks.empty() ? contacts.size() : block_size;
                for (size_t i = 0; i < contacts.size();)
                {
                    const auto& contact = contacts[i];
                    float difference = contact.depth - offset;
                    if (difference <= 0)
                        break;

                    if (i == end)
                    {
                        end += block_size;
                        if (blocks[i / block_size - 1].distance_squared(p) * (slope * slope) >= difference * difference)
                        {
                            i = end;
                            continue;
                        }
                    }

                    ++i;
                    float falloff = squared(p - contact.point) * (slope * slope);
                    if (falloff < difference * difference)
                        offset = contact.depth - std::sqrt(falloff);
                }

                if (offset > 0)
                    vertex.point = packed(p + point3 {p.x, 0, p.z}.normalized() * offset);
            }
        }
    };
}
