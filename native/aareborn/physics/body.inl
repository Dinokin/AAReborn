#pragma once
enum class body_op : int32_t
{
    fit = 0,
    draw = 1,
    settings = 2
};

enum class layer_role : int32_t
{
    clothing = 0,
    body = 1,
    ribbon = 2,
    pendant = 3
};

struct region_input
{
    int32_t root, tip, start, end, mask;
};

struct layer_input
{
    uint64_t mesh, skin;
    layer_role role;
    piece_shape shape;
    uint64_t destination;
};

struct body_input
{
    const region_input* regions;
    layer_input* meshes;
    int32_t region_count, mesh_count;
};

struct swing_input
{
    uint64_t placement, target;
    const uint64_t* meshes;
    int32_t count;
    secondary_kind kind;
    float scale;
    int32_t single;
};

static_assert(sizeof(region_input) == 20 && offsetof(region_input, mask) == 16);
static_assert(sizeof(layer_input) == 32 && offsetof(layer_input, destination) == 24);
static_assert(sizeof(body_input) == 24 && offsetof(body_input, region_count) == 16);
static_assert(sizeof(body_settings) == 8 && sizeof(swing_input) == 40 && offsetof(swing_input, kind) == 28);

struct body_fitter
{
    AACharacterRig& rig;
    const body_input& input;
    region_layers layers[region_limit];
    std::vector<Transform3D> fitted;
    std::vector<int> groups;
    std::vector<dynamic_part> parts;

    void fit_piece(int index, const fit_surface& surface, const Skin& skin)
    {
        auto& layer = input.meshes[index];
        int bind = -1;
        float top = 0;
        std::vector<Vector3> points(surface.vertices.size());
        AABB box;
        for (auto vertex = 0; vertex < surface.vertices.size(); ++vertex)
        {
            Vector3 point;
            int first = vertex * surface.stride;
            int strongest = first;
            for (int slot = first; slot < first + surface.stride; ++slot)
            {
                float weight = surface.weights[slot];
                if (weight <= 0)
                    continue;

                if (weight > surface.weights[strongest])
                    strongest = slot;

                point += fitted[surface.bones[slot]].xform(surface.vertices[vertex]) * weight;
            }

            points[vertex] = point;
            if (bind < 0 || point.y > top)
            {
                bind = surface.bones[strongest];
                top = point.y;
            }

            if (vertex == 0)
                box.position = point;

            box.expand_to(point);
        }

        if (bind < 0)
            return;

        int bone = skin.get_bind_bone(bind);
        const auto& basis = fitted[bind].basis;
        if (bone < 0 || bone >= rig.get_bone_count() || Math::is_zero_approx(basis.determinant()))
            return;

        layer.shape = classify_piece(Vec3(float3(box.size)));
        if (layer.shape == piece_shape::excluded)
            return;

        float length = box.size.y * body_units;
        const auto& rest = rig.world<true>(bone);
        auto& part = parts.emplace_back();
        secondary_kind kind = layer.role == layer_role::ribbon ? secondary_kind::ribbon : secondary_kind::pendant;
        part.motion.fit = {kind, std::clamp(length * .1f, .003f, .016f), length, 0, 1};
        part.bone = bone;
        part.source = index;
        part.axes = rest.basis.orthonormalized().inverse();
        part.pivot = rest.affine_inverse().xform(box.get_center() + Vector3(0, box.size.y * .5f, 0));
        part.to_local = basis.inverse();
        part.points.reserve(points.size());
        top = box.get_end().y;
        for (auto vertex = 0; vertex < static_cast<int>(points.size()); ++vertex)
            part.points.push_back({surface.vertices[vertex], piece_freedom(kind, (top - points[vertex].y) / box.size.y)});
    }

    void measure(const fit_surface& surface, body_layer* coverage) const
    {
        for (auto vertex = 0; vertex < surface.vertices.size(); ++vertex)
        {
            float influence[region_limit + 1] {};
            Vector3 point;
            int first = vertex * surface.stride;
            for (int slot = first; slot < first + surface.stride; ++slot)
            {
                float weight = surface.weights[slot];
                if (weight <= 0)
                    continue;

                int bind = surface.bones[slot];
                influence[groups[bind]] += weight;
                point += fitted[bind].xform(surface.vertices[vertex]) * weight;
            }

            Vec3 sample(float3(point));
            for (auto region = 0; region < input.region_count; ++region)
                coverage[region].include(sample, influence[region + 1]);
        }
    }

