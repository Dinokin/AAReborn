#pragma once

namespace cloth
{
    constexpr auto metres = .0875f;
    static_assert(collider_count == 2 * contacts_per_leg + 1);

    point3 point(const Float3& p) { return {p.x, p.y, p.z}; }

    Float3 packed(point3 p) { return {p.x, p.y, p.z}; }

    float squared(point3 v) { return v.dot(v); }

    struct leg_joints
    {
        int hip, knee, foot;
    };

    struct section
    {
        point3 center;
        float radius;
    };

    struct spatial_bounds
    {
        point3 low, high;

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

        struct slice
        {
            point3 center, axis;
            float band, fallback;
            int bone;
        };

        section cross_section(const slice& cut) const
        {
            // Encounter rest poses can be seated or inverted. Slice across the limb, in its own skin group.
            for (const auto* samples : {&visible, &covered})
            {
                float radius_squared = 0;
                for (const auto& vertex : *samples)
                {
                    if (vertex.bone != cut.bone)
                        continue;

                    auto delta = vertex.position - cut.center;
                    float along = delta.dot(cut.axis);
                    if (std::abs(along) <= cut.band)
                        radius_squared = std::max(radius_squared, squared(delta) - along * along);
                }

                if (radius_squared > 0)
                    return {cut.center, std::sqrt(radius_squared)};
            }

            return {cut.center, cut.fallback};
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
            auto thigh = cross_section({upper + (knee - upper) * thigh_start, femur, band, length * .21f, joints.hip});
            auto lower = cross_section({upper + (knee - upper) * thigh_end, femur, band, length * .15f, joints.hip});
            auto joint = cross_section({knee, shin_axis, band, length * .13f, joints.knee});
            auto calf = cross_section({knee + (ankle - knee) * .32f, shin_axis, band, length * .13f, joints.knee});
            auto shin = cross_section({ankle, shin_axis, band * .5f, length * .09f, joints.knee});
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

        struct normal
        {
            float x, z;
            float dot(point3 p) const { return p.x * x + p.z * z; }
        };

        struct gap
        {
            point3 point;
            float depth;
        };

        std::array<float, directions * levels> limits;
        float top;

        explicit hip_envelope(float pivot) : top(pivot + levels * band * .5f) { limits.fill(-std::numeric_limits<float>::infinity()); }

        static const std::array<normal, directions>& normals()
        {
            static const auto axes = []
            {
                std::array<normal, directions> result;
                constexpr auto tau = 6.283185307179586f;
                for (auto i = 0; i < directions; ++i)
                {
                    float angle = tau * i / directions;
                    result[i] = {std::cos(angle), std::sin(angle)};
                }

                return result;
            }();

            return axes;
        }

        void sample(point3 p)
        {
            auto level = static_cast<int>(std::floor((top - p.y) / band));
            if (static_cast<unsigned>(level) >= levels)
                return;

            auto& axes = normals();
            for (auto i = 0; i < directions; ++i)
            {
                auto& limit = limits[level * directions + i];
                limit = std::max(limit, axes[i].dot(p) + clearance);
            }
        }

        float distance(point3 p) const
        {
            auto level = static_cast<int>(std::floor((top - p.y) / band));
            if (static_cast<unsigned>(level) >= levels)
                return 0;

            float depth = std::numeric_limits<float>::infinity();
            auto direction = point3 {p.x, 0, p.z}.normalized();
            auto& axes = normals();
            for (auto i = 0; i < directions; ++i)
            {
                float gap = limits[level * directions + i] - axes[i].dot(p);
                if (gap <= 0)
                    return 0;

                float alignment = axes[i].dot(direction);
                if (alignment > 0)
                    depth = std::min(depth, gap / alignment);
            }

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

            std::sort(contacts.begin(), contacts.end(), [](const gap& a, const gap& b) { return a.depth > b.depth; });
            for (auto& vertex : vertices)
            {
                if (!vertex.influence)
                    continue;

                auto p = point(vertex.point);
                constexpr auto slope = .2f;
                float offset = 0;
                for (const auto& contact : contacts)
                {
                    float difference = contact.depth - offset;
                    if (difference <= 0)
                        break;

                    float falloff = squared(p - contact.point) * (slope * slope);
                    if (falloff < difference * difference)
                        offset = contact.depth - std::sqrt(falloff);
                }

                if (offset > 0)
                    vertex.point = packed(p + point3 {p.x, 0, p.z}.normalized() * offset);
            }
        }
    };

    struct pattern_mesh
    {
        using motion_key = std::array<int, 3>;

        struct hash
        {
            size_t operator()(const motion_key& key) const { return static_cast<uint32_t>(key[0]) * 73856093u ^ static_cast<uint32_t>(key[1]) * 19349663u ^ static_cast<uint32_t>(key[2]) * 83492791u; }
        };

