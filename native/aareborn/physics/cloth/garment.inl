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

    step_interval interval {elapsed, state.reset, state.redrape, frame.frame, character.warming};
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
            cloth::point3 target = cloth::xyz(inverse.xform(rest.origin) * state.units);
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
