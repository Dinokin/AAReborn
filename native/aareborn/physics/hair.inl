namespace hair
{
    point3 point(const Vector3& v) { return {v.x, v.y, v.z}; }

    joint_matrix matrix(const Transform3D& t) { return {{point(t.basis[0]), point(t.basis[1]), point(t.basis[2])}, point(t.origin)}; }

    void sample(const source_mesh& source, std::vector<point3>& samples)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(source.rig));
        auto* skin = ObjectDB::get_instance<Skin>(ObjectID(source.skin));
        auto* mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(source.mesh));
        std::vector<Transform3D> fitted;
        if (!rig || !skin || !mesh || !fit_skin(*rig, *skin, fitted))
            return;

        for (auto i = 0; i < mesh->get_surface_count(); ++i)
        {
            fit_surface surface;
            if (!surface.read(*mesh, i, static_cast<int>(fitted.size())) || !surface.stride)
                continue;

            const auto* vertices = surface.vertices.ptr();
            const auto* bones = surface.bones.ptr();
            const auto* weights = surface.weights.ptr();
            for (auto vertex = 0; vertex < surface.vertices.size(); vertex += 3)
            {
                Vector3 position;
                int first = vertex * surface.stride;
                for (int slot = first; slot < first + surface.stride; ++slot)
                {
                    if (weights[slot] > 0)
                        position += fitted[bones[slot]].xform(vertices[vertex]) * weights[slot];
                }

                samples.push_back(point(position));
            }
        }
    }

    bool fit_contacts(const fit_input& input, AACharacterRig& body, hair_state& state, hair_guides& guides)
    {
        const auto& bones = input.bones;
        for (int bone : {bones.neck, bones.spine, bones.collar, bones.left, bones.right, bones.left_elbow, bones.right_elbow})
        {
            if (bone < 0 || bone >= body.get_bone_count())
                return false;
        }

        auto rest = [&body](int bone) { return body.get_bone_global_rest(bone).origin; };
        auto left = rest(bones.left), right = rest(bones.right);
        float shoulder = left.distance_to(right) * .5f;
        if (shoulder <= 0)
            return false;

        std::vector<point3> torso, face;
        for (auto i = 0; i < input.source_count; ++i)
        {
            const source_mesh& source = input.sources[i];
            if (source.role != mesh_role::face && source.role != mesh_role::body)
                break;

            sample(source, source.role == mesh_role::face ? face : torso);
        }

        auto fit = [&](int index, int bone, Vector3 start, Vector3 end, float radius)
        {
            radius = radius_from(bone == bones.neck ? face : torso, point(start), point(end), radius) * units;
            if (index < scalp_count) { guides.scalp[index] = {point((start - state.head) * units), point((end - state.head) * units), radius, radius}; }
            else
            {
                auto inverse = body.get_bone_global_rest(bone).affine_inverse();
                start = inverse.xform(start);
                end = inverse.xform(end);
            }

            state.contacts[index] = {bone, {point(start), point(end), radius, radius}};
        };

        constexpr Vector3 up(0, 1, 0);
        Vector3 center = state.head + up * (shoulder * .76f);
        fit(0, bones.neck, center, center + up * (shoulder * .27f), shoulder * .69f);
        fit(1, bones.neck, center + Vector3(-.19f, -.19f, .14f) * shoulder, center + Vector3(.19f, -.19f, .14f) * shoulder, shoulder * .53f);
        fit(2, bones.neck, state.head + Vector3(0, .1f, .16f) * shoulder, center + Vector3(0, -.23f, .16f) * shoulder, shoulder * .42f);
        fit(3, bones.collar, rest(bones.collar), rest(bones.neck), shoulder * .32f);
        auto upper = left.lerp(right, .5f);
        fit(4, bones.spine, upper.lerp(left, .3f), left, shoulder * .39f);
        fit(5, bones.left, left, rest(bones.left_elbow), shoulder * .35f);
        fit(6, bones.spine, upper.lerp(right, .3f), right, shoulder * .39f);
        fit(7, bones.right, right, rest(bones.right_elbow), shoulder * .35f);
        for (int i = -1; i <= 1; ++i)
        {
            Vector3 offset(i * shoulder * .55f, 0, 0);
            fit(9 + i, bones.spine, rest(bones.spine) + offset, upper + offset, shoulder * .57f);
        }

        return true;
    }

    bool read_pose(const hair_state& state, const Transform3D& world, surface_pose& pose)
    {
        auto* anchor = ObjectDB::get_instance<AACharacterRig>(ObjectID(state.parts.front().rig));
        float scale = world.basis.get_column(0).length();
        if (!anchor || !anchor->get_bone_count() || scale == 0)
            return false;

        Transform3D frame(world.basis.orthonormalized().scaled(Vector3(units, units, units)), world.origin * world_scale(scale));
        Transform3D head = frame * anchor->get_bone_pose(0) * state.inverse;
        auto rotation = head.basis.orthonormalized().get_rotation_quaternion();
        pose.translation = float3(head.xform(state.head));
        pose.rotation = {rotation.x, rotation.y, rotation.z, rotation.w};
        surface_contact contacts[collider_count];
        collider_input input {state.body, matrix(frame), matrix(head), scalp_count, collider_count};
        if (!update_contacts(input, state.contacts.data(), contacts))
            return false;

        static_assert(sizeof(contacts) == sizeof(pose.contacts));
        std::memcpy(pose.contacts, contacts, sizeof(contacts));
        return true;
    }

    struct hair_fitting
    {
        const fit_input& input;
        hair_state& state;
        hair_guides guides;
        std::vector<draw_stream> streams;

        void read_mesh(AACharacterRig& rig, int source_index, std::vector<joint>& joints)
        {
            auto& source = input.sources[source_index];
            auto* skin = ObjectDB::get_instance<Skin>(ObjectID(source.skin));
            auto* mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(source.mesh));
            std::vector<Transform3D> fitted;
            if (!skin || !mesh || !fit_skin(rig, *skin, fitted))
                return;

            for (auto surface = 0; surface < mesh->get_surface_count(); ++surface)
            {
                fit_surface geometry;
                if (!geometry.read(*mesh, surface, static_cast<int>(fitted.size())) || !geometry.stride)
                    continue;

                const auto* vertices = geometry.vertices.ptr();
                const auto* bindings = geometry.bones.ptr();
                const auto* weights = geometry.weights.ptr();
                auto weighted = false;
                int rigid = -1;
                for (auto slot = 0; slot < geometry.bones.size(); ++slot)
                {
                    if (weights[slot] <= 0)
                        continue;

                    int bind = bindings[slot];
                    if (rigid == -1)
                        rigid = bind;
                    else if (rigid != bind)
                        rigid = -2;

                    int bone = skin->get_bind_bone(bind);
                    if (bone < 0 || bone >= static_cast<int>(joints.size()) || !joints[bone].movable)
                        continue;

                    auto& joint = joints[bone];
                    auto position = fitted[bind].xform(vertices[slot / geometry.stride]);
                    joint.include(point((position - state.head) * units), weights[slot]);
                    weighted |= joint.child >= 0 || (joint.parent >= 0 && joints[joint.parent].movable);
                }

                if (weighted || rigid < 0 || source.role != mesh_role::rigid_candidate || mesh->get_blend_shape_count() || geometry.indices.is_empty())
                    continue;

                const auto& fit = fitted[rigid];
                std::vector<point3> points(geometry.vertices.size());
                for (auto vertex = 0; vertex < static_cast<int>(points.size()); ++vertex)
                    points[vertex] = point((fit.xform(vertices[vertex]) - state.head) * units);

                auto guide = guides.generate(points, geometry.indices.ptr(), static_cast<int>(geometry.indices.size()));
                if (guide.empty())
                    continue;

                Basis to_local = fit.basis.inverse().scaled(Vector3(1, 1, 1) / units);
                streams.push_back({source_index, surface, geometry.vertices, std::move(guide), to_local});
                source.used = 1;
            }
        }

        bool bind_parts()
        {
            auto source = 0;
            while (source < input.source_count && (input.sources[source].role == mesh_role::body || input.sources[source].role == mesh_role::face))
                ++source;

            auto first = 0;
            state.parts.reserve(input.part_count);
            for (auto part = 0; part < input.part_count; ++part)
            {
                const auto& attachment = input.parts[part];
                auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(attachment.rig));
                if (!rig || attachment.bones <= 0 || rig->get_bone_count() != attachment.bones || attachment.bones > input.bone_count - first)
                    return false;

                if (attachment.sources < 0 || attachment.sources > input.source_count - source)
                    return false;

                std::vector<joint> joints(attachment.bones);
                for (auto bone = 1; bone < attachment.bones; ++bone)
                {
                    auto& joint = joints[bone];
                    joint.movable = input.movable[first + bone] != 0;
                    joint.parent = rig->get_bone_parent(bone);
                    joint.point = point((rig->get_bone_global_rest(bone).origin - state.head) * units);
                }
                first += attachment.bones;
                link_children(joints);

                for (auto i = 0; i < attachment.sources; ++i, ++source)
                {
                    auto& mesh = input.sources[source];
                    if (mesh.rig != attachment.rig || (mesh.role != mesh_role::rigged && mesh.role != mesh_role::rigid_candidate))
                        return false;

                    read_mesh(*rig, source, joints);
                }

                auto pivots = guides.locks(joints);
                hair_part binding {attachment.rig, {}};
                binding.joints.reserve(pivots.size());
                for (const auto& pivot : pivots)
                {
                    int parent = joints[pivot.bone].parent;
                    Basis inverse = parent < 0 ? Basis() : rig->get_bone_global_rest(parent).basis.inverse();
                    auto d = pivot.direction;
                    binding.joints.push_back({pivot.bone, pivot.start, pivot.end, Vector3(d.x, d.y, d.z), rig->get_bone_global_rest(pivot.bone).basis, inverse, static_cast<int>(pivot.root)});
                }

                state.parts.push_back(std::move(binding));
            }

            return first == input.bone_count && source == input.source_count;
        }
    };

    bool destinations(character_state& character, const fit_input& input)
    {
        auto* sheet = character.sheets.find(character.hair.sheet);
        if (!sheet || sheet->pending)
            return false;

        for (auto& stream : sheet->hair_draws)
        {
            if (stream.source >= input.source_count)
                return false;

            const auto& source = input.sources[stream.source];
            auto* node = ObjectDB::get_instance<MeshInstance3D>(ObjectID(source.node));
            auto* target = ObjectDB::get_instance<ArrayMesh>(ObjectID(source.destination));
            if (!node || !target || node->get_mesh().ptr() != target || stream.draw.surface >= target->get_surface_count())
                return false;

            stream.draw.mesh = source.destination;
        }

        return true;
    }

    bool fit(handle actor, hair_state& state, const fit_input& input)
    {
        if (!input.part_count)
            return true;

        auto* body = ObjectDB::get_instance<AACharacterRig>(ObjectID(state.body));
        auto* anchor = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.parts[0].rig));
        if (!body || !anchor || !anchor->get_bone_count())
            return false;

        const auto& root = anchor->get_bone_global_rest(0);
        if (root.basis.determinant() == 0 || input.world.basis.get_column(0).length_squared() == 0)
            return true;

        state.origin = input.world.origin;
        state.head = root.origin;
        state.inverse = root.affine_inverse();
        hair_fitting fitting {input, state, {}, {}};
        if (!fit_contacts(input, *body, state, fitting.guides))
            return true;

        if (!fitting.bind_parts())
            return false;

        auto& guides = fitting.guides;
        if (guides.particles.empty())
            return true;

        surface_pose pose;
        if (!read_pose(state, input.world, pose))
            return false;

        surface_pattern pattern {guides.particles.data(), guides.triangles.data(), static_cast<int>(guides.particles.size()), static_cast<int>(guides.triangles.size())};
        state.sheet = create_sheet(actor, pattern, pose, fiber_type::hair);
        if (!state.sheet)
            return false;

        for (const auto& stream : fitting.streams)
        {
            hair_surface surface {stream.vertices.ptr(), stream.weights.data(), stream.to_local, static_cast<int>(stream.vertices.size()), stream.surface, stream.source};
            if (bind_hair(actor, state.sheet, pattern, surface) < 0)
            {
                destroy_sheet(actor, std::exchange(state.sheet, 0));
                return false;
            }
        }

        return true;
    }
}

