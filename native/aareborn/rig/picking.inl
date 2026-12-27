namespace
{
    struct pick_ray
    {
        Vector3 start, end, point;
    };

    bool pick(AACharacterRig& rig, MeshInstance3D& mesh, pick_ray& ray)
    {
        Ref<Mesh> source = mesh.get_mesh();
        Ref<Skin> skin = mesh.get_skin();
        if (source.is_null() || skin.is_null())
            return false;

        std::vector<Transform3D> fallback;
        const auto& transforms = source->has_meta(SNAME("_aa_gpu_skinned")) ? fallback : rig.palette(**skin, fallback);

        auto nearest = FLT_MAX;
        auto first_shape = 0;
        const int shape_count = source->get_blend_shape_count();
        while (first_shape < shape_count && mesh.get_blend_shape_value(first_shape) == 0)
            ++first_shape;

        for (auto section = 0; section < source->get_surface_count(); ++section)
        {
            if (source->surface_get_primitive_type(section) != Mesh::PRIMITIVE_TRIANGLES)
                continue;

            Array arrays = source->surface_get_arrays(section);
            PackedVector3Array vertices = arrays[Mesh::ARRAY_VERTEX];
            if (vertices.is_empty())
                continue;

            PackedInt32Array indices = arrays[Mesh::ARRAY_INDEX];
            PackedInt32Array binds = arrays[Mesh::ARRAY_BONES];
            PackedFloat32Array weights = arrays[Mesh::ARRAY_WEIGHTS];
            int influences = binds.size() / vertices.size();
            const bool skin_vertices = !transforms.empty() && influences > 0 && binds.size() == weights.size();
            const bool morph = first_shape < shape_count;
            auto* writable = morph || skin_vertices ? vertices.ptrw() : nullptr;
            const auto* points = writable ? writable : vertices.ptr();
            if (morph)
            {
                Array shapes = source->surface_get_blend_shape_arrays(section);
                float base = 1;
                Ref<ArrayMesh> morph_mesh = source;
                if (morph_mesh.is_valid() && morph_mesh->get_blend_shape_mode() == Mesh::BLEND_SHAPE_MODE_NORMALIZED)
                    for (auto shape = first_shape; shape < shapes.size(); ++shape)
                        base -= mesh.get_blend_shape_value(shape);

                if (base != 1)
                    for (auto index = 0; index < vertices.size(); ++index)
                        writable[index] *= base;

                for (auto shape = first_shape; shape < shapes.size(); ++shape)
                {
                    float weight = mesh.get_blend_shape_value(shape);
                    if (weight == 0)
                        continue;

                    Array attributes = shapes[shape];
                    PackedVector3Array offsets = attributes[Mesh::ARRAY_VERTEX];
                    if (offsets.size() == vertices.size())
                        for (auto index = 0; index < vertices.size(); ++index)
                            writable[index] += offsets[index] * weight;
                }
            }

            if (skin_vertices)
                for (auto index = 0; index < vertices.size(); ++index)
                {
                    Vector3 point;
                    for (int slot = index * influences; slot < (index + 1) * influences; ++slot)
                    {
                        if (weights[slot] > 0 && static_cast<unsigned>(binds[slot]) < transforms.size())
                            point += transforms[binds[slot]].xform(points[index]) * weights[slot];
                    }
                    writable[index] = point;
                }

            int count = indices.is_empty() ? vertices.size() : indices.size();
            for (auto offset = 0; offset + 2 < count; offset += 3)
            {
                Face3 face;
                for (auto corner = 0; corner < 3; ++corner)
                    face.vertex[corner] = points[indices.is_empty() ? offset + corner : indices[offset + corner]];

                Vector3 point;
                if (!face.intersects_segment(ray.start, ray.end, &point))
                    continue;

                float distance = point.distance_squared_to(ray.start);
                if (distance < nearest)
                {
                    nearest = distance;
                    ray.point = point;
                }
            }
        }

        return nearest < FLT_MAX;
    }

    void pick_candidates(const aa::joint_request& request)
    {
        struct pick_candidate
        {
            uint64_t rig, mesh;
            Transform3D world;
            Vector3 start, end;
            int order;
            Vector3 point;
            int hit;
        };
        static_assert(sizeof(pick_candidate) == 112);
        auto candidates = static_cast<pick_candidate*>(request.fields);
        for (auto i = 0; i < request.joint; ++i)
        {
            auto& candidate = candidates[i];
            auto skeleton = ObjectDB::get_instance<AACharacterRig>(ObjectID(candidate.rig));
            auto mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(candidate.mesh));
            pick_ray ray {candidate.start, candidate.end, {}};
            candidate.hit = skeleton && mesh && pick(*skeleton, *mesh, ray);
            candidate.point = ray.point;
        }
    }
}