    bool read(int index)
    {
        auto& layer = input.meshes[index];
        layer.shape = piece_shape::excluded;
        const auto mesh = ObjectDB::get_instance<Mesh>(ObjectID(layer.mesh));
        const auto skin = ObjectDB::get_instance<Skin>(ObjectID(layer.skin));
        if (!mesh || !skin || layer.role < layer_role::clothing || layer.role > layer_role::pendant)
            return false;

        bool decoration = layer.role == layer_role::ribbon || layer.role == layer_role::pendant;
        if (decoration && (mesh->get_surface_count() != 1 || mesh->get_blend_shape_count() != 0 || !Object::cast_to<ArrayMesh>(mesh)))
            return true;

        int count = skin->get_bind_count();
        groups.assign(count, 0);
        bool relevant = decoration;
        if (!decoration)
            for (auto bind = 0; bind < count; ++bind)
            {
                int bone = skin->get_bind_bone(bind);
                if (bone < 0 || bone >= rig.get_bone_count())
                    continue;

                for (auto region = 0; region < input.region_count; ++region)
                {
                    const auto& joints = input.regions[region];
                    if (bone == joints.root || bone == joints.tip)
                    {
                        groups[bind] = region + 1;
                        relevant = true;
                    }
                }
            }

        if (!relevant || !fit_skin(rig, *skin, fitted))
            return true;

        body_layer coverage[region_limit];
        for (auto surface = 0; surface < mesh->get_surface_count(); ++surface)
        {
            fit_surface geometry;
            if (!geometry.read(*mesh, surface, count) || !geometry.stride)
                continue;

            if (decoration)
                fit_piece(index, geometry, *skin);
            else
                measure(geometry, coverage);
        }

        for (auto region = 0; region < input.region_count; ++region)
            layers[region].add(coverage[region], layer.role == layer_role::body);

        return true;
    }

    bool fit(float flexibility)
    {
        parts.reserve(input.region_count);
        for (auto mesh = 0; mesh < input.mesh_count; ++mesh)
        {
            if (!read(mesh))
                return false;
        }

        // Tissue modifies joints used by decorations, so keep the original region order ahead of all draws.
        for (int index = input.region_count - 1; index >= 0; --index)
        {
            const auto& region = input.regions[index];
            if (layers[index].layers.empty() || region.root < 0 || region.tip < 0)
                continue;

            int count = rig.get_bone_count();
            if (region.root >= count || region.tip >= count || region.start >= count || region.end >= count || rig.get_bone_parent(region.root) < 0)
                return false;

            constexpr auto arm_scale = .16f;
            constexpr auto leg_scale = .21f;
            Vec3 root(float3(rig.world<true>(region.root).origin));
            Vec3 tip(float3(rig.world<true>(region.tip).origin));
            auto& part = *parts.emplace(parts.begin());
            part.bone = region.root;
            part.tip = region.tip;
            part.start = region.start;
            part.end = region.end;
            part.mask = region.mask;
            bool chest = region.mask == 0;
            part.contact_scale = chest ? arm_scale : leg_scale;
            part.motion.fit = layers[index].fit(root, tip, chest ? flexibility : 1);
            part.motion.fit.chest = chest;
            if (!chest)
                part.axes = Basis::from_scale(Vector3(-1, 1, -1));
        }

        return true;
    }
};

bool attach_decorations(std::vector<dynamic_part>& parts, const body_input& input)
{
    for (auto& part : parts)
    {
        if (part.source < 0)
            continue;

        if (part.source >= input.mesh_count || part.draw.mesh)
            return false;

        uint64_t target = input.meshes[part.source].destination;
        if (!target)
            continue;

        auto mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(target));
        if (!mesh || mesh->get_surface_count() != 1 || static_cast<size_t>(mesh->surface_get_array_len(0)) != part.points.size())
            return false;

        part.draw = dynamic_draw(target, 0, part.points.size() * sizeof(Vector3));
    }

    parts.erase(std::remove_if(parts.begin(), parts.end(), [](const dynamic_part& part) { return part.source >= 0 && !part.draw.mesh; }), parts.end());

    return true;
}

