#pragma once

namespace hair
{
    constexpr auto units = .0875f;
    constexpr auto minimum_span = .005f;
    constexpr auto minimum_width = .009f;
    constexpr auto maximum_delta = .1;
    constexpr auto scalp_count = 3;

    float world_scale(float scale) { return units / scale; }

    bool can_advance(uint64_t previous, uint64_t current, double seconds) { return previous != current && seconds > 0; }

    float squared(point3 v) { return v.dot(v); }

    bool reset_required(point3 previous, point3 position, double seconds) { return seconds > maximum_delta || squared(previous - position) > .25f; }

    float radius_from(const std::vector<point3>& samples, point3 start, point3 end, float radius)
    {
        point3 axis = end - start;
        float length = squared(axis);
        if (length == 0 || radius <= 0)
            return radius;

        int bins[32] {};
        auto count = 0;
        for (point3 point : samples)
        {
            float fraction = (point - start).dot(axis) / length;
            if (fraction < 0 || fraction > 1)
                continue;

            float radial = (point - (start + axis * fraction)).length() / radius;
            if (radial < .65f || radial > 1.25f)
                continue;

            ++bins[static_cast<int>(radial * 24)];
            ++count;
        }

        if (count >= 12)
        {
            int remaining = count * 3 / 5;
            for (auto i = 0; i < 32; ++i)
            {
                remaining -= bins[i];
                if (remaining <= 0)
                    return radius * std::clamp((i + .5f) / 24, .86f, 1.13f);
            }
        }

        return radius;
    }

    struct joint
    {
        point3 point {};
        point3 sum {};
        float weight = 0;
        float spread = 0;
        int parent = -1;
        int child = -1;
        bool movable = false;

        void include(point3 position, float amount)
        {
            sum = sum + position * amount;
            weight += amount;
            spread += squared(position) * amount;
        }
    };

    void link_children(std::vector<joint>& joints)
    {
        for (auto bone = 1; bone < static_cast<int>(joints.size()); ++bone)
        {
            auto& joint = joints[bone];
            if (joint.parent >= 0 && joint.movable)
            {
                int& child = joints[joint.parent].child;
                child = child == -1 ? bone : -2;
            }
        }
    }

    struct pivot
    {
        int bone, start, end;
        point3 direction;
        bool root;
    };

    struct strip
    {
        std::vector<point3> centers;
        int first;
    };

    struct spatial_bounds
    {
        point3 low, size {};

        explicit spatial_bounds(point3 point) : low(point) {}

        void expand(point3 point)
        {
            point3 high = low + size;
            low = {std::min(low.x, point.x), std::min(low.y, point.y), std::min(low.z, point.z)};
            size = point3 {std::max(high.x, point.x), std::max(high.y, point.y), std::max(high.z, point.z)} - low;
        }
    };

    struct hair_guides
    {
        std::array<surface_contact, scalp_count> scalp {};
        std::vector<surface_particle> particles;
        std::vector<uint32_t> triangles;

        void add(point3 point, float freedom) { particles.push_back({{point.x, point.y, point.z}, freedom}); }

