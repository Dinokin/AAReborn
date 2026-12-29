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
}

#include "mesh_fit.inl"

namespace cloth
{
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
        surface_fit fit {envelope, pivot, state.units, inverse, {}, {}, {}};
        inverse.origin *= metres;
        float scale = state.units / metres;
        inverse = inverse.scaled(Vector3(scale, scale, scale));
        for (const auto& vertex : samples.visible)
        {
            if (vertex.bone == input.hip)
                envelope.sample(xyz(inverse.xform(vector(vertex.position))));
        }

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
