struct Geometry
{
    const Vertex* vertices;
    Vector3 *positions, *normals;
    Transform3D frame;
};

struct SurfaceInput
{
    Geometry open, closed;
    Vector2* uvs;
    int* joints;
    float* weights;
    const int* slots;
    const Transform3D *bones, *blink;
    int count, fallback;
    const MorphVertex* sampled;
};

static_assert(sizeof(Geometry) == 72 && sizeof(SurfaceInput) == 208);

void copy_vertex(const Geometry& mesh, int index)
{
    mesh.positions[index] = mesh.vertices[index].position;
    mesh.normals[index] = mesh.vertices[index].normal.normalized();
}

void copy_geometry(const Geometry& mesh, int count)
{
    for (auto i = 0; i < count; ++i)
        copy_vertex(mesh, i);
}

void add_vertex(const Geometry& mesh, int index, const Transform3D& bone, float weight, const MorphVertex& vertex)
{
    mesh.positions[index] += bone.xform(vertex.position) * weight;
    mesh.normals[index] += bone.basis.xform(vertex.normal) * weight;
}

void finish_vertex(const Geometry& mesh, int index, float total, const MorphVertex& vertex)
{
    mesh.positions[index] = total > 0 ? mesh.positions[index] / total : mesh.frame.xform(vertex.position);
    mesh.normals[index] = (total > 0 ? mesh.normals[index] : mesh.frame.basis.xform(vertex.normal)).normalized();
}

constexpr auto influences = 4;

template <bool skinned>
void prepare_vertices(const SurfaceInput& input)
{
    for (auto i = 0; i < input.count; ++i)
    {
        const auto& vertex = input.open.vertices[i];
        const auto open = input.sampled ? input.sampled[i] : MorphVertex {vertex.position, vertex.normal};
        if (input.uvs)
            input.uvs[i] = vertex.uv;

        if constexpr (skinned)
        {
            copy_vertex(input.open, i);
            if (input.closed.positions)
                copy_vertex(input.closed, i);
        }

        float total = 0;
        const int start = i * influences;
        for (auto j = 0; input.slots && j < influences; ++j)
        {
            const auto bone = static_cast<uint8_t>(vertex.bones >> (8 * j));
            if (bone == UINT8_MAX)
                continue;

            const float weight = j == 3 ? 1 - vertex.weights.x - vertex.weights.y - vertex.weights.z : vertex.weights[j];
            if (weight <= 0)
                continue;

            const int slot = input.slots[bone];
            if (slot < 0)
                continue;

            if constexpr (skinned)
            {
                input.joints[start + j] = slot;
                input.weights[start + j] = weight;
            }
            else
            {
                add_vertex(input.open, i, input.bones[slot], weight, open);
                if (input.closed.positions)
                {
                    const auto& closed = input.closed.vertices[i];
                    add_vertex(input.closed, i, input.blink ? input.blink[slot] : input.bones[slot], weight, {closed.position, closed.normal});
                }
            }

            total += weight;
        }

        if constexpr (!skinned)
        {
            finish_vertex(input.open, i, total, open);
            if (input.closed.positions)
            {
                const auto& closed = input.closed.vertices[i];
                finish_vertex(input.closed, i, total, {closed.position, closed.normal});
            }
        }
        else if (total == 0)
        {
            input.joints[start] = input.fallback;
            input.weights[start] = 1;
        }
        else if (total != 1)
        {
            float* weights = input.weights + start;
            #if defined(__aarch64__) || defined(_M_ARM64)
            simd::store_values(weights, simd::quotient(simd::load_values(weights), simd::splat(total)));
            #else
            _mm_storeu_ps(weights, _mm_div_ps(_mm_loadu_ps(weights), _mm_set1_ps(total)));
            #endif
        }
    }
}

void prepare_surface(const SurfaceInput& input)
{
    if (input.joints)
        prepare_vertices<true>(input);
    else
        prepare_vertices<false>(input);
}

enum class skinning : int
{
    none = 0,
    skeleton = 1,
    shared = 2,
    shared_hair = 3
};

struct MeshTarget
{
    uint64_t mesh;
    const int* indices;
    int count;
    skinning skin;
};

void reorder_vertex_stream(Vector<uint8_t>& stream, size_t stride, size_t count, const unsigned int* order)
{
    Vector<uint8_t> result;
    result.resize_uninitialized(stream.size());
    meshopt_remapVertexBuffer(result.ptrw(), stream.ptr(), count, stride, order);
    stream = std::move(result);
}

void order_hair_vertices(RenderingServerTypes::SurfaceData& surface, const MeshTarget& target)
{
    // Reorder only packed streams so AA2 vertex IDs, triangle order and Godot's original bounds are preserved.
    const auto count = surface.vertex_count;
    if (surface.index_data.size() != target.count * sizeof(uint16_t))
        return;

    Vector<unsigned int> remap;
    remap.resize_uninitialized(count);
    auto* order = remap.ptrw();
    auto next = meshopt_optimizeVertexFetchRemap(order, target.indices, target.count, count);
    if (next != count)
        // Preserve unused vertices at the end so the skin and bounds still cover the full source.
        for (auto i = 0u; i < count; ++i)
        {
            if (order[i] == ~0u)
                order[i] = static_cast<unsigned int>(next++);
        }

    if (std::is_sorted(order, order + count))
        return;

    // In-place meshoptimizer remaps copy every input stream to a temporary buffer.
    Vector<uint8_t> vertices;
    vertices.resize_uninitialized(surface.vertex_data.size());
    const auto directions = count * sizeof(Vector3);
    meshopt_remapVertexBuffer(vertices.ptrw(), surface.vertex_data.ptr(), count, sizeof(Vector3), order);
    meshopt_remapVertexBuffer(vertices.ptrw() + directions, surface.vertex_data.ptr() + directions, count, sizeof(uint32_t) * 2, order);
    surface.vertex_data = std::move(vertices);

    reorder_vertex_stream(surface.attribute_data, sizeof(Vector2), count, order);
    reorder_vertex_stream(surface.skin_data, sizeof(uint16_t) * influences * 2, count, order);

    auto* indices = reinterpret_cast<uint16_t*>(surface.index_data.ptrw());
    for (auto index = 0; index < target.count; ++index)
        indices[index] = static_cast<uint16_t>(order[target.indices[index]]);
}

