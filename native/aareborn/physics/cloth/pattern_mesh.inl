namespace cloth
{
    int aa_cloth_simplify(const surface_pattern* pattern, uint* output, const unsigned char* locks)
    {
        constexpr auto error = 0.007f;
        constexpr auto reduction = 6;
        return static_cast<int>(meshopt_simplifyWithAttributes(output, pattern->indices, pattern->index_count, &pattern->particles->rest.x, pattern->count, sizeof(surface_particle), nullptr, 0, nullptr, 0, locks, pattern->index_count / reduction, error, meshopt_SimplifyErrorAbsolute | meshopt_SimplifyRegularize, nullptr));
    }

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
}
