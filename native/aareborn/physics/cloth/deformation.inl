struct mesh_vertex
{
    Float3 point;
    float influence;
    Float3 normal;
    Float4 tangent;
};

struct mapping
{
    uint a, b, c;
    float sign;
    Vec3 weights, offset, normal, tangent;
};

static_assert(sizeof(mapping) == 80 && offsetof(mapping, weights) == 16);

struct surface_draw
{
    std::vector<mapping> vertices;
    float units;
    int stride;
};

Mat44 frame(Vec3Arg edge, Vec3Arg other)
{
    Vec3 x = edge.NormalizedOr(Vec3::sAxisX());
    Vec3 z = x.Cross(other).NormalizedOr(x.GetNormalizedPerpendicular());
    return Mat44(Vec4(x, 0), Vec4(z.Cross(x), 0), Vec4(z, 0), Vec4(0, 0, 0, 1));
}

uint pack(Vec3Arg direction, float sign = 0)
{
    Vec3 unit = direction / std::max(direction.Abs().Dot(Vec3::sReplicate(1)), 1e-12f);
    float x = unit.GetX();
    float y = unit.GetY();
    if (unit.GetZ() < 0)
    {
        x = std::copysign(1 - std::abs(unit.GetY()), x);
        y = std::copysign(1 - std::abs(unit.GetX()), y);
    }
    x = 0.5f + x * 0.5f;
    y = 0.5f + y * 0.5f;
    if (sign != 0)
        y = 0.5f + std::copysign(0.5f * std::max(y, 1.0f / 32767), sign);

    return static_cast<uint>(x * 65535) | (static_cast<uint>(y * 65535) << 16);
}

struct draw_stream
{
    const mesh_vertex* vertices;
    int count;
    int stride;
    float units;
    int surface = 0;
    uint64_t mesh = 0;
};

struct triangle_bounds
{
    struct box
    {
        Vec3 lower, upper;

        float distance_squared(Vec3Arg point) const
        {
            Vec3 nearest = Vec3::sMax(lower, Vec3::sMin(point, upper));
            return (nearest - point).LengthSq();
        }
    };

    struct range
    {
        box bounds;
        int end, next;
    };

    static constexpr auto leaf_size = 16;
    std::vector<box> faces;
    std::vector<range> ranges;

    // Preorder keeps the original face order. A rejected range jumps past both children.
    box build(int first, int end)
    {
        auto index = static_cast<int>(ranges.size());
        ranges.emplace_back();
        box bounds;
        if (end - first <= leaf_size)
        {
            bounds = faces[first];
            for (int i = first + 1; i < end; ++i)
            {
                bounds.lower = Vec3::sMin(bounds.lower, faces[i].lower);
                bounds.upper = Vec3::sMax(bounds.upper, faces[i].upper);
            }
        }
        else
        {
            int middle = first + (end - first) / 2;
            box left = build(first, middle);
            box right = build(middle, end);
            bounds = {Vec3::sMin(left.lower, right.lower), Vec3::sMax(left.upper, right.upper)};
        }

        ranges[index] = {bounds, end, static_cast<int>(ranges.size())};

        return bounds;
    }

    explicit triangle_bounds(const surface_pattern& pattern)
    {
        // Keep the original nearest-face and seam tie order, including roundoff at shared edges.
        constexpr auto margin = 1e-5f;
        faces.reserve(pattern.index_count / 3);
        for (auto i = 0; i < pattern.index_count; i += 3)
        {
            const auto* face = pattern.indices + i;
            Vec3 a(pattern.particles[face[0]].rest);
            Vec3 b(pattern.particles[face[1]].rest);
            Vec3 c(pattern.particles[face[2]].rest);
            faces.push_back({Vec3::sMin(Vec3::sMin(a, b), c) - Vec3::sReplicate(margin), Vec3::sMax(Vec3::sMax(a, b), c) + Vec3::sReplicate(margin)});
        }

        if (faces.size() > leaf_size)
        {
            ranges.reserve(4 * faces.size() / leaf_size);
            build(0, static_cast<int>(faces.size()));
        }
    }
};

