using Performer = aa::camera_performer;

struct Sightlines
{
    uint64_t camera;
    Vector3* points;
    Vector3 fallback;
    int count, performers;
    const Performer* actors;
    int actor_count;
};

void collect_points(Sightlines& view, const Performer& actor, Camera3D& camera, Vector<Plane>& planes)
{
    if (!actor.clearance)
        return;

    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(actor.rig));
    auto* node = ObjectDB::get_instance<Node3D>(ObjectID(actor.node));
    if (!rig || !node)
        return;

    const auto& world = node->get_global_transform();
    const int start = view.count;
    for (const int bone : actor.bones)
    {
        if (bone < 0)
            continue;

        const auto point = world.xform(rig->get_bone_global_pose(bone).origin);
        if (planes.is_empty())
            planes = camera.get_frustum();

        auto inside = true;
        for (auto i = 0; i < planes.size(); ++i)
        {
            if (planes[i].is_point_over(point))
            {
                inside = false;
                break;
            }
        }

        if (inside)
            view.points[view.count++] = point;
    }

    if (view.count == start)
        return;

    const int neck = actor.bones[0];
    const int spine = actor.bones[1];
    const int first = neck >= 0 ? neck : spine;
    const int second = spine >= 0 ? spine : first;
    view.fallback += first < 0 ? view.points[start] : world.xform((rig->get_bone_global_pose(first).origin + rig->get_bone_global_pose(second).origin) * .5f);
    ++view.performers;
}

struct CameraState
{
    double frame, obstructed;
    float source, fraction;
};

struct CameraRequest
{
    uint64_t sight, floor;
    double frame;
    Vector3 focus;
    int selected, cut;
    float source, scale;
};

static_assert(sizeof(CameraRequest) == 56 && sizeof(CameraState) == 24 && sizeof(Sightlines) == 56 && sizeof(Performer) == 88);

struct Clearance
{
    Camera3D& camera;
    RayCast3D& sight;
    RayCast3D& floor;
    const Sightlines& view;
    const Vector3 back;
    const float clip;
    const bool perspective;

    bool blocked(const Vector3& point, const Vector3& ray) const
    {
        if (sight.get_position() != point)
            sight.set_position(point);

        if (sight.get_target_position() != ray)
            sight.set_target_position(ray);

        sight.force_raycast_update();

        return sight.is_colliding();
    }

    int count_blocked(const Vector3& eye, int stop_at) const
    {
        auto count = 0;
        for (auto i = 0; i < view.count; ++i)
        {
            const auto ray = eye - view.points[i];
            const float depth = back.dot(ray);
            if (depth <= clip || blocked(view.points[i], perspective ? ray : back * depth))
            {
                ++count;
                if (count == stop_at)
                    break;
            }
        }

        return count;
    }

    Vector3 lift(Vector3 eye, float clearance) const
    {
        constexpr auto minimum_normal = .7f;
        const float reach = clearance / minimum_normal;
        const auto start = eye + Vector3(0, 2 * reach, 0);
        const Vector3 ray(0, -3 * reach, 0);
        if (floor.get_position() != start)
            floor.set_position(start);

        if (floor.get_target_position() != ray)
            floor.set_target_position(ray);

        floor.force_raycast_update();
        if (floor.is_colliding())
        {
            const float normal = floor.get_collision_normal().y;
            if (normal >= minimum_normal)
                eye.y = std::max(eye.y, floor.get_collision_point().y + clearance / normal);
        }

        return eye;
    }

    void clear_floor(const Vector3& authored, float clearance) const
    {
        const auto eye = camera.get_position();
        const auto raised = lift(eye, clearance);
        if (raised == eye)
            return;

        int fewest = count_blocked(raised, view.count);
        if (!fewest)
        {
            camera.set_position(raised);
            return;
        }

        auto sideways = camera.get_transform().basis.get_column(0);
        sideways.y = 0;
        sideways = sideways.normalized() * clearance;
        const Vector3 up(0, clearance, 0);
        auto best = raised;
        float distance = raised.distance_squared_to(authored);
        for (const auto& offset : {-sideways, sideways, up, up * 2.f})
        {
            const auto point = lift(raised + offset, clearance);
            const float squared = point.distance_squared_to(authored);
            const int stop_at = squared >= distance ? fewest : fewest + 1;
            if (stop_at == 0)
                continue;

            const int count = count_blocked(point, stop_at);
            if (count >= stop_at)
                continue;

            fewest = count;
            best = point;
            distance = squared;
        }

        camera.set_position(best);
    }

