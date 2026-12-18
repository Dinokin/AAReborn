bool deform(handle actor, handle id)
{
    simulation_sheet* sheet = lookup(actor, id);
    if (!sheet)
        return false;

    if (sheet->pending)
        complete(actor, id);

    if (sheet->gpu)
        return sheet->gpu->dispatch(sheet->positions, sheet->simulation);

    for (const auto& stream : sheet->streams)
    {
        if (!stream.upload())
            return false;
    }

    return true;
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
            return {0, 0, 0};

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

secondary_frame part_frame(const Vector3& center, const Basis& axes, const Vector3& contact, float radius)
{
    const auto q = axes.get_rotation_quaternion();
    return {float3(center), {q.x, q.y, q.z, q.w}, float3(contact), radius};
}