void add_surface(const SurfaceInput& source, const MeshTarget& target)
{
    auto* mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(target.mesh));
    ERR_FAIL_NULL(mesh);

    SurfaceInput input = source;
    PackedVector3Array positions, normals, closed_positions, closed_normals;
    PackedVector2Array uvs;
    PackedInt32Array joints, indices;
    PackedFloat32Array weights;
    if (target.skin == skinning::none)
    {
        positions.resize(input.count);
        normals.resize(input.count);
    }
    else
    {
        positions.resize_uninitialized(input.count);
        normals.resize_uninitialized(input.count);
    }
    uvs.resize_uninitialized(input.count);
    input.open.positions = positions.ptrw();
    input.open.normals = normals.ptrw();
    input.uvs = uvs.ptrw();

    if (target.skin != skinning::none)
    {
        // Unused influences are skipped by prepare_vertices.
        if (source.open.vertices)
        {
            joints.resize_initialized(input.count * influences);
            weights.resize_initialized(input.count * influences);
        }
        else
        {
            joints.resize_uninitialized(input.count * influences);
            weights.resize_uninitialized(input.count * influences);
        }

        input.joints = joints.ptrw();
        input.weights = weights.ptrw();
    }

    if (input.closed.vertices)
    {
        closed_positions.resize(input.count);
        closed_normals.resize(input.count);
        input.closed.positions = closed_positions.ptrw();
        input.closed.normals = closed_normals.ptrw();
    }

    if (source.open.vertices)
    {
        prepare_surface(input);
    }
    else
    {
        std::copy_n(source.open.positions, input.count, input.open.positions);
        std::copy_n(source.open.normals, input.count, input.open.normals);
        std::copy_n(source.uvs, input.count, input.uvs);
        std::copy_n(source.joints, input.count * influences, input.joints);
        std::copy_n(source.weights, input.count * influences, input.weights);
    }

    indices.resize_uninitialized(target.count);
    std::copy_n(target.indices, target.count, indices.ptrw());
    Array arrays;
    arrays.resize(Mesh::ARRAY_MAX);
    arrays[Mesh::ARRAY_VERTEX] = positions;
    arrays[Mesh::ARRAY_NORMAL] = normals;
    arrays[Mesh::ARRAY_TEX_UV] = uvs;
    arrays[Mesh::ARRAY_INDEX] = indices;

    if (target.skin != skinning::none)
    {
        arrays[Mesh::ARRAY_BONES] = joints;
        arrays[Mesh::ARRAY_WEIGHTS] = weights;
    }

    TypedArray<Array> shapes;
    if (input.closed.vertices)
    {
        Array blink;
        blink.resize(Mesh::ARRAY_MAX);
        blink[Mesh::ARRAY_VERTEX] = closed_positions;
        blink[Mesh::ARRAY_NORMAL] = closed_normals;
        shapes.push_back(blink);
    }

    switch (target.skin)
    {
        case skinning::none:
        case skinning::skeleton:
            mesh->add_surface_from_arrays(Mesh::PRIMITIVE_TRIANGLES, arrays, shapes);
            return;
        case skinning::shared:
        case skinning::shared_hair:
            break;
    }

    // Queue the pipeline during model preparation so first draw needn't compile it after binding the rig.
    static std::once_flag prepare_skinning;
    std::call_once(prepare_skinning, []
    {
        RenderingServer::get_singleton()->call_on_render_thread(callable_mp_static(prepare_skin_pipeline));
    });

    RenderingServerTypes::SurfaceData surface;
    Error error = RenderingServer::get_singleton()->mesh_create_surface_data_from_arrays(&surface, RSE::PRIMITIVE_TRIANGLES, arrays);
    ERR_FAIL_COND(error != OK);
    if (target.skin == skinning::shared_hair)
        order_hair_vertices(surface, target);

    add_skin_surface(*mesh, surface);
}

struct FigureSection
{
    const uint16_t* indices;
    const Vector3* normals;
    const Vector2* uvs;
};

void fit_section(Vertex* vertices, const FigureSection* groups, int count, int size)
{
    const auto& first = groups[0];
    const auto& last = groups[1];
    const float weight = size <= 50 ? size * .02f : 1.f;
    for (auto i = 0; i < count; ++i)
    {
        auto& vertex = vertices[first.indices[i]];
        if (first.normals && last.normals)
            vertex.normal = first.normals[i].lerp(last.normals[i], weight);
        if (first.uvs && last.uvs)
            vertex.uv = first.uvs[i].lerp(last.uvs[i], weight);
    }
}