        int ribbon(std::vector<point3>& path, float width)
        {
            constexpr auto minimum_length = .035f;
            constexpr auto short_lock = .12f;
            constexpr auto long_lock = .35f;
            constexpr auto short_travel = .75f;
            constexpr auto long_travel = .95f;
            constexpr auto root_release = .45f;
            constexpr float width_resistance = 4;

            // Project only collision guides. The authored bind pose stays unchanged.
            float length = 0;
            for (size_t i = 0; i < path.size(); ++i)
            {
                auto& point = path[i];
                for (auto& shape : scalp)
                {
                    point3 axis = shape.end - shape.start;
                    if (squared(axis) == 0)
                        continue;

                    point3 center = shape.start + axis * std::clamp((point - shape.start).dot(axis) / squared(axis), 0.f, 1.f);
                    float clearance = shape.first_radius + .004f + width * .55f;
                    if (squared(point - center) < clearance * clearance)
                        point = center + (point - center).normalized() * clearance;
                }

                if (i > 0)
                {
                    float span = squared(point - path[i - 1]);
                    if (span < minimum_span * minimum_span)
                        return -1;

                    length += std::sqrt(span);
                }
            }

            if (length < minimum_length)
                return -1;

            constexpr point3 right {1, 0, 0};
            constexpr point3 up {0, 1, 0};
            constexpr point3 forward {0, 0, -1};
            point3 direction = (path[1] - path[0]).normalized();
            point3 across = std::abs(direction.x) > .9f ? forward : right;
            across = (across - direction * across.dot(direction)).normalized();
            point3 lead = path[0] - direction * std::max(2 * width, minimum_length);
            add(lead - across * width, 0);
            add(lead + across * width, 0);
            auto first = static_cast<int>(particles.size());
            float distance = 0;
            float x = std::clamp((length - short_lock) / (long_lock - short_lock), 0.f, 1.f);
            float flow = x * x * (3 - 2 * x);
            float travel = short_travel + (long_travel - short_travel) * flow;
            float effective_length = length + width_resistance * width;
            float release = root_release + (1 - root_release) * flow;
            for (size_t i = 0; i < path.size(); ++i)
            {
                if (i > 0)
                    distance += (path[i] - path[i - 1]).length();

                point3 tangent = (path[std::min(i + 1, path.size() - 1)] - path[i == 0 ? 0 : i - 1]).normalized();
                point3 projected = across - tangent * across.dot(tangent);
                across = squared(projected) < .001f ? tangent.cross(std::abs(tangent.y) < .9f ? up : right).normalized() : projected.normalized();
                float limit = distance / effective_length;
                float freedom = distance * travel * (limit + (1 - limit) * release);
                auto index = static_cast<uint32_t>(particles.size());
                // A narrow attachment lets the lock pivot sideways like a joint instead of a pinned cloth edge.
                constexpr float root_width = .001f;
                float half_width = i == 0 ? root_width : width;
                add(path[i] - across * half_width, freedom);
                add(path[i] + across * half_width, freedom);
                triangles.insert(triangles.end(), {index - 2, index - 1, index, index, index - 1, index + 1});
            }

            return first;
        }

        std::vector<pivot> locks(const std::vector<joint>& joints)
        {
            constexpr auto minimum_tip_fraction = .25f;
            constexpr auto maximum_fitted_width = .025f;
            constexpr auto maximum_rigged_width = .010f;
            constexpr auto maximum_rigged_span = .07f;
            std::vector<pivot> offsets;
            std::vector<point3> path, ribbon_path;
            std::vector<int> pivots, chain;

            for (auto root = 1; root < static_cast<int>(joints.size()); ++root)
            {
                const auto& joint = joints[root];
                if (!joint.movable || joint.child < 0)
                    continue;

                int parent = joint.parent;
                if (parent >= 0 && joints[parent].movable && joints[parent].child == root)
                    continue;

                path.clear();
                chain.clear();
                float width = 0;
                auto samples = 0;
                for (int bone = root; bone >= 0; bone = joints[bone].child)
                {
                    const auto& fit = joints[bone];
                    if (!path.empty() && squared(fit.point - path.back()) < minimum_span * minimum_span)
                        continue;

                    if (fit.weight > 0)
                    {
                        point3 center = fit.sum / fit.weight;
                        width += std::sqrt(std::max(0.f, fit.spread / fit.weight - squared(center)));
                        ++samples;
                    }

                    path.push_back(fit.point);
                    chain.push_back(bone);
                }

                while (!chain.empty() && joints[chain.back()].weight == 0)
                {
                    chain.pop_back();
                    path.pop_back();
                }
                if (!samples || chain.size() < 2)
                    continue;

                point3 last = path.back() - path[path.size() - 2];
                const auto& tip = joints[chain.back()];
                float last_length = last.length();
                point3 direction = last / last_length;
                float end = (tip.sum / tip.weight - path.back()).dot(direction);
                if (end < std::max(minimum_span, last_length * minimum_tip_fraction))
                    chain.pop_back();
                else
                    path.push_back(path.back() + direction * std::min(end, last_length));

                ribbon_path.clear();
                pivots.clear();
                ribbon_path.push_back(path.front());
                pivots.push_back(0);
                for (size_t i = 1; i < path.size(); ++i)
                {
                    point3 start = path[i - 1];
                    point3 segment = path[i] - start;
                    auto spans = static_cast<int>(std::ceil(segment.length() / maximum_rigged_span));
                    for (auto split = 1; split < spans; ++split)
                        ribbon_path.push_back(start + segment * (static_cast<float>(split) / spans));

                    pivots.push_back(static_cast<int>(ribbon_path.size()));
                    ribbon_path.push_back(path[i]);
                }

                float fitted_width = std::clamp(width / samples * .55f, minimum_width, maximum_fitted_width);
                int first = ribbon(ribbon_path, std::min(fitted_width, maximum_rigged_width));
                if (first < 0)
                {
                    first = ribbon(path, fitted_width);
                    if (first < 0)
                        continue;

                    ribbon_path = path;
                    for (auto i = 0; i < static_cast<int>(pivots.size()); ++i)
                        pivots[i] = i;
                }

                for (size_t i = 0; i < chain.size(); ++i)
                {
                    int start = pivots[i], finish = pivots[i + 1];
                    offsets.push_back({chain[i], first + start * 2, first + finish * 2, (ribbon_path[finish] - ribbon_path[start]).normalized(), i == 0});
                }
            }

            return offsets;
        }

