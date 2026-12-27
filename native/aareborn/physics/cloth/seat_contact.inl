struct seat_contact
{
    struct grip
    {
        uint index;
        Vec3 anchor;
    };

    Vec3 center, forward, across, hip, thigh;
    float half_width, half_depth;
    std::vector<grip> grips;

    explicit seat_contact(const surface_pose& pose)
    {
        const auto& left = pose.contacts[0];
        const auto& right = pose.contacts[contacts_per_leg];
        Vec3 thighs = (Vec3(left.start) + Vec3(right.start)) * .5f;
        thigh = ((Vec3(left.end) + Vec3(right.end)) * .5f - thighs) / (thigh_end - thigh_start);
        hip = thighs - thigh * thigh_start;
        float length = thigh.Length();
        across = Vec3::sAxisY().Cross(thigh).NormalizedOr(Vec3::sAxisX());
        forward = across.Cross(Vec3::sAxisY());
        constexpr auto seat_drop = .27f;
        constexpr auto depth_ratio = .65f;
        constexpr auto side_margin = .34f;
        const auto& pelvis = pose.contacts[collider_count - 1];
        constexpr auto cloth_clearance = .005f;
        float pelvis_floor = std::min(pelvis.start.y - pelvis.start_radius, pelvis.end.y - pelvis.end_radius);
        float thigh_floor = std::min(left.start.y - left.start_radius, right.start.y - right.start_radius);
        center = hip;
        center.SetY(std::min(hip.GetY() - seat_drop * length, std::min(pelvis_floor, thigh_floor) - cloth_clearance));
        half_width = std::abs((Vec3(left.start) - Vec3(right.start)).Dot(across)) * .5f + length * side_margin;
        half_depth = length * depth_ratio;
    }

    static constexpr auto min_up = .8f;
    static constexpr auto tolerance = .055f;

    void place_above(JPH::Array<cloth_solver::particle>& vertices, const surface_pose& pose) const
    {
        // A direct cut into a seated pose has no preceding motion to determine the
        // contact side. Start the lap above the top, even for thin double-sided seats.
        constexpr auto edge_margin = .018f;
        for (size_t i = 0; i < pose.stage_count; ++i)
        {
            const auto& face = pose.stage[i];
            if (std::abs(face.normal.GetY()) < min_up || std::abs((face.a - center).Dot(face.normal)) > tolerance)
                continue;

            for (auto& vertex : vertices)
            {
                Vec3 point = vertex.mPosition;
                if (!vertex.mInvMass || point.GetY() > center.GetY() + tolerance)
                    continue;

                float offset = (face.a - point).Dot(face.normal) / face.normal.GetY();
                if (offset < -fabric_contacts::thickness)
                    continue;

                point += Vec3::sAxisY() * offset;
                if (face.covers(point, edge_margin))
                    vertex.mPosition = point + Vec3::sAxisY() * fabric_contacts::thickness;
            }
        }
    }

    bool on_stage(const surface_pose& pose)
    {
        // A pose may start already sitting. Seed the two panels on the correct sides
        // of the legs only when a real surface is under the pelvis.
        constexpr auto max_slope = .45f;
        if (std::abs(thigh.GetY()) > max_slope * thigh.Length())
            return false;

        float closest = tolerance;
        float height = center.GetY();
        for (size_t i = 0; i < pose.stage_count; ++i)
        {
            const auto& face = pose.stage[i];
            if (std::abs(face.normal.GetY()) < min_up)
                continue;

            float offset = (face.a - center).Dot(face.normal) / face.normal.GetY();
            if (std::abs(offset) >= closest)
                continue;

            Vec3 point = center + Vec3::sAxisY() * offset;
            if (!face.covers(point, 1e-4f))
                continue;

            closest = std::abs(offset);
            height = point.GetY();
        }

        if (closest >= tolerance)
            return false;

        center.SetY(height + fabric_contacts::thickness);
        // Find the end of the actual seat under the thighs before turning the hem down.
        constexpr auto samples = 24;
        float step = thigh.Length() / samples;
        for (auto i = 1; i <= samples; ++i)
        {
            Vec3 probe = center + forward * (i * step);
            auto supported = false;
            for (size_t j = 0; j < pose.stage_count; ++j)
            {
                const auto& face = pose.stage[j];
                if (std::abs(face.normal.GetY()) < min_up)
                    continue;

                float offset = (face.a - probe).Dot(face.normal) / face.normal.GetY();
                if (std::abs(offset) < tolerance && face.covers(probe + Vec3::sAxisY() * offset, 1e-4f))
                {
                    supported = true;
                    break;
                }
            }

            if (!supported)
            {
                half_depth = (i + 2) * step;
                break;
            }
        }

        return true;
    }

    static float rounded_fold(float offset, float radius)
    {
        if (std::abs(offset) >= radius)
            return std::max(0.f, offset);

        return Square(offset + radius) / (4.f * radius);
    }

    void drape(surface_settings& settings, const surface_pose& pose) const
    {
        Mat44 anchor = Mat44::sRotationTranslation(Quat(pose.rotation), Vec3(pose.translation));
        Mat44 inverse = anchor.InversedRotationTranslation();
        auto& vertices = settings.mVertices;
        constexpr auto waist_limit = .08f;
        constexpr auto transition = .25f;
        constexpr auto knee_clearance = .23f;
        constexpr auto lap_clearance = .30f;
        constexpr auto rear_reach = .34f;
        constexpr auto taper_start = .45f;
        constexpr auto taper = .32f;
        constexpr auto side_drop_start = .72f;
        constexpr auto side_drop = .175f;
        constexpr auto waist_offset = .06f;
        constexpr auto center_slope = .05f;
        constexpr auto skirt_ease = 1.35f;
        constexpr auto waist_radius = .27f;
        constexpr auto flare = .29f;
        constexpr auto pleat_depth = .65f;
        constexpr auto seat_loft = .045f;
        float fitted_radius = (pose.contacts[0].start_radius + pose.contacts[contacts_per_leg].start_radius) * (.5f * skirt_ease);
        float length = thigh.Length();
        float knee_rounding = .34f * length;
        float hip_rounding = .28f * length;
        float rim_rounding = .14f * length;
        float contact_transition = .12f * length;
        float rear_depth = rear_reach * length;
        float seat_height = center.GetY() - hip.GetY();
        float inverse_length = 1.f / length;

        constexpr auto shin = 2;
        const auto& left = pose.contacts[shin];
        const auto& right = pose.contacts[contacts_per_leg + shin];
        Vec3 shins = (Vec3(left.end) - Vec3(left.start)) + (Vec3(right.end) - Vec3(right.start));
        float slope = std::max(0.f, forward.Dot(shins.NormalizedOr(-Vec3::sAxisY())));

        // Start the two panels on opposite sides of the thighs before gravity takes over.
        for (auto& vertex : vertices)
        {
            if (!vertex.mInvMass)
                continue;

            Vec3 local(vertex.mPosition);
            float distance = -local.GetY();

            // Map the angular position around the skirt separately from the depth of each pleat.
            Vec3 radial(local.GetX(), 0, local.GetZ() + length * waist_offset + distance * center_slope);
            float radius = std::max(1e-6f, radial.Length());
            float around = radial.GetZ() / radius;
            float front = .5f * (around + 1.f);
            front = front * front * (3.f - 2.f * front);

            float drop = rounded_fold(distance - length, knee_rounding);
            float along = (distance - drop) * inverse_length;
            float lift = (lap_clearance + (knee_clearance - lap_clearance) * along) * length;
            float reach = knee_clearance * (.5f + .5f * along) * length + slope * drop;
            Vec3 lap = hip + thigh * along + forward * reach + Vec3::sAxisY() * (lift - drop);

            float height = rear_depth - distance;
            float under = rounded_fold(seat_height - height, hip_rounding) - rounded_fold(seat_height - height - rear_depth - half_depth, rim_rounding);
            Vec3 back = hip + forward * (under - rear_depth) + Vec3::sAxisY() * (height + under);

            float skirt_depth = std::max(0.f, distance * inverse_length - taper_start);
            float side = 1.f - around * around;
            side *= side;
            float relief = radius - (waist_radius * length + flare * distance);
            float compressed = radius - fitted_radius * (1.f + distance * inverse_length);
            float width = local.GetX() * (1.f - (1.f - front) * relief / radius) / (1.f + taper * skirt_depth);
            lap += (Vec3::sAxisY() * (1.f - along) + forward * along) * (relief * pleat_depth);
            float support = std::clamp(std::min(under, rear_depth + half_depth - under) / contact_transition, 0.f, 1.f);
            back -= forward * ((under < rear_depth ? relief : compressed) * (1.f - support)) + Vec3::sAxisY() * ((compressed - seat_loft * length) * support);

            float fall = side * std::max(0.f, distance - side_drop_start * length) * side_drop;
            Vec3 wrapped = interpolate(back, lap, front) + across * width - Vec3::sAxisY() * fall;
            float weight = std::clamp((distance * inverse_length - waist_limit) / transition, 0.f, 1.f);
            interpolate(local, inverse * wrapped, weight).StoreFloat3(&vertex.mPosition);
        }
    }

    static bool presses(Vec3Arg point, const capsule& shape)
    {
        constexpr auto compression = .034f;
        Vec3 axis = Vec3(shape.end) - Vec3(shape.start);
        Vec3 delta = point - Vec3(shape.start);
        float along = std::clamp(delta.Dot(axis) / std::max(1e-9f, axis.LengthSq()), 0.f, 1.f);
        float radius = shape.start_radius + along * (shape.end_radius - shape.start_radius);
        return (delta - axis * along).LengthSq() <= Square(radius + compression);
    }

    static bool loaded(Vec3Arg point, const surface_pose& pose)
    {
        return presses(point, pose.contacts[collider_count - 1]) || presses(point, pose.contacts[0]) || presses(point, pose.contacts[contacts_per_leg]);
    }

    bool supports(Vec3Arg point) const
    {
        Vec3 relative = point - center;
        return std::abs(relative.Dot(across)) < half_width && std::abs(relative.Dot(forward)) < half_depth;
    }

    void engage(const JPH::Array<cloth_solver::particle>& vertices, const surface_pose& pose)
    {
        // Capture static friction at contact, before the leg colliders push the underside out.
        constexpr auto contact_band = .035f;
        grips.clear();
        for (uint i = 0; i < vertices.size(); ++i)
        {
            const auto& vertex = vertices[i];
            Vec3 point = vertex.mPosition;
            if (!vertex.mInvMass || std::abs(point.GetY() - center.GetY()) > contact_band || !supports(point))
                continue;

            point.SetY(center.GetY());
            if (loaded(point, pose))
                grips.push_back({i, point});
        }
    }

    void resolve(JPH::Array<cloth_solver::particle>& vertices) const
    {
        for (auto& vertex : vertices)
        {
            if (!vertex.mInvMass || vertex.mPosition.GetY() >= center.GetY())
                continue;

            Vec3 relative = vertex.mPosition - center;
            float x = relative.Dot(across);
            float z = relative.Dot(forward);
            float side = half_width - std::abs(x);
            float edge = half_depth - std::abs(z);
            if (side <= 0 || edge <= 0)
                continue;

            // Fabric already over a rim slides down the side instead of snapping back onto the top.
            float depth = -relative.GetY();
            Vec3 normal = Vec3::sAxisY();
            if (side < depth && side < edge)
            {
                normal = x < 0 ? -across : across;
                depth = side;
            }
            else if (edge < depth)
            {
                normal = z < 0 ? -forward : forward;
                depth = edge;
            }

            fabric_contacts::resolve_surface(vertex, normal, depth);
        }

        for (const auto& grip : grips)
        {
            auto& vertex = vertices[grip.index];
            vertex.mPosition = grip.anchor;
            vertex.mVelocity = Vec3::sZero();
        }
    }
};