        std::vector<surface_particle> points;
        std::vector<uint32_t> faces;
        std::unordered_map<motion_key, uint32_t, hash> weld;
        std::unordered_set<motion_key, hash> seen;

        surface_pattern pattern() const { return {points.data(), faces.data(), static_cast<int>(points.size()), static_cast<int>(faces.size())}; }

        bool lining(const std::vector<mesh_vertex>& vertices, size_t start) const
        {
            constexpr auto gap = .004f;
            for (auto& v : vertices)
            {
                if (!v.influence)
                    continue;

                size_t i = start;
                while (i < points.size() && squared(point(points[i].rest) - point(v.point)) > gap * gap)
                    ++i;
                if (i == points.size())
                    return false;
            }

            return true;
        }

        uint32_t index(const mesh_vertex& v, size_t preceding)
        {
            constexpr auto grid = 10000.f;
            auto p = point(v.point) * grid;
            motion_key key {static_cast<int>(std::nearbyint(p.x)), static_cast<int>(std::nearbyint(p.y)), static_cast<int>(std::nearbyint(p.z))};
            auto entry = weld.emplace(key, static_cast<uint32_t>(points.size()));
            if (!entry.second)
                return entry.first->second;

            constexpr auto seam = .0016f;
            float nearest = seam * seam;
            auto& id = entry.first->second;
            for (uint32_t i = 0; i < preceding; ++i)
            {
                float distance = squared(point(points[i].rest) - point(v.point));
                if (distance < nearest)
                {
                    id = i;
                    nearest = distance;
                }
            }

            if (id == points.size())
                points.push_back({v.point, v.influence});

            return id;
        }

        void add(const std::vector<mesh_vertex>& vertices, const int32_t* indices, int count)
        {
            size_t preceding = points.size();
            size_t candidates = preceding && std::all_of(vertices.begin(), vertices.end(), [](auto& v) { return v.influence > 0; }) ? preceding : 0;
            for (auto i = 0; i < count; i += 3)
            {
                auto &a = vertices[indices[i]], &b = vertices[indices[i + 1]], &c = vertices[indices[i + 2]];
                if (a.influence + b.influence + c.influence <= 0)
                    continue;

                uint32_t first = index(a, candidates);
                uint32_t second = index(b, candidates);
                uint32_t third = index(c, candidates);
                if (first < preceding && second < preceding && third < preceding)
                    continue;

                if (first == second || second == third || first == third)
                    continue;

                motion_key key {static_cast<int>(first), static_cast<int>(second), static_cast<int>(third)};
                std::sort(key.begin(), key.end());
                if (seen.insert(key).second)
                    faces.insert(faces.end(), {first, second, third});
            }
        }

        std::vector<uint8_t> locks() const
        {
            std::vector<uint8_t> locked(points.size());
            std::vector<point3> normals(points.size());
            for (size_t i = 0; i < faces.size(); i += 3)
            {
                auto a = point(points[faces[i]].rest);
                auto normal = (point(points[faces[i + 1]].rest) - a).cross(point(points[faces[i + 2]].rest) - a).normalized();
                for (size_t j = i; j < i + 3; ++j)
                {
                    auto id = faces[j];
                    if (!points[id].freedom || normals[id].dot(normal) < -.85f)
                        locked[id] = 1;

                    normals[id] = normal;
                }
            }

            return locked;
        }

        void reduce()
        {
            auto input = pattern();
            std::vector<uint32_t> reduced(faces.size());
            int count = aa_cloth_simplify(&input, reduced.data(), locks().data());
            std::vector<uint32_t> remap(points.size());
            auto original = std::move(points);
            points.clear();
            faces.resize(count);
            for (auto i = 0; i < count; ++i)
            {
                auto id = reduced[i];
                if (!remap[id])
                {
                    points.push_back(original[id]);
                    remap[id] = static_cast<uint32_t>(points.size());
                }

                faces[i] = remap[id] - 1;
            }
        }

        void refine()
        {
            constexpr auto spacing = .060f;
            std::unordered_map<uint64_t, uint32_t> midpoints;
            for (size_t face = 0; face < faces.size();)
            {
                int longest = -1;
                float limit = spacing * spacing;
                for (auto corner = 0; corner < 3; ++corner)
                {
                    auto a = point(points[faces[face + corner]].rest);
                    auto b = point(points[faces[face + (corner + 1) % 3]].rest);
                    float length = squared(a - b);
                    if (length > limit)
                    {
                        longest = corner;
                        limit = length;
                    }
                }

                if (longest < 0)
                {
                    face += 3;
                    continue;
                }

                auto start = faces[face + longest];
                size_t opposite = face + (longest + 1) % 3;
                auto end = faces[opposite];
                uint64_t edge = (static_cast<uint64_t>(std::min(start, end)) << 32) | std::max(start, end);
                auto entry = midpoints.emplace(edge, static_cast<uint32_t>(points.size()));
                if (entry.second)
                {
                    auto &a = points[start], &b = points[end];
                    points.push_back({packed((point(a.rest) + point(b.rest)) * .5f), (a.freedom + b.freedom) * .5f});
                }

                auto midpoint = entry.first->second;
                faces[opposite] = midpoint;
                faces.insert(faces.end(), {midpoint, end, faces[face + (longest + 2) % 3]});
            }
        }