    void avoid(CameraState& state, const CameraRequest& shot, const Vector3& origin) const
    {
        const bool selected = shot.selected && back.dot(origin - shot.focus) > clip;
        if (!view.performers && (!selected || state.fraction >= 1))
        {
            state.frame = std::numeric_limits<double>::quiet_NaN();
            state.fraction = 1;
            return;
        }

        const auto focus = selected ? shot.focus : view.fallback / static_cast<float>(view.performers);
        const float depth = back.dot(origin - focus);
        if (depth <= clip)
        {
            state.frame = std::numeric_limits<double>::quiet_NaN();
            return;
        }

        const auto travel = perspective ? origin - focus : back * depth;
        const float clearance = std::max(clip * 2, shot.scale * .5f);
        const float minimum = std::min(1.f, clip * 2 / depth);
        const bool continuing = state.fraction < 1 && shot.frame >= state.frame && shot.source >= state.source && !shot.cut;
        float fraction = 1;
        if (continuing)
        {
            constexpr double fps = 30;
            constexpr double hold = .2 * fps;
            constexpr auto recovery = .25f;
            const double release = std::max(state.frame, state.obstructed + hold);
            const auto elapsed = static_cast<float>(std::max(0., shot.frame - release) / fps);
            fraction = std::max(minimum, 1 - (1 - state.fraction) * std::exp(-elapsed / recovery));
            if (Math::is_equal_approx(fraction, 1.f))
                fraction = 1;
        }

        const float released = fraction;
        constexpr auto passes = 3;
        for (auto pass = 0; pass < passes; ++pass)
        {
            const auto eye = origin - travel * (1 - fraction);
            float allowed = fraction;
            for (auto i = 0; i < view.count; ++i)
            {
                const auto point = view.points[i];
                const float eye_depth = back.dot(eye - point);
                if (eye_depth <= clip)
                    continue;

                const auto ray = perspective ? eye - point : back * eye_depth;
                if (!blocked(point, ray))
                    continue;

                auto normal = sight.get_collision_normal();
                if (normal.dot(ray) > 0)
                    normal = -normal;

                const float incidence = -normal.dot(travel);
                const float gap = clearance - normal.dot(point + ray - sight.get_collision_point());
                // Ignore planes that would require crossing the performer.
                if (incidence * fraction > gap)
                    allowed = std::min(allowed, std::max(minimum, fraction - gap / incidence));
            }

            if (allowed >= fraction)
                break;

            fraction = allowed;
        }

        if (!continuing || fraction < released)
            state.obstructed = shot.frame;

        state.frame = shot.frame;
        state.source = shot.source;
        state.fraction = fraction;
        if (fraction >= 1)
            return;

        camera.set_position(origin - travel * (1 - fraction));
        if (perspective)
        {
            constexpr float widening = 12;
            const float fov = camera.get_fov();
            const float compensated = Math::rad_to_deg(2.f * std::atan(std::tan(Math::deg_to_rad(fov) * .5f) / fraction));
            camera.set_fov(std::min(compensated, std::min(fov + widening, 179.f)));
        }
    }
};

void clear_camera(CameraState& state, const CameraRequest& shot, Sightlines& view)
{
    auto* camera = ObjectDB::get_instance<Camera3D>(ObjectID(view.camera));
    auto* sight = ObjectDB::get_instance<RayCast3D>(ObjectID(shot.sight));
    auto* floor = ObjectDB::get_instance<RayCast3D>(ObjectID(shot.floor));
    if (!camera || !sight || !floor)
        return;

    Vector<Plane> planes;
    for (auto i = 0; i < view.actor_count; ++i)
        collect_points(view, view.actors[i], *camera, planes);

    const auto authored = camera->get_position();
    const Clearance clearance {*camera, *sight, *floor, view, camera->get_transform().basis.get_column(2), camera->get_near(), camera->get_projection() == Camera3D::PROJECTION_PERSPECTIVE};
    clearance.avoid(state, shot, authored);
    clearance.clear_floor(authored, std::max(clearance.clip * 2, shot.scale * .3f));
}