bool hair_bind(handle actor, character_state& character, const binding_input& binding)
{
    if (!binding.payload || binding.size != sizeof(hair::fit_input))
        return false;

    auto& input = *static_cast<const hair::fit_input*>(binding.payload);
    if (input.part_count < 0 || input.source_count < 0 || input.bone_count < 0 || (input.part_count && !input.parts) || (input.source_count && !input.sources) || (input.bone_count && !input.movable))
        return false;

    switch (static_cast<hair::binding_operation>(binding.operation))
    {
        case hair::binding_operation::destinations:
            return character.hair.body == binding.rig && hair::destinations(character, input);
        case hair::binding_operation::fit:
            {
                hair_state state {};
                state.body = binding.rig;
                state.frame = character.hair.frame;
                if (!hair::fit(actor, state, input))
                    return false;

                if (character.hair.sheet)
                    destroy_sheet(actor, character.hair.sheet);

                character.hair = std::move(state);
                return true;
            }
        default:
            return false;
    }
}

bool hair_change(handle actor, character_state& character, const simulation_change& change)
{
    auto& state = character.hair;
    switch (change.action)
    {
        case change_action::invalidate:
        case change_action::release:
            if (state.sheet)
                destroy_sheet(actor, state.sheet);

            state = hair::released(state.frame);
            return true;
        case change_action::reset:
            state.reset = true;
            return true;
        case change_action::run:
        case change_action::suspend:
            return true;
        case change_action::prime: default:
            return false;
    }
}

