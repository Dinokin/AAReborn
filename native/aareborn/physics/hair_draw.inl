namespace
{
    struct hair_weight
    {
        int first;
        float fraction;
    };

    struct hair_surface
    {
        const Vector3* vertices;
        const hair_weight* weights;
        Basis to_local;
        int count;
        int surface;
        int source;
    };struct hair_draw
    {
        struct mesh_vertex
        {
            Float3 rest;
            int index;
            hair_weight weight;
        };

        struct section
        {
            Vec3 center;
            Vec3 offset;
        };

        Vec3 rows[3];
        int first;
        std::vector<section> sections;
        std::vector<mesh_vertex> moving;
        dynamic_draw draw;
        int source;

        bool bind(const surface_pattern& pattern, const hair_surface& surface)
        {
            if (surface.count <= 0 || !surface.vertices || !surface.weights)
                return false;

            for (int row = 0; row < 3; ++row)
                rows[row] = Vec3(surface.to_local[row].x, surface.to_local[row].y, surface.to_local[row].z);

            first = pattern.count / 2;
            int last = -1;
            int count = 0;
            for (int i = 0; i < surface.count; ++i)
            {
                int section = surface.weights[i].first;
                if (section < 0)
                    continue;
                if (section >= pattern.count / 2 - 1)
                    return false;

                first = std::min(first, section);
                last = std::max(last, section + 1);
                ++count;
            }

            if (!count)
                return false;

            source = surface.source;
            draw = dynamic_draw(0, surface.surface, size_t(surface.count) * sizeof(Float3));
            memcpy(draw.bytes.ptrw(), surface.vertices, draw.bytes.size());
            moving.reserve(count);
            for (int i = 0; i < surface.count; ++i)
            {
                auto weight = surface.weights[i];
                if (weight.first < 0)
                    continue;

                weight.first -= first;
                const auto& point = surface.vertices[i];
                moving.push_back({{point.x, point.y, point.z}, i, weight});
            }

            sections.resize(last - first + 1);
            for (int i = first; i <= last; ++i)
            {
                const surface_particle* pair = pattern.particles + i * 2;
                sections[i - first].center = (Vec3(pair[0].rest) + Vec3(pair[1].rest)) * 0.5f;
            }

            return true;
        }

        void deform(const std::vector<Float3>& positions)
        {
            for (size_t i = 0; i < sections.size(); ++i)
            {
                const Float3* pair = positions.data() + (first + i) * 2;
                auto& section = sections[i];
                Vec3 delta = (Vec3(pair[0]) + Vec3(pair[1])) * 0.5f - section.center;
                section.offset = Vec3(rows[0].Dot(delta), rows[1].Dot(delta), rows[2].Dot(delta));
            }

            Float3* output = draw.output();
            for (const auto& vertex : moving)
            {
                const section* pair = sections.data() + vertex.weight.first;
                Vec3 displacement = interpolate(pair[0].offset, pair[1].offset, vertex.weight.fraction);
                (Vec3(vertex.rest) + displacement).StoreFloat3(&output[vertex.index]);
            }
        }
    };static_assert(sizeof(Vector3) == sizeof(Float3));
}
