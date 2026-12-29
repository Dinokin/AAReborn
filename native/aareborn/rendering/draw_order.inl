struct shadow_pair
{
    uint64_t source, caster;
};

void sync_casters(const shadow_pair* pairs, int count)
{
    for (auto i = 0; i < count; ++i)
    {
        auto* source = ObjectDB::get_instance<MeshInstance3D>(ObjectID(pairs[i].source));
        auto* caster = ObjectDB::get_instance<MeshInstance3D>(ObjectID(pairs[i].caster));
        if (!source || !caster)
            continue;

        const Ref<Mesh> mesh = source->get_mesh();
        if (caster->get_mesh() != mesh)
            caster->set_mesh(mesh);

        copy_shapes(*source, *caster);
    }
}


struct draw_command
{
    uint64_t instance, mesh, skin, shape_target;
    int first, count;
    float depth;
    int shapes, offset;
};

static_assert(sizeof(draw_command) == 56);

struct draw_surface
{
    uint64_t passes[2], material;
};

struct draw_transform
{
    uint64_t instance;
    int parent, visible, drawable;
    float depth;
    Transform3D world;
};

static_assert(sizeof(draw_transform) == 72);

Vector3 update_branches(draw_transform* branches, int count, uint64_t camera_id)
{
    auto* camera = ObjectDB::get_instance<Camera3D>(ObjectID(camera_id));
    const auto view = camera->is_inside_tree() ? camera->get_camera_transform() : camera->get_transform();
    const auto eye = view.origin;
    const bool orthographic = camera->get_projection() == Camera3D::PROJECTION_ORTHOGONAL;
    const float near_plane = camera->get_near();
    const Vector3 forward_axis = -view.basis.get_column(2);

    for (auto i = 1; i < count; ++i)
    {
        auto& branch = branches[i];
        const auto& parent = branches[branch.parent];
        branch.visible = parent.visible;
        if (!branch.visible)
            continue;

        if (!branch.instance)
        {
            branch.world = parent.world;
            continue;
        }

        auto* node = ObjectDB::get_instance<Node3D>(ObjectID(branch.instance));
        branch.visible = node && node->is_visible();
        if (!branch.visible)
            continue;

        branch.world = aa::compose(parent.world, node->get_transform());
        if (branch.drawable)
        {
            const auto displacement = branch.world.origin - eye;
            branch.depth = orthographic ? forward_axis.dot(displacement) - near_plane : displacement.length();
        }
    }

    return eye;
}

struct draw_view
{
    uint64_t camera;
    Vector3 eye;
    int count;
};

struct draw_bounds
{
    uint64_t rig;
    int branch, bone;
    float distance;
    Transform3D world;
    Vector3 minimum, maximum;
};

struct draw_batch
{
    draw_command* commands;
    const draw_surface* surfaces;
    const int* order;
    int count;
};

static_assert(sizeof(draw_view) == 24 && sizeof(draw_bounds) == 96 && sizeof(draw_batch) == 32);

struct draw_cursor
{
    int frame, offset;
};

int update_transforms(draw_transform* branches, int count, draw_bounds* bounds, const draw_view& view)
{
    const auto eye = branches ? update_branches(branches, count, view.camera) : view.eye;
    uint64_t current = 0;
    AACharacterRig* rig = nullptr;
    for (auto i = 0; i < view.count; ++i)
    {
        auto& entry = bounds[i];
        if (branches && !branches[entry.branch].visible)
            continue;

        if (entry.rig && entry.rig != current)
        {
            current = entry.rig;
            rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(current));
        }

        if (entry.rig && (!rig || static_cast<unsigned>(entry.bone) >= static_cast<unsigned>(rig->get_bone_count())))
            return i;

        const auto& parent = branches ? branches[entry.branch].world : entry.world;
        const auto world = entry.rig ? aa::compose(parent, rig->get_bone_global_pose(entry.bone)) : branches ? aa::compose(parent, entry.world) : entry.world;
        entry.distance = eye.distance_to(world.xform(entry.minimum)) + eye.distance_to(world.xform(entry.maximum));
    }

    return -1;
}

template <class T>
uint64_t resource_id(const Ref<T>& resource)
{
    return resource.is_valid() ? static_cast<uint64_t>(resource->get_instance_id()) : 0;
}

struct shape_targets
{
    static constexpr auto capacity = 3;
    MeshInstance3D* meshes[capacity];
    int count = 0;

    void sync(MeshInstance3D& source) const
    {
        if (count == 0)
            return;

        if (count == 1)
        {
            copy_shapes(source, *meshes[0]);
            return;
        }

        int limits[capacity];
        auto maximum = 0;
        for (auto target = 0; target < count; ++target)
        {
            limits[target] = meshes[target]->get_blend_shape_count();
            maximum = std::max(maximum, limits[target]);
        }

        maximum = std::min(maximum, source.get_blend_shape_count());
        for (auto slot = 0; slot < maximum; ++slot)
        {
            const auto weight = source.get_blend_shape_value(slot);
            for (auto target = 0; target < count; ++target)
            {
                if (slot < limits[target])
                    set_weight(*meshes[target], slot, weight);
            }
        }
    }
};

draw_cursor submit_draws(const draw_batch* batch, draw_cursor cursor)
{
    for (; cursor.frame < batch->count; ++cursor.frame)
    {
        auto& command = batch->commands[batch->order[cursor.frame]];
        if (!command.instance)
            break;

        auto* source = ObjectDB::get_instance<MeshInstance3D>(ObjectID(command.instance));
        if (!source || resource_id(source->get_mesh()) != command.mesh || resource_id(source->get_skin()) != command.skin)
            break;

        // A depth change invalidates the previous offset. Keep counting hidden overlay slots for later draws.
        const bool unchanged = !command.shapes && command.offset == cursor.offset;
        command.offset = cursor.offset;
        int offset = cursor.offset;
        for (auto i = 0; i < command.count; ++i)
        {
            const auto& surface = batch->surfaces[command.first + i];
            if (resource_id(source->get_active_material(i)) != surface.material)
                return cursor;

            if (unchanged)
            {
                offset += 1 + (surface.passes[1] != 0);
                continue;
            }

            shape_targets targets;
            for (uint64_t pass : surface.passes)
            {
                if (!pass)
                    continue;

                auto* draw = ObjectDB::get_instance<MeshInstance3D>(ObjectID(pass));
                float depth = command.depth + offset++;
                if (draw->get_sorting_offset() != depth)
                    draw->set_sorting_offset(depth);

                if (command.shapes)
                    targets.meshes[targets.count++] = draw;
            }

            if (i + 1 == command.count && command.shape_target)
                targets.meshes[targets.count++] = ObjectDB::get_instance<MeshInstance3D>(ObjectID(command.shape_target));

            targets.sync(*source);
        }

        if (command.count == 0 && command.shape_target)
            copy_shapes(*source, *ObjectDB::get_instance<MeshInstance3D>(ObjectID(command.shape_target)));

        cursor.offset = offset;
    }

    return cursor;
}