void aa_cloth_bind(std::vector<surface_draw>& draws, const surface_pattern* pattern, const draw_stream* stream, const triangle_bounds& bounds)
{
    surface_draw& draw = draws.emplace_back();
    draw.stride = stream->stride;
    draw.units = stream->units;
    draw.vertices.reserve(stream->count);
    const int face_count = pattern->index_count / 3;
    const int initial_end = bounds.ranges.empty() ? face_count : 0;
    for (auto i = 0; i < stream->count; ++i)
    {
        const mesh_vertex& vertex = stream->vertices[i];
        mapping binding {};
        binding.a = UINT32_MAX;
        binding.normal = Vec3(vertex.normal);
        binding.tangent = Vec3(vertex.tangent.x, vertex.tangent.y, vertex.tangent.z);
        binding.sign = vertex.tangent.w;
        binding.offset = Vec3(vertex.point);
        if (vertex.influence > 0)
        {
            auto closest = FLT_MAX;
            Vec3 point(vertex.point);
            binding.offset = point / stream->units;
            auto cursor = 0;
            int end = initial_end;
            for (auto j = 0; j < face_count;)
            {
                if (j == end)
                {
                    const auto& range = bounds.ranges[cursor++];
                    if (range.bounds.distance_squared(point) > closest)
                    {
                        cursor = range.next;
                        end = range.end;
                        j = end;
                        continue;
                    }

                    if (cursor != range.next)
                        continue;

                    end = range.end;
                }

                int face_index = j++;
                if (bounds.faces[face_index].distance_squared(point) > closest)
                    continue;

                const uint* face = pattern->indices + face_index * 3;
                Vec3 a(pattern->particles[face[0]].rest);
                Vec3 b(pattern->particles[face[1]].rest);
                Vec3 c(pattern->particles[face[2]].rest);
                uint feature;
                Vec3 residual = ClosestPoint::GetClosestPointOnTriangle(a - point, b - point, c - point, feature);
                float distance = residual.LengthSq();
                if (distance >= closest)
                    continue;

                float u, v, w;
                if (!ClosestPoint::GetBaryCentricCoordinates(a - point - residual, b - point - residual, c - point - residual, u, v, w))
                    continue;

                closest = distance;
                binding.a = face[0];
                binding.b = face[1];
                binding.c = face[2];
                binding.weights = Vec3(u, v, w);
                binding.offset = -residual;
                if (distance < 1e-12f)
                    break;
            }
            if (binding.a != UINT32_MAX)
            {
                Vec3 origin(pattern->particles[binding.a].rest);
                Mat44 inverse = frame(Vec3(pattern->particles[binding.b].rest) - origin, Vec3(pattern->particles[binding.c].rest) - origin).Transposed3x3();
                binding.offset = inverse * binding.offset;
                binding.normal = inverse * binding.normal;
                binding.tangent = inverse * binding.tangent;
            }
        }

        // An unmapped vertex has two unused face indices for its fixed packed directions.
        if (binding.a == UINT32_MAX)
        {
            binding.weights = Vec3(vertex.influence, 0, 0);
            if (draw.stride > 0)
                binding.b = pack(binding.normal);
            if (draw.stride == 8)
                binding.c = pack(binding.tangent, binding.sign);
        }
        draw.vertices.push_back(binding);
    }
}

void aa_cloth_deform(const surface_draw& draw, const Float3* positions, Float3* output)
{
    auto* directions = reinterpret_cast<uint*>(output + draw.vertices.size());
    const mapping* previous = nullptr;
    Mat44 rotation;
    for (const mapping& binding : draw.vertices)
    {
        if (binding.a == UINT32_MAX)
        {
            binding.offset.StoreFloat3(output++);
            if (draw.stride > 0)
                *directions++ = binding.b;
            if (draw.stride == 8)
                *directions++ = binding.c;
            continue;
        }

        Vec3 a(positions[binding.a]);
        Vec3 b(positions[binding.b]);
        Vec3 c(positions[binding.c]);
        if (!previous || previous->a != binding.a || previous->b != binding.b || previous->c != binding.c)
        {
            rotation = frame(b - a, c - a);
            previous = &binding;
        }

        auto point = (a * binding.weights.GetX() + b * binding.weights.GetY() + c * binding.weights.GetZ() + rotation * binding.offset) / draw.units;
        point.StoreFloat3(output++);
        if (draw.stride > 0)
            *directions++ = pack(rotation * binding.normal);
        if (draw.stride == 8)
            *directions++ = pack(rotation * binding.tangent, binding.sign);
    }
}

struct dynamic_draw
{
    uint64_t mesh = 0;
    int surface = 0;
    PackedByteArray bytes;

    dynamic_draw() = default;

    dynamic_draw(uint64_t target, int index, size_t size) : mesh(target), surface(index)
    {
        bytes.resize(size);
    }

    Float3* output()
    {
        return reinterpret_cast<Float3*>(bytes.ptrw());
    }

    static void copy_split(RID source, RID split, int index, const PackedByteArray& vertices)
    {
        // Shadows and editing still read the source. Reuse its upload for the ordered color and outline draws.
        auto* device = RenderingDevice::get_singleton();
        auto* server = RenderingServer::get_singleton();
        if (device)
        {
            RID original = server->mesh_surface_get_vertex_buffer_rd_rid(source, index);
            RID ordered = server->mesh_surface_get_vertex_buffer_rd_rid(split, 0);
            if (original.is_valid() && ordered.is_valid() && device->buffer_copy(original, ordered, 0, 0, static_cast<uint32_t>(vertices.size())) == OK)
                return;
        }

        server->mesh_surface_update_vertex_region(split, 0, 0, vertices);
    }

    void update_split(ArrayMesh& source, ArrayMesh& split) const
    {
        if (RenderingServer::get_singleton()->is_on_render_thread())
            copy_split(source.get_rid(), split.get_rid(), surface, bytes);
        else
            aa::render_async([original = source.get_rid(), ordered = split.get_rid(), index = surface, vertices = bytes]
            {
                copy_split(original, ordered, index, vertices);
            });
        split.emit_changed();
    }

    bool upload() const
    {
        auto source = ObjectDB::get_instance<ArrayMesh>(ObjectID(mesh));
        if (!source || surface < 0 || surface >= source->get_surface_count())
            return false;

        source->surface_update_vertex_region(surface, 0, bytes);
        if (source->get_surface_count() > 1 && source->has_meta(SNAME("_aa_split_draws")))
        {
            PackedInt64Array copies = source->get_meta(SNAME("_aa_split_draws"));
            if (surface >= copies.size())
                return false;

            auto split = ObjectDB::get_instance<ArrayMesh>(ObjectID(static_cast<uint64_t>(copies[surface])));
            if (split)
                update_split(*source, *split);
        }

        return true;
    }
};

static_assert(sizeof(draw_stream) == 32);
