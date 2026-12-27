struct Adjustment
{
    struct Endpoint
    {
        Quaternion rotation;
        Vector3 position, scale;
    } first, last;

    int percent, mode;

    enum Mode
    {
        move = 1,
        rotate = 2,
        scale = 4
    };
};

static_assert(sizeof(Adjustment) == 88);

void apply_scale(Basis& basis, Vector3 target)
{
    const auto scale = basis.get_scale_abs();
    for (auto axis = 0; axis < 3; ++axis)
        target[axis] = scale[axis] == 0 ? 0 : target[axis] / scale[axis];

    basis = basis.scaled_local(target);
}

struct HairScale
{
    Transform3D rest;
    Vector3 first, last;
    Transform3D pose;
};

static_assert(sizeof(HairScale) == 120);

void scale_hair(HairScale* tracks, int count, int percent)
{
    const float blend = percent * .01f;
    for (auto i = 0; i < count; ++i)
    {
        auto& track = tracks[i];
        track.pose = track.rest;
        apply_scale(track.pose.basis, track.first.lerp(track.last, blend));
    }
}

void adjust(Transform3D& local, const Adjustment* changes, int count)
{
    for (auto i = 0; i < count; ++i)
    {
        const auto& change = changes[i];
        const float blend = change.percent * .01f;
        if (change.mode & Adjustment::move)
            local.origin = change.first.position.lerp(change.last.position, blend);

        if (change.mode & Adjustment::rotate)
        {
            const auto rotation = change.first.rotation.slerp(change.last.rotation, blend).normalized();
            local.basis = Basis(rotation).scaled_local(local.basis.get_scale_abs());
        }

        if (change.mode & Adjustment::scale)
            apply_scale(local.basis, change.first.scale.lerp(change.last.scale, blend));
    }
}

void scale_eye(Transform3D& local, int width, int height)
{
    const float horizontal = width * .01f;
    const float vertical = height * .01f;
    local.basis = local.basis.scaled_local(Vector3(.85f + horizontal * .25f, .80f + vertical * .20f, .50f + vertical * .55f));
}
