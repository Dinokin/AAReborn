int deform(handle actor, const deformation& input)
{
    simulation_sheet* sheet = lookup(actor, input.sheet);
    if (!sheet)
        return 0;

    if (sheet->pending)
        complete(actor, input.sheet);

    if (!input.count)
    {
        if (sheet->gpu)
            return sheet->gpu->dispatch(sheet->positions);

        for (const auto& stream : sheet->streams)
            if (!stream.upload())
                return 0;

        for (const auto& stream : sheet->hair_draws)
            if (!stream.draw.upload())
                return 0;

        return 1;
    }

    auto rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
    if (!rig || !input.joints)
        return 0;

    auto center = [sheet](int index)
    {
        const Float3* pair = sheet->positions.data() + index;
        return Vector3(pair[0].x + pair[1].x, pair[0].y + pair[1].y, pair[0].z + pair[1].z) * .5f;
    };

    Basis previous;
    for (int i = 0; i < input.count; ++i)
    {
        const auto& joint = input.joints[i];
        if (uint32_t(joint.bone) >= uint32_t(rig->get_bone_count()) || uint32_t(joint.start) >= sheet->positions.size() - 1 || uint32_t(joint.end) >= sheet->positions.size() - 1)
            return 0;

        Vector3 direction = center(joint.end) - center(joint.start);
        if (direction.length_squared() < 1e-10f)
            continue;

        Basis swing(Quaternion(joint.direction, direction.normalized()));
        Basis local = joint.parent_inverse * (joint.root ? swing : previous.transposed() * swing) * joint.rest;
        auto& pose = rig->modify(joint.bone);
        pose.rotation = local.get_rotation_quaternion();
        pose.dirty = true;
        previous = swing;
    }

    return 1;
}


void reset_part(handle actor, part_motion& part)
{
    if (part.handle)
    {
        destroy_part(actor, std::exchange(part.handle, 0));
        part.simulation = nullptr;
        part.frame = UINT64_MAX;
    }
}

bool prepare_part(handle actor, dynamic_part& part, const body_settings& settings)
{
    if (settings.mask & part.mask)
    {
        reset_part(actor, part.motion);
        return false;
    }

    if (part.motion.fit.chest && part.motion.fit.flexibility != settings.flexibility)
    {
        reset_part(actor, part.motion);
        part.motion.fit.flexibility = settings.flexibility;
    }

    return true;
}

struct part_time
{
    double seconds;
    uint64_t frame;
};

Float3 step_part(handle actor, part_motion& part, const secondary_frame& pose, part_time time)
{
    constexpr auto teleport_squared = .25f;
    constexpr auto max_interval = .1;
    if (part.simulation && (Vec3(part.simulation->previous.center) - Vec3(pose.center)).LengthSq() > teleport_squared)
        reset_part(actor, part);

    bool advance = time.seconds > 0;
    if (!part.handle)
    {
        part.handle = create_part(actor, part.fit, pose);
        if (!part.handle)
            return {0, part.fit.kind == secondary_kind::tissue ? 0 : -part.fit.depth, 0};

        part.simulation = scene->actors.find(actor)->parts.find(part.handle);
        time.seconds = 0;
    }
    else
        if (time.seconds <= 0 || part.frame == time.frame) { return part.offset; }

    part.simulation->advance(pose, std::min(time.seconds, max_interval), part.offset);
    if (advance)
        part.frame = time.frame;

    return part.offset;
}

secondary_frame part_frame(const Vector3& center, const Basis& axes, const Vector3& contact = {}, float radius = 0)
{
    const auto q = axes.get_rotation_quaternion();
    return {float3(center), {q.x, q.y, q.z, q.w}, float3(contact), radius};
}
