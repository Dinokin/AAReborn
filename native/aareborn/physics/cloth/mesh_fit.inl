namespace cloth
{
    struct fit_surface
    {
        ::Array arrays;
        PackedVector3Array vertices, normals;
        PackedFloat32Array weights, tangents;
        PackedInt32Array bones, indices;
        int stride = 0;

        bool read(const Mesh& mesh, int surface, int bind_count)
        {
            arrays = mesh.surface_get_arrays(surface);
            if (arrays.size() < Mesh::ARRAY_MAX)
                return false;

            vertices = arrays[Mesh::ARRAY_VERTEX];
            normals = arrays[Mesh::ARRAY_NORMAL];
            weights = arrays[Mesh::ARRAY_WEIGHTS];
            tangents = arrays[Mesh::ARRAY_TANGENT];
            bones = arrays[Mesh::ARRAY_BONES];
            indices = arrays[Mesh::ARRAY_INDEX];
            if (vertices.is_empty() || weights.size() != bones.size() || (!normals.is_empty() && normals.size() != vertices.size()) || (!tangents.is_empty() && tangents.size() != vertices.size() * 4))
                return false;

            stride = static_cast<int>(bones.size() / vertices.size());
            if ((stride != 0 && stride != 4 && stride != 8) || bones.size() != stride * vertices.size())
                return false;

            for (int bone : std::as_const(bones))
            {
                if (static_cast<unsigned>(bone) >= static_cast<unsigned>(bind_count))
                    return false;
            }
            for (int index : std::as_const(indices))
            {
                if (static_cast<unsigned>(index) >= static_cast<unsigned>(vertices.size()))
                    return false;
            }

            return true;
        }
    };

    void read_body(AACharacterRig& rig, const fit_input& input, source_mesh& source, body_samples& samples)
    {
        auto mesh = ObjectDB::get_instance<Mesh>(ObjectID(source.mesh));
        auto skin = ObjectDB::get_instance<Skin>(ObjectID(source.skin));
        if (!mesh || !skin)
            return;

        int count = skin->get_bind_count();
        std::vector<int> leg(count, -1);
        std::vector<Transform3D> fitted(count);
        auto needs_lower_leg = false;
        for (auto i = 0; i < count; ++i)
        {
            int bone = skin->get_bind_bone(i);
            if (static_cast<unsigned>(bone) >= static_cast<unsigned>(input.bones))
                continue;

            fitted[i] = compose(rig.world<true>(bone), skin->get_bind_pose(i));
            auto role = input.joints[bone].role;
            needs_lower_leg |= role == mesh_role::arm;
            if (role != mesh_role::leg && role != mesh_role::lower_leg && role != mesh_role::waist)
                continue;

            for (int parent = bone; parent >= 0; parent = rig.get_bone_parent(parent))
            {
                if (parent == input.hip || parent == input.left.hip || parent == input.left.knee || parent == input.left.foot || parent == input.right.hip || parent == input.right.knee || parent == input.right.foot)
                {
                    leg[i] = parent;
                    break;
                }
            }
        }

        auto& target = source.visible ? samples.visible : samples.covered;
        size_t before = target.size();
        for (auto surface = 0; surface < mesh->get_surface_count(); ++surface)
        {
            fit_surface arrays;
            if (!arrays.read(*mesh, surface, count) || !arrays.stride)
                continue;

            for (auto i = 0; i < arrays.vertices.size(); ++i)
            {
                Vector3 position;
                float influence = 0, strongest = 0;
                int segment = -1;
                for (int slot = i * arrays.stride; slot < (i + 1) * arrays.stride; ++slot)
                {
                    float weight = arrays.weights[slot];
                    if (weight <= 0)
                        continue;

                    int bind = arrays.bones[slot];
                    position += fitted[bind].xform(arrays.vertices[i]) * weight;
                    if (leg[bind] < 0)
                        continue;

                    influence += weight;
                    if (weight > strongest)
                    {
                        strongest = weight;
                        segment = leg[bind];
                    }
                }

                if (influence > .5f)
                {
                    target.push_back({xyz(position * metres), segment});
                    if (needs_lower_leg && segment != input.hip && segment != input.left.hip && segment != input.right.hip)
                        needs_lower_leg = false;
                }
            }
        }

        // Upper garments can list unused leg bones. Fitting the hips to their hems forces the skirt outside the shirt.
        if (needs_lower_leg)
            target.resize(before);

        source.affected = target.size() != before;
    }

    void fit_body(garment_state& state, AACharacterRig& rig, const fit_input& input, const body_samples& samples)
    {
        auto rest = [&](int index)
        {
            return xyz(rig.world<true>(index).origin * metres);
        };
        auto left = input.left, right = input.right;
        samples.fit_leg(state.fit.data(), left, {rest(left.hip), rest(left.knee), rest(left.foot)});
        samples.fit_leg(state.fit.data() + contacts_per_leg, right, {rest(right.hip), rest(right.knee), rest(right.foot)});
        state.fit.back() = {input.hip, samples.pelvis(rest(left.hip), rest(right.hip), xyz(rig.world<true>(input.hip).basis.get_column(1).normalized()), input.hip)};
        for (auto& contact : state.fit)
        {
            auto inverse = rig.world<true>(contact.bone).affine_inverse();
            auto& shape = contact.shape;
            shape.start = xyz(inverse.xform(vector(shape.start / metres)));
            shape.end = xyz(inverse.xform(vector(shape.end / metres)));
        }
    }

    struct surface_fit
    {
        const hip_envelope& envelope;
        float pivot, units;
        Transform3D hip_inverse;
        std::vector<Transform3D> transforms;
        std::vector<joint> bindings;
        std::vector<hip_envelope::gap> contacts;

        bool skin_vertices(const fit_surface& arrays, std::vector<mesh_vertex>& vertices, bool skirt_chain) const
        {
            auto active = false;
            for (auto i = 0; i < arrays.vertices.size(); ++i)
            {
                Vector3 position;
                Basis basis(0, 0, 0, 0, 0, 0, 0, 0, 0);
                float influence = 0, waist = 0;
                for (int slot = i * arrays.stride; slot < (i + 1) * arrays.stride; ++slot)
                {
                    float weight = arrays.weights[slot];
                    if (weight <= 0)
                        continue;

                    int bind = arrays.bones[slot];
                    const auto& binding = bindings[bind];
                    // The waist-only simulation replaces skinning. Fitted panels must keep their authored leg weights.
                    if (!skirt_chain)
                        switch (binding.role)
                        {
                            case mesh_role::leg:
                            case mesh_role::lower_leg:
                                return false;
                            case mesh_role::none:
                            case mesh_role::arm:
                            case mesh_role::waist:
                            case mesh_role::row:
                                break;
                        }

                    position += transforms[bind].xform(arrays.vertices[i]) * weight;
                    for (auto row = 0; row < 3; ++row)
                        basis[row] += transforms[bind].basis[row] * weight;

                    if (binding.row > 1)
                        influence += weight;
                    else if (binding.row == 1)
                        waist += weight;
                }

                constexpr auto front_slope = .4f;
                if (skirt_chain)
                {
                    if (position.y <= pivot || (!influence && position.y <= pivot + position.z * front_slope))
                        influence += waist;
                }
                else
                {
                    // Keep the waistband fixed and free the hem on waist-only panels.
                    constexpr auto waistband = .15f;
                    constexpr auto hem = .8f;
                    influence = pivot < 0 ? std::clamp((position.y / pivot - waistband) / (hem - waistband), 0.f, 1.f) : 0;
                }

                Vector3 normal = arrays.normals.is_empty() ? Vector3(0, 1, 0) : arrays.normals[i];
                Vector3 tangent = arrays.tangents.is_empty() ? normal.cross(Vector3(1, 0, 0)) : Vector3(arrays.tangents[i * 4], arrays.tangents[i * 4 + 1], arrays.tangents[i * 4 + 2]);
                float sign = arrays.tangents.is_empty() ? 1 : arrays.tangents[i * 4 + 3];
                if (influence > 0)
                {
                    active = true;
                    normal = basis.xform(normal).normalized();
                    tangent = basis.xform(tangent).normalized();
                }

                vertices[i] = {float3(position * units), influence, float3(normal), {tangent.x, tangent.y, tangent.z, sign}};
            }

            return active;
        }

        void prepare_surface(fit_surface& arrays, std::vector<mesh_vertex>& vertices) const
        {
            auto* positions = arrays.vertices.ptrw();
            auto* joints = arrays.bones.ptrw();
            auto* weights = arrays.weights.ptrw();
            for (auto i = 0; i < arrays.vertices.size(); ++i)
            {
                auto& vertex = vertices[i];
                if (!vertex.influence)
                {
                    vertex.point = float3(positions[i]);
                    continue;
                }

                positions[i] = vector(point(vertex.point) / units);
                joints[i * arrays.stride] = static_cast<int>(transforms.size());
                std::fill_n(weights + i * arrays.stride, arrays.stride, 0.f);
                weights[i * arrays.stride] = 1;
            }

            arrays.arrays[Mesh::ARRAY_VERTEX] = arrays.vertices;
            arrays.arrays[Mesh::ARRAY_BONES] = arrays.bones;
            arrays.arrays[Mesh::ARRAY_WEIGHTS] = arrays.weights;
        }

        bool read_garment(AACharacterRig& rig, const fit_input& input, source_mesh& source, draw_group& group)
        {
            auto mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(source.mesh));
            auto skin = ObjectDB::get_instance<Skin>(ObjectID(source.skin));
            auto destination = ObjectDB::get_instance<ArrayMesh>(ObjectID(source.destination));
            if (!mesh || !skin || !destination || destination == mesh || destination->get_surface_count())
                return false;

            int count = skin->get_bind_count();
            transforms.assign(count, Transform3D());
            bindings.assign(count, {});
            auto skirt_chain = false;
            for (auto i = 0; i < count; ++i)
            {
                int bone = skin->get_bind_bone(i);
                if (static_cast<unsigned>(bone) >= static_cast<unsigned>(input.bones))
                    continue;

                transforms[i] = compose(compose(hip_inverse, rig.world<true>(bone)), skin->get_bind_pose(i));
                bindings[i] = input.joints[bone];
                if (bindings[i].role == mesh_role::row)
                {
                    skirt_chain = true;
                    group.bones.push_back(bone);
                }
            }

            size_t first_stream = group.streams.size();
            size_t first_point = group.mesh.points.size();
            const int surface_count = mesh->get_surface_count();
            const bool has_blends = mesh->get_blend_shape_count() > 0;
            for (auto surface = 0; surface < surface_count; ++surface)
            {
                fit_surface arrays;
                if (!arrays.read(*mesh, surface, count))
                    return false;

                const auto primitive = mesh->surface_get_primitive_type(surface);
                bool eligible = arrays.stride && primitive == Mesh::PRIMITIVE_TRIANGLES && arrays.indices.size() % 3 == 0;
                std::vector<mesh_vertex> vertices(eligible ? arrays.vertices.size() : 0);
                bool active = eligible && skin_vertices(arrays, vertices, skirt_chain);
                // With no active stream the original mesh stays bound. Mixed meshes still need all surfaces.
                if (!active && surface_count == 1)
                    return true;

                uint64_t flags = mesh->surface_get_format(surface) & Mesh::ARRAY_FLAG_USE_8_BONE_WEIGHTS;
                if (active)
                {
                    if (skirt_chain)
                        envelope.fit(vertices, contacts);

                    if (group.mesh.points.size() == first_point || !group.mesh.lining(vertices, first_point))
                        group.mesh.add(vertices, arrays.indices.ptr(), static_cast<int>(arrays.indices.size()));

                    prepare_surface(arrays, vertices);
                    flags |= Mesh::ARRAY_FLAG_USE_DYNAMIC_UPDATE;
                }

                destination->add_surface_from_arrays(primitive, arrays.arrays, has_blends ? mesh->surface_get_blend_shape_arrays(surface) : TypedArray<::Array>(), Dictionary(), flags);
                if (destination->get_surface_count() != surface + 1)
                    return false;

                destination->surface_set_material(surface, mesh->surface_get_material(surface));
                if (active)
                {
                    uint64_t format = destination->surface_get_format(surface);
                    int stride = RenderingServer::get_singleton()->mesh_surface_get_format_normal_tangent_stride(format, static_cast<int>(vertices.size()));
                    auto& stream = group.streams.emplace_back(pending {source.destination, surface, stride, std::move(vertices), {}});
                    if (surface_count == 1 && !has_blends)
                    {
                        stream.bounds.resize(count, AABB(Vector3(), Vector3(-1, -1, -1)));
                        for (auto i = 0; i < arrays.vertices.size(); ++i)
                        {
                            if (stream.vertices[i].influence > 0)
                                continue;

                            for (int slot = i * arrays.stride; slot < (i + 1) * arrays.stride; ++slot)
                            {
                                if (!arrays.weights[slot])
                                    continue;

                                auto& bounds = stream.bounds[arrays.bones[slot]];
                                if (bounds.size.x < 0)
                                    bounds = AABB(arrays.vertices[i], Vector3());
                                else
                                    bounds.expand_to(arrays.vertices[i]);
                            }
                        }
                    }
                }
            }

            if (group.streams.size() != first_stream)
                group.sources.push_back(&source);

            return true;
        }
    };
}
