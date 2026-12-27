int cut(const Timeline<CameraKey>& track, double from, float to)
{
    for (int i = track.previous(to); i > 0 && track.keys[i].frame > from; --i)
    {
        if (track.keys[i].frame == track.keys[i - 1].frame + 1)
            return 1;
    }

    return 0;
}

void camera(const Timeline<CameraKey>& track, float frame, CameraPose& pose)
{
    auto [start, end, fraction] = track.locate(frame);
    pose = track.keys[start].sample.pose;
    if (track.keys[end].frame - track.keys[start].frame <= 1)
        return;

    const CameraKey& to = track.keys[end].sample;
    pose.target = to.curves.position(pose.target, to.pose.target, fraction);
    pose.rotation = pose.rotation.lerp(to.pose.rotation, to.curves.rotation.map(fraction));
    pose.distance = to.distance.interpolate(pose.distance, to.pose.distance, fraction);

    if (!pose.perspective || (to.pose.fov > 0 && to.pose.fov < 180))
        pose.fov = to.fov.interpolate(pose.fov, to.pose.fov, fraction);
}

struct CameraPlacement
{
    Transform3D placement;
    Vector3 offset, current, rest;
    float scale;
    int count, actor_count, focus_group;
    const aa::camera_performer* actors;
};

static_assert(sizeof(CameraPlacement) == 112);

void group_focus(CameraPlacement& shot)
{
    aa::camera_focus focus;
    for (auto i = 0; i < shot.actor_count; ++i)
    {
        const auto& actor = shot.actors[i];
        if (actor.focus_group != shot.focus_group || (actor.bones[0] < 0 && actor.bones[1] < 0))
            continue;

        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(actor.rig));
        auto* node = ObjectDB::get_instance<Node3D>(ObjectID(actor.node));
        auto* pivot = ObjectDB::get_instance<Node3D>(ObjectID(actor.pivot));
        if (!rig || !node || !pivot)
            continue;

        const auto& placement = pivot->get_global_transform();
        focus.world = node->get_global_transform();
        focus.offset = actor.offset;
        focus.basis = focus.offset == Vector3() ? Basis() : placement.basis;
        focus.reference = actor.has_reference ? actor.reference : Vector3();
        focus.pivot = actor.has_reference ? placement.origin : Vector3();
        focus.accumulate(*rig, actor.bones[0], actor.bones[1]);
        ++shot.count;
    }

    shot.current = focus.current;
    shot.rest = focus.rest;
}

void orbit(uint64_t id, const Timeline<CameraKey>& track, float frame, CameraPlacement& shot)
{
    CameraPose pose;
    camera(track, frame, pose);
    auto* camera = ObjectDB::get_instance<Camera3D>(ObjectID(id));
    if (!camera)
        return;

    if (shot.actor_count)
        group_focus(shot);

    const auto& placement = shot.placement;
    const float scale = shot.scale;
    Basis axes = Basis::from_euler(Vector3(pose.rotation.x, pose.rotation.y, -pose.rotation.z));
    float distance = -pose.distance * scale;
    Vector3 target = Vector3(pose.target.x, pose.target.y, -pose.target.z) * scale;

    if (!pose.perspective && distance < 0)
        axes = Basis(-axes.get_column(0), -axes.get_column(1), axes.get_column(2));

    float width = Math::abs(distance) * placement.basis.get_column(0).length();
    auto transform = aa::compose(placement, Transform3D(axes, target + axes.get_column(2) * distance)).orthonormalized();
    if (shot.count)
    {
        shot.current /= static_cast<float>(shot.count);
        transform.origin += shot.current - shot.rest / static_cast<float>(shot.count);
    }
    else
    {
        transform.origin += placement.basis.xform(shot.offset);
    }

    if (camera->get_transform() != transform)
        camera->set_transform(transform);

    const auto aspect = pose.perspective ? Camera3D::KEEP_HEIGHT : Camera3D::KEEP_WIDTH;
    if (camera->get_keep_aspect_mode() != aspect)
        camera->set_keep_aspect_mode(aspect);

    if (pose.perspective)
        camera->set_perspective(pose.fov, camera->get_near(), camera->get_far());
    else
        camera->set_orthogonal(width == 0 ? camera->get_near() : width, camera->get_near(), camera->get_far());
}