void change_swings(handle actor, body_state& body, uint64_t target, bool release)
{
    auto& swings = body.swings;
    for (auto it = swings.begin(); it != swings.end();)
    {
        if (target && it->target != target)
        {
            ++it;
            continue;
        }

        reset_part(actor, it->motion);
        if (auto swing = ObjectDB::get_instance<Node3D>(ObjectID(it->target)))
            swing->set_basis(Basis());

        if (release)
            it = swings.erase(it);
        else
            ++it;
    }
}

bool bind_swing(handle actor, body_state& body, uint64_t rig, const swing_input& input)
{
    if (input.count < 0 || (input.count && !input.meshes) || (input.single && input.count != 1))
        return false;

    if (input.kind != secondary_kind::ribbon && input.kind != secondary_kind::pendant)
        return false;

    if (!ObjectDB::get_instance<Node3D>(ObjectID(input.placement)) || !ObjectDB::get_instance<Node3D>(ObjectID(input.target)))
        return false;

    float height = 0;
    for (auto index = 0; index < input.count; ++index)
    {
        auto mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(input.meshes[index]));
        if (!mesh)
            return false;

        float size = mesh->get_aabb().size.y;
        height = input.single ? size : std::max(height, size * mesh->get_scale().y);
    }

    change_swings(actor, body, input.target, true);
    body.swings.push_back({rig, input.placement, input.target, {mount_fit(input.kind, height, input.scale)}});

    return true;
}

bool body_change(handle actor, character_state& character, const simulation_change& change)
{
    auto& body = character.body;
    if (change.part == simulation_part::mount)
    {
        if (change.action != change_action::run)
            change_swings(actor, body, change.target, change.action == change_action::release);

        return true;
    }

    switch (change.action)
    {
        case change_action::run:
            break;
        case change_action::invalidate:
            body.dirty = true;
            break;
        case change_action::reset:
        case change_action::suspend:
        case change_action::release:
            for (auto& part : character.bindings)
                reset_part(actor, part.motion);

            if (change.action == change_action::release)
            {
                character.bindings.clear();
                body.rig = 0;
                body.dirty = true;
            }

            break;
        default:
            return false;
    }

    return true;
}

bool body_bind(handle actor, character_state& character, const binding_input& input)
{
    auto rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
    if (!input.payload || !rig)
        return false;

    auto& body = character.body;
    if (input.part == simulation_part::mount)
        return input.size == sizeof(swing_input) && bind_swing(actor, body, input.rig, *static_cast<const swing_input*>(input.payload));

    auto operation = static_cast<body_op>(input.operation);
    if (operation == body_op::settings)
    {
        if (input.size != sizeof(body_settings))
            return false;

        const auto& settings = *static_cast<const body_settings*>(input.payload);
        if (!(settings.flexibility > 0) || !std::isfinite(settings.flexibility))
            return false;

        body.settings = settings;

        return true;
    }

    if (input.size != sizeof(body_input))
        return false;

    const auto& geometry = *static_cast<const body_input*>(input.payload);
    if (geometry.region_count < 0 || geometry.region_count > region_limit || (geometry.region_count && !geometry.regions) || geometry.mesh_count < 0 || (geometry.mesh_count && !geometry.meshes))
        return false;

    if (operation == body_op::draw)
    {
        if (input.rig != body.rig || !body.dirty || !attach_decorations(character.bindings, geometry))
            return false;

        body.dirty = false;
        return true;
    }

    if (operation != body_op::fit)
        return false;

    body_fitter fitter {*rig, geometry};
    if (!fitter.fit(body.settings.flexibility))
        return false;

    for (auto& part : character.bindings)
        reset_part(actor, part.motion);

    character.bindings = std::move(fitter.parts);
    body.rig = input.rig;
    body.dirty = !character.bindings.empty() && character.bindings.back().source >= 0;

    return true;
}