bool hair_submit(handle actor, character_state& character, const simulation_frame& frame)
{
    auto& state = character.hair;
    if (!state.sheet || !hair::can_advance(state.frame, frame.frame, frame.seconds))
        return true;

    surface_pose pose;
    if (!hair::read_pose(state, frame.world, pose))
        return false;

    pose.wind = float3(frame.wind);
    bool reset = state.reset || hair::reset_required(hair::point(state.origin), hair::point(frame.world.origin), frame.seconds);
    step_interval interval {std::min(frame.seconds, hair::maximum_delta), reset};
    if (!submit(actor, state.sheet, pose, interval))
        return false;

    state.frame = frame.frame;
    state.sampled = true;
    state.origin = frame.world.origin;
    state.reset = false;
    state.pending = true;
    return true;
}

bool hair_finish(handle actor, character_state& character)
{
    auto& state = character.hair;
    if (!state.pending)
        return true;

    state.pending = false;
    return deform(actor, {state.sheet, 0, nullptr, 0}) != 0;
}

bool hair_apply(handle actor, character_state& character, const simulation_frame& frame)
{
    const auto& state = character.hair;
    if (!state.sheet)
        return true;

    for (const auto& part : state.parts)
    {
        if (part.rig != frame.rig)
            continue;

        if (!hair_submit(actor, character, frame) || !hair_finish(actor, character))
            return false;

        if (!state.sampled || part.joints.empty())
            return true;

        return deform(actor, {state.sheet, part.rig, part.joints.data(), static_cast<int>(part.joints.size())}) != 0;
    }

    return true;
}
