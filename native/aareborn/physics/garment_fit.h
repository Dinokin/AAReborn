#pragma once

namespace cloth
{
    constexpr auto metres = .0875f;
    static_assert(collider_count == 2 * contacts_per_leg + 1);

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

    struct pattern_mesh
    {
        using motion_key = std::array<int, 3>;

        struct hash
        {
            size_t operator()(const motion_key& key) const
            {
                return static_cast<uint32_t>(key[0]) * 73856093u ^ static_cast<uint32_t>(key[1]) * 19349663u ^ static_cast<uint32_t>(key[2]) * 83492791u;
            }
        };

        std::vector<surface_particle> points;
        std::vector<uint32_t> faces;
        std::unordered_map<motion_key, uint32_t, hash> weld;
        std::unordered_set<motion_key, hash> seen;
        std::unordered_map<motion_key, uint32_t, hash> cells;
        std::vector<uint32_t> previous;

        static constexpr auto lining_gap = .004f;
        static constexpr auto seam = .0016f;
        static constexpr uint32_t linear_limit = 128;

        static motion_key cell(point3 p)
        {
            constexpr float cells_per_metre = 64;
            return {static_cast<int>(std::floor(p.x * cells_per_metre)), static_cast<int>(std::floor(p.y * cells_per_metre)), static_cast<int>(std::floor(p.z * cells_per_metre))};
        }

        void prepare_cells()
        {
            if (points.size() <= linear_limit || previous.size() == points.size())
                return;

            previous.reserve(points.size());
            for (auto i = static_cast<uint32_t>(previous.size()); i < points.size(); ++i)
            {
                auto entry = cells.try_emplace(cell(point(points[i].rest)), UINT32_MAX);
                previous.push_back(entry.first->second);
                entry.first->second = i;
            }
        }

        template <bool lining_only>
        uint32_t match(point3 target, uint32_t start, uint32_t end) const
        {
            constexpr float radius = lining_only ? lining_gap : seam;
            float nearest = radius * radius;
            auto best = UINT32_MAX;
            auto consider = [&](uint32_t i)
            {
                float distance = squared(point(points[i].rest) - target);
                if constexpr (lining_only)
                {
                    if (distance <= nearest)
                        return true;
                }
                else if (distance < nearest || (best != UINT32_MAX && distance == nearest && i < best))
                {
                    best = i;
                    nearest = distance;
                }

                return false;
            };

            if (end - start <= linear_limit)
            {
                for (uint32_t i = start; i < end; ++i)
                {
                    if (consider(i))
                        return i;
                }

                return best;
            }

            // Widen only the cell search to cover rounding at cell boundaries.
            constexpr float padding = radius * 1.01f;
            constexpr point3 extent {padding, padding, padding};
            auto low = cell(target - extent);
            auto high = cell(target + extent);
            for (int x = low[0]; x <= high[0]; ++x)
            {
                for (int y = low[1]; y <= high[1]; ++y)
                {
                    for (int z = low[2]; z <= high[2]; ++z)
                    {
                        auto entry = cells.find({x, y, z});
                        if (entry == cells.end())
                            continue;

                        for (auto i = entry->second; i != UINT32_MAX && i >= start; i = previous[i])
                        {
                            if (consider(i))
                                return i;
                        }
                    }
                }
            }

            return best;
        }

        surface_pattern pattern() const
        {
            return {points.data(), faces.data(), static_cast<int>(points.size()), static_cast<int>(faces.size())};
        }

        bool lining(const std::vector<mesh_vertex>& vertices, size_t start)
        {
            auto first = static_cast<uint32_t>(start);
            auto end = static_cast<uint32_t>(points.size());
            if (end - first > linear_limit)
                prepare_cells();

            for (auto& v : vertices)
            {
                if (v.influence && match<true>(point(v.point), first, end) == UINT32_MAX)
                    return false;
            }

            return true;
        }