        struct strip_input
        {
            const std::vector<point3>& points;
            const std::vector<float>& distances;
            const std::vector<int>& vertices;
            float length, width;
        };

        void bind_strip(const strip_input& input, std::vector<strip>& guides, std::vector<hair_weight>& weights)
        {
            constexpr auto segment = .065f;
            constexpr auto max_steps = 16;
            constexpr auto separation = .04f;
            constexpr auto maximum_width = .012f;
            int steps = std::clamp(static_cast<int>(std::nearbyint(input.length / segment)), 3, max_steps);
            point3 centers[max_steps + 1] {};
            float counts[max_steps + 1] {};
            for (int vertex : input.vertices)
            {
                float along = input.distances[vertex] / input.length * steps;
                int start = std::min(static_cast<int>(along), steps - 1);
                float fraction = along - start;
                centers[start] = centers[start] + input.points[vertex] * (1 - fraction);
                centers[start + 1] = centers[start + 1] + input.points[vertex] * fraction;
                counts[start] += 1 - fraction;
                counts[start + 1] += fraction;
            }

            float arc[max_steps + 1] {};
            for (auto i = 0; i <= steps; ++i)
            {
                if (counts[i] == 0)
                    return;

                centers[i] = centers[i] / counts[i];
                if (i > 0)
                {
                    float distance = (centers[i] - centers[i - 1]).length();
                    if (distance < minimum_span)
                        return;

                    arc[i] = arc[i - 1] + distance;
                }
            }

            float spacing = arc[steps] / steps;
            std::vector<point3> uniform(steps + 1);
            uniform.front() = centers[0];
            uniform.back() = centers[steps];
            auto index = 1;
            for (auto i = 1; i < steps; ++i)
            {
                float target = i * spacing;
                while (arc[index] < target)
                    ++index;

                float fraction = (target - arc[index - 1]) / (arc[index] - arc[index - 1]);
                uniform[i] = centers[index - 1] + (centers[index] - centers[index - 1]) * fraction;
            }

            // Layered strips on the same lock must follow the same guide.
            int first = -1;
            for (const auto& guide : guides)
            {
                if (guide.centers.size() != uniform.size())
                    continue;

                auto match = 0;
                while (match <= steps && squared(guide.centers[match] - uniform[match]) < separation * separation)
                    ++match;

                if (match > steps)
                {
                    first = guide.first;
                    break;
                }
            }

            if (first < 0)
            {
                auto projected = uniform;
                first = ribbon(projected, std::clamp(input.width * .3f, minimum_width, maximum_width));
                if (first < 0)
                    return;

                guides.push_back({std::move(uniform), first});
            }

            for (int vertex : input.vertices)
            {
                float along = input.distances[vertex] / input.length * steps;
                int start = std::min(static_cast<int>(along), steps - 1);
                float coordinate = (arc[start] + (arc[start + 1] - arc[start]) * (along - start)) / spacing;
                int section = std::min(static_cast<int>(coordinate), steps - 1);
                weights[vertex] = {first / 2 + section, coordinate - section};
            }
        }

