#pragma once

namespace cloth
{
    constexpr auto metres = .0875f;
    constexpr auto contacts_per_leg = 5;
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
        std::vector<point3> visible, covered;
        float mid;

        section cross_section(point3 axis, float band, float fallback, bool pelvis = false) const
        {
            for (auto* samples : {&visible, &covered})
            {
                spatial_bounds bounds {{FLT_MAX,FLT_MAX,FLT_MAX}, {-FLT_MAX, -FLT_MAX, -FLT_MAX}};
                for (auto p : *samples)
                {
                    if (std::abs(p.y - axis.y) <= band && (pelvis || (p.x - mid) * (axis.x - mid) > 0))
                        bounds.expand(p);
                }

                if (bounds.high.z <= bounds.low.z)
                    continue;

                auto center = (bounds.low + bounds.high) * .5f;
                if (pelvis)
                    return {{(bounds.high.x - bounds.low.x) * .5f, axis.y, center.z}, (bounds.high.z - bounds.low.z) * .5f};

                float radius = 0;
                for (auto p : *samples)
                {
                    if (std::abs(p.y - axis.y) <= band && (p.x - mid) * (axis.x - mid) > 0)
                        radius = std::max(radius, squared({p.x - center.x, 0, p.z - center.z}));
                }

                return {{center.x, axis.y, center.z}, std::sqrt(radius)};
            }

            return {pelvis ? point3 {fallback * 1.75f, axis.y, axis.z} : axis, fallback};
        }

        surface_contact foot(point3 ankle, float length) const
        {
            spatial_bounds sole {ankle, ankle};
            point3 size {};
            for (auto p : visible)
            {
                if ((p.x - mid) * (ankle.x - mid) <= 0 || p.y > ankle.y)
                    continue;

                sole.high = sole.low + size;
                sole.expand(p);
                size = sole.high - sole.low;
            }

            if (size.z <= 0 || std::max(size.x, size.y) <= 0)
            {
                sole.low = ankle - point3 {.1f, .2f, .1f} * length;
                size = point3 {.2f, .2f, .5f} * length;
            }

            auto end = sole.low + size;
            auto center = sole.low + size * .5f;
            float radius = std::min(size.z * .4f, std::max(size.x, size.y) * .5f);
            point3 heel {center.x, center.y, sole.low.z + radius}, toe {center.x, center.y, end.z - radius};
            float outer = radius * radius;
            for (auto p : visible)
            {
                if (p.x < sole.low.x || p.x > end.x || p.y < sole.low.y || p.y > end.y || p.z < sole.low.z || p.z > end.z)
                    continue;

                outer = std::max(outer, squared(p - point3 {center.x, center.y, std::clamp(p.z, heel.z, toe.z)}));
            }

            radius = std::sqrt(outer);
            return {heel, toe, radius, radius};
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
            auto thigh = cross_section(upper + (knee - upper) * .24f, band, length * .21f);
            auto lower = cross_section(upper + (knee - upper) * .82f, band, length * .15f);
            auto joint = cross_section(knee, band, length * .13f);
            auto calf = cross_section(knee + (ankle - knee) * .32f, band, length * .13f);
            auto shin = cross_section(ankle, band * .5f, length * .09f);
            out[0] = {joints.hip, {thigh.center, lower.center, thigh.radius, lower.radius}};
            out[1] = {joints.hip, {lower.center, joint.center, lower.radius, joint.radius}};
            out[2] = {joints.knee, {joint.center, calf.center, joint.radius, calf.radius}};
            out[3] = {joints.knee, {calf.center, shin.center, calf.radius, shin.radius}};
            out[4] = {joints.foot, foot(ankle, length)};
        }

        surface_contact pelvis(point3 left, point3 right) const
        {
            float span = (left - right).length();
            auto section = cross_section((left + right) * .5f, span * .24f, span * .55f, true);
            auto lateral = (left - right).normalized() * std::max(0.f, section.center.x - section.radius);
            point3 center {mid, section.center.y, section.center.z};
            return {center - lateral, center + lateral, section.radius, section.radius};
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

        void fit(std::vector<mesh_vertex>& vertices) const
        {
            std::vector<gap> contacts;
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

            std::vector<std::vector<uint32_t>> neighbors(points.size());
            for (size_t i = 0; i < faces.size(); ++i)
            {
                auto a = faces[i], b = faces[i % 3 == 2 ? i - 2 : i + 1];
                neighbors[a].push_back(b);
                neighbors[b].push_back(a);
            }

            while (!queue.empty())
            {
                auto [length, id] = queue.top();
                queue.pop();
                if (length > distance[id])
                    continue;

                for (auto neighbor : neighbors[id])
                {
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
        std::unique_ptr<simulation_sheet> sheet;
        std::vector<surface_particle> rest;
        std::vector<uint32_t> faces;
        std::vector<int> bones;

        surface_pattern pattern() const { return {rest.data(), faces.data(), static_cast<int>(rest.size()), static_cast<int>(faces.size())}; }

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
    int hip = -1;
    float units = 0;
    point3 rest_hip {};
    point3 origin {};
    std::array<collider_fit, collider_count> fit {};
    std::vector<cloth::panel> panels;


    bool displaced(point3 position) const
    {
        constexpr auto teleport = .5f;

        return cloth::squared(position - origin) > teleport * teleport;
    }
};