        void attach()
        {
            using path = std::pair<float, uint32_t>;
            std::priority_queue<path, std::vector<path>, std::greater<path>> queue;
            std::vector<float> distance(points.size(), std::numeric_limits<float>::infinity());
            for (uint32_t i = 0; i < points.size(); ++i)
            {
                if (!points[i].freedom)
                {
                    distance[i] = 0;
                    queue.emplace(0, i);
                }
            }

            if (queue.empty())
            {
                for (auto& particle : points)
                    particle.freedom = 0;

                return;
            }

            std::vector<size_t> offsets(points.size() + 1);
            for (auto vertex : faces)
                offsets[vertex] += 2;
            for (size_t i = 1; i < offsets.size(); ++i)
                offsets[i] += offsets[i - 1];

            std::vector<uint32_t> neighbors(faces.size() * 2);
            for (size_t i = faces.size(); i-- > 0;)
            {
                auto a = faces[i], b = faces[i % 3 == 2 ? i - 2 : i + 1];
                neighbors[--offsets[a]] = b;
                neighbors[--offsets[b]] = a;
            }

            while (!queue.empty())
            {
                auto [length, id] = queue.top();
                queue.pop();
                if (length > distance[id])
                    continue;

                for (auto i = offsets[id]; i < offsets[id + 1]; ++i)
                {
                    auto neighbor = neighbors[i];
                    float path = length + (point(points[id].rest) - point(points[neighbor].rest)).length();
                    if (path >= distance[neighbor])
                        continue;

                    distance[neighbor] = path;
                    queue.emplace(path, neighbor);
                }
            }

            // Unconnected trim follows the deformed surface through its render binding.
            uint32_t retained = 0;
            std::vector<uint32_t> remap;
            for (size_t i = 0; i < points.size(); ++i)
            {
                if (!std::isfinite(distance[i]))
                {
                    if (remap.empty())
                    {
                        remap.resize(points.size(),UINT32_MAX);
                        for (uint32_t j = 0; j < i; ++j)
                            remap[j] = j;
                    }

                    continue;
                }

                if (!remap.empty())
                    remap[i] = retained;
                points[retained++] = {points[i].rest, distance[i] * points[i].freedom};
            }

            if (remap.empty())
                return;

            points.resize(retained);
            size_t written = 0;
            for (auto id : faces)
            {
                if (remap[id] != UINT32_MAX)
                    faces[written++] = remap[id];
            }

            faces.resize(written);
        }
    };

    struct panel
    {
        handle sheet = 0;
        std::vector<surface_particle> rest;
        std::vector<uint32_t> faces;
        std::vector<int> bones;

        surface_pattern pattern() const { return {rest.data(), faces.data(), static_cast<int>(rest.size()), static_cast<int>(faces.size()), bones.empty()}; }

        point3 capture(point3 target, const Float3* positions, float units) const
        {
            size_t nearest = 0;
            float distance = squared(target - point(rest[0].rest));
            for (size_t i = 1; i < rest.size(); ++i)
            {
                float candidate = squared(target - point(rest[i].rest));
                if (candidate < distance)
                {
                    distance = candidate;
                    nearest = i;
                }
            }

            return (point(positions[nearest]) - point(rest[nearest].rest)) / units;
        }

        point3 relative(size_t index, int parent, const std::vector<point3>& offsets) const
        {
            auto end = bones.begin() + index;
            auto joint = std::lower_bound(bones.begin(), end, parent);

            return joint == end || *joint != parent ? offsets[index] : offsets[index] - offsets[joint - bones.begin()];
        }
    };
}

struct garment_state
{
    uint64_t rig = 0;
    uint64_t advanced = UINT64_MAX;
    int hip = -1;
    float units = 0;
    point3 rest_hip {};
    point3 origin {};
    std::array<collider_fit, collider_count> fit {};
    std::vector<cloth::panel> panels;
    bool reset = false, has_pose = false, submitted = false, dirty = false;

    bool displaced(point3 position) const
    {
        constexpr auto teleport = .5f;

        return !reset && cloth::squared(position - origin) > teleport * teleport;
    }
};