        std::vector<hair_weight> generate(const std::vector<point3>& points, const int32_t* indices, int count)
        {
            constexpr auto minimum_drop = .13f;
            if (points.empty() || count == 0 || count % 3 != 0)
                return {};

            spatial_bounds bounds(points.front());
            for (point3 point : points)
                bounds.expand(point);

            if (bounds.low.y + bounds.size.y < 0 || bounds.low.y > -minimum_drop)
                return {};

            std::vector<std::vector<int>> neighbors(points.size());
            std::vector<float> distances(points.size(), std::numeric_limits<float>::infinity());
            struct visit
            {
                int vertex;
                float distance;

                bool operator<(const visit& other) const { return distance > other.distance; }
            };
            std::priority_queue<visit> queue;

            // Seed directed triangle edges crossing below the neck. Ignore disconnected ornaments.
            for (auto i = 0; i < count; ++i)
            {
                int a = indices[i], b = indices[i % 3 == 2 ? i - 2 : i + 1];
                if (points[a].y >= 0 && points[b].y < 0 && distances[a] > 0)
                {
                    distances[a] = 0;
                    queue.push({a, 0});
                }

                neighbors[a].push_back(b);
                neighbors[b].push_back(a);
            }

            while (!queue.empty())
            {
                auto visit = queue.top();
                queue.pop();
                if (visit.distance > distances[visit.vertex])
                    continue;

                for (int next : neighbors[visit.vertex])
                {
                    float distance = visit.distance + (points[visit.vertex] - points[next]).length();
                    if (points[next].y >= 0 || distance >= distances[next])
                        continue;

                    distances[next] = distance;
                    queue.push({next, distance});
                }
            }

            size_t before = particles.size();
            std::vector<hair_weight> weights(points.size(), hair_weight {-1, 0});
            std::vector<strip> guides;
            std::vector<int> strip;
            std::vector<uint8_t> visited(points.size());
            for (auto root = 0; root < static_cast<int>(points.size()); ++root)
            {
                if (visited[root] || distances[root] != 0)
                    continue;

                strip.clear();
                strip.push_back(root);
                visited[root] = true;
                float length = 0;
                spatial_bounds extent(points[root]);
                for (size_t i = 0; i < strip.size(); ++i)
                {
                    int index = strip[i];
                    length = std::max(length, distances[index]);
                    extent.expand(points[index]);
                    for (int next : neighbors[index])
                    {
                        if (visited[next] || !std::isfinite(distances[next]))
                            continue;

                        visited[next] = true;
                        strip.push_back(next);
                    }
                }

                auto size = extent.size;
                if (size.y < minimum_drop || length > size.y * 1.8f || size.y < std::max(size.x, size.z))
                    continue;

                bind_strip({points, distances, strip, length, size.x}, guides, weights);
            }

            if (particles.size() == before)
                return {};

            return weights;
        }
    };
}


namespace hair
{
    enum class binding_operation : int32_t
    {
        fit = 0,
        destinations = 1
    };

    enum class mesh_role : int32_t
    {
        body = 0,
        face = 1,
        rigged = 2,
        rigid_candidate = 3
    };

    struct hair_attachment
    {
        uint64_t rig;
        int32_t bones, sources;
    };

    struct source_mesh
    {
        uint64_t rig, mesh, skin, node, destination;
        mesh_role role;
        int32_t used;
    };

    struct contact_bones
    {
        int32_t neck, spine, collar, left, right, left_elbow, right_elbow;
    };

    struct fit_input
    {
        const hair_attachment* parts;
        source_mesh* sources;
        const uint8_t* movable;
        Transform3D world;
        int32_t part_count, source_count, bone_count;
        contact_bones bones;
    };

    struct hair_part
    {
        uint64_t rig;
        std::vector<strand_joint> joints;
    };

    struct draw_stream
    {
        int source;
        int surface;
        PackedVector3Array vertices;
        std::vector<hair_weight> weights;
        Basis to_local;
    };

    static_assert(sizeof(hair_attachment) == 16 && sizeof(source_mesh) == 48 && offsetof(source_mesh, used) == 44);
    static_assert(sizeof(fit_input) == 112 && offsetof(fit_input, world) == 24 && offsetof(fit_input, bones) == 84);
}

struct hair_state
{
    handle sheet = 0;
    uint64_t frame = UINT64_MAX;
    bool reset = false;
    bool pending = false;
    bool sampled = false;
    uint64_t body = 0; Vector3 head, origin; Transform3D inverse; std::array<collider_fit, collider_count> contacts; std::vector<hair::hair_part> parts;
};

namespace hair
{
    hair_state released(uint64_t frame)
    {
        hair_state state {};
        state.frame = frame;
        return state;
    }
}