        uint32_t index(const mesh_vertex& v, size_t preceding)
        {
            constexpr auto grid = 10000.f;
            auto p = point(v.point) * grid;
            motion_key key {static_cast<int>(std::nearbyint(p.x)), static_cast<int>(std::nearbyint(p.y)), static_cast<int>(std::nearbyint(p.z))};
            auto entry = weld.try_emplace(key, static_cast<uint32_t>(points.size()));
            if (!entry.second)
                return entry.first->second;

            auto& id = entry.first->second;
            if (preceding)
            {
                auto candidate = match<false>(point(v.point), 0, static_cast<uint32_t>(preceding));
                if (candidate != UINT32_MAX)
                {
                    id = candidate;
                    return id;
                }
            }

            points.push_back({v.point, v.influence});

            return id;
        }

        void add(const std::vector<mesh_vertex>& vertices, const int32_t* indices, int count)
        {
            size_t preceding = points.size();
            size_t candidates = preceding && std::all_of(vertices.begin(), vertices.end(), [](auto& v)
            {
                return v.influence > 0;
            })
                                    ? preceding
                                    : 0;
            if (candidates)
                prepare_cells();

            weld.reserve(weld.size() + vertices.size());
            seen.reserve(seen.size() + count / 3);
            std::vector<uint32_t> welded(vertices.size(), UINT32_MAX);
            auto resolve = [&](int source)
            {
                auto& id = welded[source];
                if (id == UINT32_MAX)
                    id = index(vertices[source], candidates);

                return id;
            };

            for (auto i = 0; i < count; i += 3)
            {
                auto &a = vertices[indices[i]], &b = vertices[indices[i + 1]], &c = vertices[indices[i + 2]];
                if (a.influence + b.influence + c.influence <= 0)
                    continue;

                uint32_t first = resolve(indices[i]);
                uint32_t second = resolve(indices[i + 1]);
                uint32_t third = resolve(indices[i + 2]);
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
            decltype(weld)().swap(weld);
            decltype(seen)().swap(seen);
            decltype(cells)().swap(cells);
            decltype(previous)().swap(previous);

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
                    if (distance[neighbor] <= length)
                        continue;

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

    struct source_mesh
    {
        uint64_t mesh, skin, destination;
        int32_t group, visible, affected;
    };

    struct pending
    {
        uint64_t mesh;
        int surface, stride;
        std::vector<mesh_vertex> vertices;
        std::vector<AABB> bounds;
    };

    struct draw_group
    {
        pattern_mesh mesh;
        JPH::Ref<surface_settings> prepared;
        std::vector<int> bones;
        std::vector<pending> streams;
        std::vector<surface_draw> draws;
        std::vector<source_mesh*> sources;
    };

    struct panel
    {
        handle sheet = 0;
        std::vector<int> bones;

        static point3 capture(point3 target, const simulation_sheet& sheet, float units)
        {
            const auto& rest = sheet.simulation.topology().mVertices;
            size_t nearest = 0;
            float distance = squared(target - point(rest[0].mPosition));
            for (size_t i = 1; i < rest.size(); ++i)
            {
                float candidate = squared(target - point(rest[i].mPosition));
                if (candidate < distance)
                {
                    distance = candidate;
                    nearest = i;
                }
            }

            return (point(sheet.positions[nearest]) - point(rest[nearest].mPosition)) / units;
        }

        Vector3 relative(size_t index, int parent, const joint_offset* offsets) const
        {
            auto end = bones.begin() + index;
            auto joint = std::lower_bound(bones.begin(), end, parent);

            return joint == end || *joint != parent ? offsets[index].offset : offsets[index].offset - offsets[joint - bones.begin()].offset;
        }
    };
}

struct garment_state
{
    uint64_t rig = 0;
    uint64_t advanced = UINT64_MAX;
    uint64_t stage_owner = 0;
    std::vector<stage_face> stage;
    std::vector<stage_capsule> capsules;
    int hip = -1;
    float units = 0;
    point3 rest_hip {};
    point3 origin {};
    Basis orientation;
    std::array<collider_fit, collider_count> fit {};
    std::vector<cloth::panel> panels;
    bool reset = false, has_pose = false, submitted = false, dirty = false;
    surface_drape drape = surface_drape::normal;
    std::optional<surface_drape> redrape;

    bool advances(double elapsed, bool moved) const
    {
        return !has_pose || reset || moved || redrape || !(elapsed <= 0);
    }

    bool displaced(point3 position) const
    {
        constexpr auto teleport = .5f;

        return !reset && cloth::squared(position - origin) > teleport * teleport;
    }
};