template<bool tissue>
bool body_step(character_state& character, const simulation_frame& frame, bone_hierarchy<aa_local_pose, Transform3D>& rig)
{
    auto& body = character.body;
    if (body.dirty || body.rig != frame.rig || character.bindings.empty())
        return true;

    if constexpr (!tissue)
        if (character.bindings.back().motion.fit.kind == secondary_kind::tissue)
            return true;

    const auto& basis = frame.world.basis;
    float scale = basis.get_column(0).length();
    if (scale == 0)
        return true;

    auto rotation = basis.orthonormalized();
    Transform3D physical(rotation.scaled(Vector3(body_units, body_units, body_units)), frame.world.origin * (body_units / scale));
    part_time time {frame.seconds, frame.frame};
    for (auto& part : character.bindings)
    {
        if constexpr (tissue)
        {
            if (part.motion.fit.kind != secondary_kind::tissue)
                break;
        }
        else if (part.motion.fit.kind == secondary_kind::tissue)
        {
            continue;
        }

        if (!prepare_part(frame.actor, part, body.settings))
            continue;

        auto& fit = part.motion.fit;
        if constexpr (tissue)
        {
            auto tip = rig.get_bone_global_pose(part.tip).origin;
            auto parent = rig.get_bone_global_pose(rig.get_bone_parent(part.bone)).basis;
            auto axes = parent.orthonormalized() * part.axes;
            Vector3 contact;
            float radius = 0;
            if (part.start >= 0 && part.end >= 0)
            {
                auto start = rig.get_bone_global_pose(part.start).origin;
                auto segment = rig.get_bone_global_pose(part.end).origin - start;
                float fraction = std::clamp(segment.dot(tip - start) / std::max(segment.length_squared(), .0001f), 0.f, 1.f);
                contact = physical.xform(start + segment * fraction);
                radius = std::min(fit.radius, segment.length() * body_units * part.contact_scale);
            }

            constexpr auto root_share = .4f;
            auto pose = part_frame(physical.xform(tip), rotation * axes, contact, radius);
            auto displacement = axes.xform(vector3(step_part(frame.actor, part.motion, pose, time))) / body_units;
            rig.modify(part.bone).local.origin += parent.inverse().xform(displacement) * root_share;
            auto root = rig.get_bone_global_pose(part.bone).basis;
            rig.modify(part.tip).local.origin += root.inverse().xform(displacement) * (1.f - root_share);
        }
        else
        {
            auto bone = rig.get_bone_global_pose(part.bone);
            auto axes = bone.basis.orthonormalized() * part.axes;
            auto pose = part_frame(physical.xform(bone.xform(part.pivot)), rotation * axes);
            auto offset = part.to_local.xform(vector3(step_part(frame.actor, part.motion, pose, time)) + Vector3(0, fit.depth, 0)) / body_units;
            auto* output = part.draw.output();
            for (const auto& point : part.points)
                *output++ = float3(point.rest + offset * point.weight);

            if (!part.draw.upload())
                return false;
        }
    }

    return true;
}

bool body_swing(handle actor, character_state& character, const simulation_frame& frame)
{
    for (auto& swing : character.body.swings)
    {
        if (swing.rig != frame.rig)
            continue;

        auto placement = ObjectDB::get_instance<Node3D>(ObjectID(swing.placement));
        auto target = ObjectDB::get_instance<Node3D>(ObjectID(swing.target));
        if (!placement || !target)
            return false;

        const auto rest = placement->get_global_transform();
        auto space = swing_space::from(rest.basis.determinant(), frame.world.basis.get_column(0).length());
        if (space.scale == 0)
            continue;

        auto rotation = rest.basis.orthonormalized();
        if (space.mirrored)
            rotation *= Basis::FLIP_X;

        auto pose = part_frame(rest.origin * space.scale, rotation);
        auto tip = vector3(space.tip(step_part(actor, swing.motion, pose, {frame.seconds, frame.frame})));
        if (!tip.is_zero_approx())
            target->set_quaternion(Quaternion(Vector3(0, -1, 0), tip.normalized()));
    }

    return true;
}
