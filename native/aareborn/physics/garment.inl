namespace cloth
{
    enum class binding_operation : int32_t
    {
        fit = static_cast<int32_t>(surface_drape::normal),
        contacts = 1,
        groups = 2,
        fit_seated = static_cast<int32_t>(surface_drape::seated),
        fit_pivot = static_cast<int32_t>(surface_drape::pivot),
        fit_hanging = static_cast<int32_t>(surface_drape::hanging),
        fit_stride = static_cast<int32_t>(surface_drape::stride),
        attach = 7,
        redrape = 8
    };

    enum class mesh_role : int32_t
    {
        none = 0,
        leg = 1,
        lower_leg = 2,
        arm = 3,
        waist = 4,
        row = 5
    };

    struct joint
    {
        mesh_role role;
        int32_t row, group;
    };

    struct fit_input
    {
        source_mesh* sources;
        const joint* joints;
        Transform3D world;
        leg_joints left, right;
        int32_t count, bones, hip, capture_count;
        uint64_t stage_owner;
    };

    struct skin_group
    {
        uint64_t skin;
        int32_t group;
        uint32_t roles;
    };

    struct group_input
    {
        const joint* joints;
        skin_group* bindings;
        int count;
    };

    static_assert(sizeof(skin_group) == 16 && offsetof(skin_group, roles) == 12 && sizeof(group_input) == 24);

    void inspect_skins(const group_input& input, int bones)
    {
        for (auto i = 0; i < input.count; ++i)
        {
            auto& item = input.bindings[i];
            auto* skin = ObjectDB::get_instance<Skin>(ObjectID(item.skin));
            for (int j = 0, count = skin->get_bind_count(); j < count; ++j)
            {
                int bone = skin->get_bind_bone(j);
                if (static_cast<unsigned>(bone) >= static_cast<unsigned>(bones))
                    continue;

                const auto& binding = input.joints[bone];
                if (binding.group > 0)
                {
                    item.group = binding.group;
                    break;
                }

                item.group = std::min(item.group, binding.group);
                item.roles |= 1u << static_cast<int>(binding.role);
            }
        }
    }

    struct diagnostics
    {
        collider_fit* contacts;
        int32_t count;
    };

    static_assert(sizeof(source_mesh) == 40 && offsetof(source_mesh, affected) == 32);
    static_assert(sizeof(joint) == 12 && sizeof(fit_input) == 112 && offsetof(fit_input, left) == 64 && offsetof(fit_input, capture_count) == 100);
    static_assert(sizeof(diagnostics) == 16 && sizeof(collider_fit) == 36);

    point3 xyz(const Vector3& v)
    {
        return {v.x, v.y, v.z};
    }

    Vector3 vector(point3 v)
    {
        return {v.x, v.y, v.z};
    }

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

    #include "stage.inl"

    bool read_pose(garment_state& state, AACharacterRig& rig, const Transform3D& world, surface_pose& pose)
    {
        Transform3D frame(state.orientation.scaled(Vector3(metres, metres, metres)), state.orientation.xform(vector(state.rest_hip * -metres)));
        auto& hip = rig.get_bone_global_pose(state.hip);
        pose.translation = float3(frame.xform(hip.origin));
        auto q = (state.orientation * hip.basis.orthonormalized()).get_rotation_quaternion();
        pose.rotation = {q.x, q.y, q.z, q.w};

        joint_matrix matrix {{xyz(frame.basis[0]), xyz(frame.basis[1]), xyz(frame.basis[2])}, xyz(frame.origin)};
        surface_contact shapes[collider_count];
        if (!update_contacts(rig, {matrix, collider_count}, state.fit.data(), shapes))
            return false;

        for (auto i = 0; i < collider_count; ++i)
            pose.contacts[i] = {packed(shapes[i].start), packed(shapes[i].end), shapes[i].first_radius, shapes[i].last_radius};

        read_stage(state, world, frame, pose);

        return true;
    }

    struct surface_fit
    {
        const hip_envelope& envelope;
        float pivot, units;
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
            auto inverse = rig.world<true>(input.hip).affine_inverse();
            for (auto i = 0; i < count; ++i)
            {
                int bone = skin->get_bind_bone(i);
                if (static_cast<unsigned>(bone) >= static_cast<unsigned>(input.bones))
                    continue;

                transforms[i] = compose(compose(inverse, rig.world<true>(bone)), skin->get_bind_pose(i));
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
                uint64_t flags = mesh->surface_get_format(surface) & Mesh::ARRAY_FLAG_USE_8_BONE_WEIGHTS;
                bool active = eligible && skin_vertices(arrays, vertices, skirt_chain);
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

    surface_pattern group_pattern(const draw_group& group, const garment_state& state)
    {
        auto pattern = group.mesh.pattern();
        pattern.waist_only = group.bones.empty();
        pattern.drape = state.drape;

        return pattern;
    }

    void prepare_group(draw_group& group, float units)
    {
        auto& mesh = group.mesh;
        if (mesh.faces.empty())
            return;

        mesh.reduce();
        mesh.refine();
        mesh.attach();
        if (mesh.faces.empty())
            return;

        auto pattern = mesh.pattern();
        {
            const triangle_bounds bounds(pattern);
            group.draws.reserve(group.streams.size());
            for (auto& stream : group.streams)
            {
                draw_stream source {stream.vertices.data(), static_cast<int>(stream.vertices.size()), stream.stride, units, stream.surface, stream.mesh};
                aa_cloth_bind(group.draws, &pattern, &source, bounds);
                std::vector<mesh_vertex>().swap(stream.vertices);
            }
        }

        for (auto* source : group.sources)
            source->affected = 1;
    }

    bool bind_group(handle actor, garment_state& state, draw_group& group, const surface_pose& pose)
    {
        if (group.mesh.faces.empty())
            return true;

        auto pattern = group_pattern(group, state);
        pattern.prepared = group.prepared;
        auto sheet = create_sheet(actor, pattern, pose);
        if (!sheet)
            return false;

        auto bound = lookup(actor, sheet);
        bound->simulation.draws = std::move(group.draws);
        auto gpu = std::make_unique<garment_gpu>();
        if (gpu->bind(group, state.hip, *bound))
        {
            for (auto* source : group.sources)
                ObjectDB::get_instance<ArrayMesh>(ObjectID(source->destination))->set_meta(SNAME("_aa_gpu_skinned"), true);
            std::vector<surface_draw>().swap(bound->simulation.draws);
            bound->gpu = std::move(gpu);
        }
        else
        {
            bound->streams.reserve(group.streams.size());
            for (size_t i = 0; i < group.streams.size(); ++i)
            {
                const auto& stream = group.streams[i];
                bound->streams.emplace_back(stream.mesh, stream.surface, bound->simulation.draws[i].vertices.size() * (sizeof(Float3) + stream.stride));
            }
        }

        auto& bones = group.bones;
        std::sort(bones.begin(), bones.end());
        bones.erase(std::unique(bones.begin(), bones.end()), bones.end());
        state.panels.push_back({sheet, std::move(bones)});

        return true;
    }

    void release(handle actor, garment_state& state)
    {
        for (auto& panel : state.panels)
            destroy_sheet(actor, panel.sheet);

        state = {};
    }

    bool bind(handle actor, garment_state& state, AACharacterRig& rig, fit_input& input)
    {
        input.capture_count = 0;
        if (input.count < 0 || input.bones != rig.get_bone_count() || (input.count && (!input.sources || !input.joints)))
            return false;

        if (!input.count)
            return true;

        for (int joint : {input.hip, input.left.hip, input.left.knee, input.left.foot, input.right.hip, input.right.knee, input.right.foot})
        {
            if (static_cast<unsigned>(joint) >= static_cast<unsigned>(input.bones))
                return true;
        }

        state.hip = input.hip;
        auto& rest = rig.world<true>(input.hip);
        state.stage_owner = input.stage_owner;
        state.rest_hip = xyz(rest.origin);
        state.units = rest.basis.get_column(1).length() * metres;
        state.origin = xyz(input.world.origin);
        if (state.units <= 0)
            return true;

        auto* pending = actor ? nullptr : rig.pending_garment.get();
        if (pending)
            pending->sources.assign(input.sources, input.sources + input.count);

        body_samples samples;
        std::vector<std::vector<source_mesh*>> groups;
        for (auto i = 0; i < input.count; ++i)
        {
            auto& source = pending ? pending->sources[i] : input.sources[i];
            source.affected = 0;
            if (source.group < 0)
            {
                read_body(rig, input, source, samples);
            }
            else
            {
                if (static_cast<size_t>(source.group) > groups.size())
                    return false;

                if (static_cast<size_t>(source.group) == groups.size())
                    groups.emplace_back();
                groups[source.group].push_back(&source);
            }
        }

        fit_body(state, rig, input, samples);
        surface_pose pose;
        if (!pending)
        {
            state.orientation = input.world.basis.orthonormalized();
            if (!read_pose(state, rig, input.world, pose))
                return false;
        }
        auto inverse = rest.affine_inverse();
        auto hips = (rig.world<true>(input.left.hip).origin + rig.world<true>(input.right.hip).origin) * .5f;
        float pivot = inverse.xform(hips).y;
        hip_envelope envelope(state.fit.back().shape.start.y * state.units);
        inverse.origin *= metres;
        float scale = state.units / metres;
        inverse = inverse.scaled(Vector3(scale, scale, scale));
        for (const auto& vertex : samples.visible)
        {
            if (vertex.bone == input.hip)
                envelope.sample(xyz(inverse.xform(vector(vertex.position))));
        }

        surface_fit fit {envelope, pivot, state.units, {}, {}, {}};
        for (auto& sources : groups)
        {
            draw_group group;
            for (auto source : sources)
            {
                if (!fit.read_garment(rig, input, *source, group))
                    return false;
            }

            prepare_group(group, state.units);
            if (pending)
            {
                if (state.drape != surface_drape::seated && !group.mesh.faces.empty())
                {
                    auto pattern = group_pattern(group, state);
                    group.prepared = free_surface(pattern, panel_blend(panel_depth(pattern)));
                }

                pending->groups.push_back(std::move(group));
            }
            else if (!bind_group(actor, state, group, pose))
            {
                return false;
            }
        }

        if (pending)
            for (auto i = 0; i < input.count; ++i)
                input.sources[i].affected = pending->sources[i].affected;

        for (auto& panel : state.panels)
            input.capture_count += static_cast<int>(panel.bones.size());

        return true;
    }

    bool recreate(handle actor, garment_state& state, const surface_pose& pose)
    {
        for (auto& panel : state.panels)
        {
            auto* sheet = lookup(actor, panel.sheet);
            if (!sheet)
                return false;

            finish_sheet(*sheet);
            sheet->pending = false;
            sheet->simulation.recreate(pose);
        }

        state.has_pose = false;
        state.submitted = false;

        return true;
    }
}

bool garment_bind(handle actor, character_state* character, const binding_input& input)
{
    auto rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
    if (!rig || !input.payload)
        return false;

    switch (static_cast<cloth::binding_operation>(input.operation))
    {
        case cloth::binding_operation::groups:
            if (input.size != sizeof(cloth::group_input))
                return false;

            cloth::inspect_skins(*static_cast<const cloth::group_input*>(input.payload), rig->get_bone_count());
            return true;
        case cloth::binding_operation::attach:
        {
            if (!character || !rig->pending_garment || input.size != sizeof(cloth::fit_input))
                return false;

            auto prepared = std::move(rig->pending_garment);
            auto& fit = *static_cast<cloth::fit_input*>(input.payload);
            auto& state = prepared->state;
            state.origin = cloth::xyz(fit.world.origin);
            state.orientation = fit.world.basis.orthonormalized();
            surface_pose pose;
            if (!cloth::read_pose(state, *rig, fit.world, pose))
                return false;

            for (auto& group : prepared->groups)
            {
                if (!cloth::bind_group(actor, state, group, pose))
                {
                    cloth::release(actor, state);
                    return false;
                }
            }

            for (auto& panel : state.panels)
                fit.capture_count += static_cast<int>(panel.bones.size());

            character->garment = std::move(state);
            return true;
        }
        case cloth::binding_operation::fit:
        case cloth::binding_operation::fit_seated:
        case cloth::binding_operation::fit_pivot:
        case cloth::binding_operation::fit_hanging:
        case cloth::binding_operation::fit_stride:
        {
            if (input.size != sizeof(cloth::fit_input))
                return false;

            garment_state next;
            next.rig = input.rig;
            next.drape = static_cast<surface_drape>(input.operation);
            if (!character)
            {
                rig->pending_garment = std::make_shared<campus_garment>();
                rig->pending_garment->state = std::move(next);
                return cloth::bind(0, rig->pending_garment->state, *rig, *static_cast<cloth::fit_input*>(input.payload));
            }

            rig->pending_garment.reset();
            auto& state = character->garment;
            if (!cloth::bind(actor, next, *rig, *static_cast<cloth::fit_input*>(input.payload)))
            {
                cloth::release(actor, next);
                return false;
            }

            cloth::release(actor, state);
            state = std::move(next);
            return true;
        }
        case cloth::binding_operation::redrape:
            if (!character || input.size != sizeof(surface_drape) || character->garment.rig != input.rig || !rig->detail)
                return false;

            character->garment.redrape = *static_cast<const surface_drape*>(input.payload);
            return true;
        case cloth::binding_operation::contacts:
        {
            if (!character || input.size != sizeof(cloth::diagnostics) || character->garment.rig != input.rig)
                return false;

            auto& state = character->garment;

            auto& query = *static_cast<cloth::diagnostics*>(input.payload);
            if (query.count != collider_count || !query.contacts)
                return false;

            std::copy(state.fit.begin(), state.fit.end(), query.contacts);
            return true;
        }
    }

    return false;
}

bool garment_change(handle actor, character_state& character, const simulation_change& change)
{
    auto& state = character.garment;
    switch (change.action)
    {
        case change_action::run:
        case change_action::suspend:
            return true;
        case change_action::reset:
            state.reset = true;
            return true;
        case change_action::release:
            cloth::release(actor, state);
            return true;
        case change_action::invalidate:
            state.dirty = true;
            return true;
    }

    return false;
}

bool garment_flush(handle actor, character_state& character)
{
    auto& state = character.garment;
    if (!state.submitted)
        return true;

    state.submitted = false;
    auto valid = true;
    for (auto& panel : state.panels)
    {
        if (state.dirty)
            complete(actor, panel.sheet);
        else if (!deform(actor, panel.sheet))
            valid = false;
    }

    return valid;
}

bool garment_step(handle actor, character_state& character, const simulation_frame& frame, AACharacterRig& rig)
{
    auto& state = character.garment;
    if (state.panels.empty() || state.rig != frame.rig)
        return true;

    auto origin = cloth::xyz(frame.world.origin);
    bool displaced = !rig.detail && state.displaced(origin);
    double elapsed = state.advanced == frame.frame ? 0 : frame.seconds;
    if (rig.detail && state.has_pose && !state.reset)
    {
        bool resumed = state.advanced == UINT64_MAX || frame.frame > state.advanced + 1;

        // Publish the settled surface at the new pose before advancing from the first visible frame.
        if (resumed && elapsed > 0)
        {
            state.advanced = frame.frame;
            elapsed = 0;
        }
    }
    if (state.dirty || !character.modes.running[static_cast<int>(simulation_part::garment)] || !state.advances(elapsed, displaced))
        return true;

    surface_pose pose;
    // DEVIATION: campus navigation snaps heading on physics ticks. Keep cloth
    // in its fitted avatar frame so those turns cannot inject angular impulses.
    if (!rig.detail)
        state.orientation = frame.world.basis.orthonormalized();
    if (!cloth::read_pose(state, rig, frame.world, pose))
        return false;

    pose.wind = float3(rig.detail && !frame.wind.is_zero_approx() ? state.orientation.xform(frame.world.basis.orthonormalized().xform_inv(frame.wind)) : frame.wind);
    if (displaced && !cloth::recreate(actor, state, pose))
        return false;

    step_interval interval {elapsed, state.reset, state.redrape};
    state.redrape.reset();
    for (auto& panel : state.panels)
    {
        auto* sheet = lookup(actor, panel.sheet);
        submit(*sheet, pose, interval);
    }

    state.origin = origin;
    if (elapsed > 0)
        state.advanced = frame.frame;
    state.has_pose = true;
    state.reset = false;
    state.submitted = true;

    return true;
}

bool publish_garment(handle actor, garment_state& state, AACharacterRig& rig)
{
    if (state.panels.empty() || !state.has_pose || state.reset || static_cast<unsigned>(state.hip) >= static_cast<unsigned>(rig.get_bone_count()))
        return true;

    // Workers write the particle prefix. Only the scene thread writes the delayed skin palette.
    for (auto& panel : state.panels)
    {
        auto* sheet = lookup(actor, panel.sheet);
        if (!sheet->gpu)
            continue;

        if (state.submitted)
            sheet->gpu->snapshot<false>(rig, sheet->positions);
        else if (sheet->gpu->snapshot<true>(rig, sheet->positions) && !sheet->gpu->dispatch<true>(sheet->positions, sheet->simulation) && !state.dirty)
            return false;
    }

    return true;
}

int garment_capture(handle actor, character_state& character, const pose_output& output)
{
    auto& state = character.garment;
    if (output.capacity < 0 || (output.capacity > 0 && !output.joints))
        return -1;

    if (state.dirty || state.rig != output.rig || !state.has_pose)
        return 0;

    auto rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(output.rig));
    if (!rig)
        return -1;

    auto inverse = rig->world<true>(state.hip).affine_inverse();
    auto count = 0;
    for (auto& panel : state.panels)
    {
        auto* sheet = lookup(actor, panel.sheet);
        if (!sheet || panel.bones.size() > static_cast<size_t>(output.capacity - count))
            return -1;

        finish_sheet(*sheet);
        sheet->pending = false;
        if (panel.bones.empty())
            continue;

        auto* offsets = output.joints + count;
        for (int bone : panel.bones)
        {
            auto& rest = rig->world<true>(bone);
            point3 target = cloth::xyz(inverse.xform(rest.origin) * state.units);
            output.joints[count++] = {bone, cloth::vector(panel.capture(target, *sheet, state.units))};
        }

        // Only earlier joints can supply parent offsets. Consume children before overwriting their parents.
        for (size_t i = panel.bones.size(); i-- > 0;)
        {
            auto& joint = offsets[i];
            Vector3 relative = panel.relative(i, rig->get_bone_parent(joint.index), offsets);
            joint.offset = (inverse.basis * rig->world<true>(joint.index).basis).inverse().xform(relative);
        }
    }

    return count;
}
