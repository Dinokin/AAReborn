#pragma once
enum class body_op : int32_t
{
    fit = 0,
    settings = 2
};

enum class layer_role : int32_t
{
    clothing = 0,
    body = 1
};

struct region_input
{
    int32_t root, tip, start, end, mask;
};

struct layer_input
{
    uint64_t mesh, skin;
    layer_role role;
};

struct body_input
{
    const region_input* regions;
    const layer_input* meshes;
    int32_t region_count, mesh_count;
};

static_assert(sizeof(region_input) == 20 && offsetof(region_input, mask) == 16);
static_assert(sizeof(layer_input) == 24 && offsetof(layer_input, role) == 16);
static_assert(sizeof(body_input) == 24 && offsetof(body_input, region_count) == 16);
static_assert(sizeof(body_settings) == 8);

struct body_fitter
{
    AACharacterRig& rig;
    const body_input& input;
    region_layers layers[region_limit];
    std::vector<Transform3D> fitted;
    std::vector<int> groups;
    std::vector<dynamic_part> parts;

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
        const auto mesh = ObjectDB::get_instance<Mesh>(ObjectID(layer.mesh));
        const auto skin = ObjectDB::get_instance<Skin>(ObjectID(layer.skin));
        if (!mesh || !skin || layer.role < layer_role::clothing || layer.role > layer_role::body)
            return false;

        int count = skin->get_bind_count();
        groups.assign(count, 0);
        auto relevant = false;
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

        for (auto index = 0; index < input.region_count; ++index)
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
            auto& part = parts.emplace_back();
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

bool body_change(handle actor, character_state& character, const simulation_change& change)
{
    auto& body = character.body;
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

    if (operation != body_op::fit)
        return false;

    body_fitter fitter {*rig, geometry};
    if (!fitter.fit(body.settings.flexibility))
        return false;

    for (auto& part : character.bindings)
        reset_part(actor, part.motion);

    character.bindings = std::move(fitter.parts);
    body.rig = input.rig;
    body.dirty = false;

    return true;
}

void body_step(character_state& character, const simulation_frame& frame, bone_hierarchy<aa_local_pose, Transform3D>& rig)
{
    auto& body = character.body;
    if (body.dirty || body.rig != frame.rig || character.bindings.empty())
        return;

    const auto& basis = frame.world.basis;
    float scale = basis.get_column(0).length();
    if (scale == 0)
        return;

    auto rotation = basis.orthonormalized();
    Transform3D physical(rotation.scaled(Vector3(body_units, body_units, body_units)), frame.world.origin * (body_units / scale));
    part_time time {frame.seconds, frame.frame};
    for (auto& part : character.bindings)
    {
        if (!prepare_part(frame.actor, part, body.settings))
            continue;

        auto& fit = part.motion.fit;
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
}