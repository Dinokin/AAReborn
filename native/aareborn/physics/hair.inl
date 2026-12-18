namespace hair
{
    enum class binding_operation : int32_t
    {
        chains = 2,
        wind = 3
    };

    enum motion : int32_t
    {
        write = 1,
        translate = 2,
        local_gravity = 4,
        revise = 8
    };

    struct bone_binding
    {
        uint64_t rig;
        int32_t bone, flags;
        Transform3D local;
        float gravity;
        Vector3 angle_min, angle_max, position_min, position_max;
    };

    struct wind_body
    {
        int32_t index;
        Float3 linear_factor, impulse;
    };

    struct wind_input
    {
        const wind_body* impulses;
        int32_t count;
    };

    static_assert(sizeof(wind_body) == 28 && sizeof(wind_input) == 16);

    struct chain_input
    {
        const liquid::body_input* bodies;
        const bone_binding* bones;
        const liquid::link* links;
        int32_t count, link_count;
    };

    static_assert(sizeof(bone_binding) == 120 && sizeof(chain_input) == 32);

    struct segment
    {
        bone_binding binding;
        Body* body;
        uint16_t group, mask;
        Basis rest;
        Vector3 parent_offset;
        Transform3D inverse;
    };

    struct chains final : BroadPhaseLayerInterface, ObjectVsBroadPhaseLayerFilter, ObjectLayerPairFilter
    {
        static constexpr auto maximum_delta = .1;
        static constexpr auto reset_distance_squared = .25f;
        static constexpr auto gravity = 9.81f;
        std::vector<segment> segments;
        std::vector<int> output;
        std::vector<JPH::Ref<TwoBodyConstraint>> constraints;
        PhysicsSystem physics;
        JobSystemSingleThreaded jobs {cMaxPhysicsJobs};
        TempAllocatorImplWithMallocFallback scratch {128 * 1024};
        uint64_t sampled = UINT64_MAX;
        Vector3 origin;
        bool reset = true;

        uint GetNumBroadPhaseLayers() const override { return 1; }
        BroadPhaseLayer GetBroadPhaseLayer(ObjectLayer) const override { return BroadPhaseLayer(0); }
        #if defined(JPH_EXTERNAL_PROFILE) || defined(JPH_PROFILE_ENABLED)
        const char* GetBroadPhaseLayerName(BroadPhaseLayer) const override { return "Hair"; }
        #endif
        bool ShouldCollide(ObjectLayer, BroadPhaseLayer) const override { return true; }

        bool ShouldCollide(ObjectLayer first, ObjectLayer second) const override
        {
            const auto& a = segments[first];
            const auto& b = segments[second];
            return (a.group & b.mask) && (b.group & a.mask);
        }

        ~chains()
        {
            for (const auto& joint : constraints)
                physics.RemoveConstraint(joint);

            for (const auto& part : segments)
            {
                auto id = part.body->GetID();
                physics.GetBodyInterface().RemoveBody(id);
                physics.GetBodyInterface().DestroyBody(id);
            }
        }

        bool bind(const chain_input& input)
        {
            if (!input.bodies || !input.bones || input.count <= 0 || uint(input.count) >= cObjectLayerInvalid || input.link_count < 0 || (input.link_count && !input.links))
                return false;

            const uint capacity = std::max(64, input.count);
            physics.Init(capacity, 1, capacity * 8, capacity * 4, *this, *this, *this);
            auto& bodies = physics.GetBodyInterface();
            segments.reserve(input.count);
            for (auto i = 0; i < input.count; ++i)
            {
                const auto& spec = input.bodies[i];
                const auto& bone = input.bones[i];
                auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(bone.rig));
                if (!rig || bone.bone < 0 || bone.bone >= rig->get_bone_count())
                    return false;

                Body* body = liquid::world::create_body(bodies, spec, spec.rest, {ObjectLayer(i), 0, spec.mass > 0});
                if (!body)
                    return false;

                int parent = rig->get_bone_parent(bone.bone);
                const auto& q = spec.rest.rotation;
                Vector3 center(spec.rest.origin.x, spec.rest.origin.y, spec.rest.origin.z);
                Vector3 offset = parent < 0 ? center : rig->get_bone_global_rest(parent).affine_inverse().xform(center);
                segments.push_back({bone, body, spec.group, spec.mask, Basis(Quaternion(q.x, q.y, q.z, q.w)), offset, bone.local.inverse()});
                if (body->IsDynamic())
                    bodies.SetGravityFactor(body->GetID(), bone.flags & local_gravity ? 0.f : -bone.gravity / gravity);
                if (bone.flags & write)
                    output.push_back(i);
            }

            std::sort(output.begin(), output.end(), [this](int a, int b) { return segments[a].binding.bone < segments[b].binding.bone; });
            constraints.reserve(input.link_count);
            for (auto i = 0; i < input.link_count; ++i)
            {
                const auto& link = input.links[i];
                if (link.first < 0 || link.first >= input.count || link.second < 0 || link.second >= input.count || link.first == link.second)
                    return false;

                auto& a = *segments[link.first].body;
                auto& b = *segments[link.second].body;
                if (!a.IsDynamic() && !b.IsDynamic())
                    continue;

                auto* joint = liquid::world::make_joint(a, b, link, ESwingType::Pyramid);
                joint->SetTargetOrientationBS(a.GetRotation().Conjugated() * b.GetRotation());
                constraints.emplace_back(joint);
                physics.AddConstraint(joint);
            }

            return true;
        }

        static Vector3 limited(Vector3 components, const Vector3& lower, const Vector3& upper)
        {
            // BPS uses reversed bounds to leave an axis free.
            for (auto axis = 0; axis < 3; ++axis)
            {
                if (lower[axis] <= upper[axis])
                    components[axis] = std::clamp(components[axis], lower[axis], upper[axis]);
            }

            return components;
        }

        bool apply_wind(const wind_input& input)
        {
            if (!input.impulses || input.count < 0 || static_cast<size_t>(input.count) > segments.size())
                return false;

            auto& bodies = physics.GetBodyInterface();
            for (auto i = 0; i < input.count; ++i)
            {
                const auto& target = input.impulses[i];
                if (static_cast<size_t>(target.index) >= segments.size())
                    return false;

                Vec3 impulse(target.impulse);
                if (!impulse.IsNearZero())
                    bodies.AddImpulse(segments[target.index].body->GetID(), impulse);
            }

            return true;
        }

        bool advance(const simulation_frame& frame, const Transform3D& world)
        {
            auto& bodies = physics.GetBodyInterface();
            auto seconds = static_cast<float>(std::min(frame.seconds, maximum_delta));
            bool initialize = reset || frame.seconds > maximum_delta || origin.distance_squared_to(frame.world.origin) > reset_distance_squared;
            uint64_t current_rig = 0;
            AACharacterRig* rig = nullptr;
            for (const auto& part : segments)
            {
                const auto& bone = part.binding;
                auto id = part.body->GetID();
                bool dynamic = part.body->IsDynamic();

                if (dynamic && !initialize && !(bone.flags & local_gravity))
                    continue;

                if (current_rig != bone.rig)
                {
                    current_rig = bone.rig;
                    rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(current_rig));
                    if (!rig)
                        return false;
                }

                Transform3D pose = world * rig->get_bone_global_pose(bone.bone);
                if (initialize || !dynamic)
                {
                    for (auto axis = 0; axis < 3; ++axis)
                        pose.basis.set_column(axis, pose.basis.get_column(axis).normalized());

                    auto target = pose * bone.local;
                    auto rotation = target.basis.get_rotation_quaternion();
                    Vec3 position(float3(target.origin));
                    Quat orientation(rotation.x, rotation.y, rotation.z, rotation.w);
                    if (initialize)
                        bodies.SetPositionRotationAndVelocity(id, position, orientation, Vec3::sZero(), Vec3::sZero());
                    else
                        bodies.MoveKinematic(id, position, orientation, seconds);
                }

                if (dynamic && (bone.flags & local_gravity))
                {
                    auto acceleration = pose.basis.get_column(1).normalized() * bone.gravity;
                    bodies.AddForce(id, Vec3(float3(acceleration)) / part.body->GetMotionProperties()->GetInverseMass());
                }
            }

            reset = false;
            origin = frame.world.origin;
            sampled = frame.frame;
            constexpr float substeps_per_second = 120;
            int steps = std::max(1, static_cast<int>(std::ceil(seconds * substeps_per_second - .0001f)));
            return physics.Update(seconds, steps, &scratch, &jobs) == EPhysicsUpdateError::None;
        }

        bool apply(const simulation_frame& frame, AACharacterRig& rig)
        {
            float scale = frame.world.basis.get_column(0).length();
            if (scale == 0)
                return true;

            Transform3D world(frame.world.basis.orthonormalized(), frame.world.origin / scale);
            if (sampled != frame.frame && frame.seconds > 0 && !advance(frame, world))
                return false;

            if (reset)
                return true;

            auto inverse = world.inverse();
            for (int index : output)
            {
                const auto& part = segments[index];
                const auto& bone = part.binding;
                if (bone.rig != frame.rig)
                    continue;

                auto q = part.body->GetRotation();
                auto p = part.body->GetPosition();
                Transform3D rigid = inverse * Transform3D(Basis(Quaternion(q.GetX(), q.GetY(), q.GetZ(), q.GetW())), Vector3(p.GetX(), p.GetY(), p.GetZ()));
                int parent = rig.get_bone_parent(bone.bone);
                Transform3D parent_pose = parent < 0 ? Transform3D() : rig.get_bone_global_pose(parent);
                auto parent_inverse = parent_pose.affine_inverse();
                if ((bone.flags & revise) && part.body->IsActive())
                {
                    auto angles = (part.rest.transposed() * rigid.basis).get_euler(EulerOrder::ZYX);
                    rigid.basis = part.rest * Basis::from_euler(limited(angles, bone.angle_min, bone.angle_max), EulerOrder::ZYX);
                    if ((bone.flags & translate) && parent >= 0)
                    {
                        auto displacement = parent_inverse.xform(rigid.origin) - part.parent_offset;
                        rigid.origin = parent_pose.xform(part.parent_offset + limited(displacement, bone.position_min, bone.position_max));
                    }
                }

                auto local = parent_inverse * rigid * part.inverse;
                auto& pose = rig.modify(bone.bone);
                pose.rotation = local.basis.get_rotation_quaternion();
                pose.dirty = true;
                if (bone.flags & translate)
                    pose.local.origin = local.origin;
            }

            return true;
        }
    };

    bool bind(std::unique_ptr<chains>& simulation, const binding_input& input)
    {
        switch (static_cast<binding_operation>(input.operation))
        {
            case binding_operation::chains:
                {
                    if (input.size != sizeof(chain_input))
                        return false;

                    auto fitted = std::make_unique<chains>();
                    if (!fitted->bind(*static_cast<const chain_input*>(input.payload)))
                        return false;

                    simulation = std::move(fitted);
                    return true;
                }
            case binding_operation::wind:
                return simulation && input.size == sizeof(wind_input) && simulation->apply_wind(*static_cast<const wind_input*>(input.payload));
            default:
                return false;
        }
    }

    bool change(std::unique_ptr<chains>& simulation, change_action action)
    {
        switch (action)
        {
            case change_action::invalidate:
            case change_action::release:
                simulation.reset();
                return true;
            case change_action::reset:
                if (simulation)
                    simulation->reset = true;

                return true;
            case change_action::run:
            case change_action::suspend:
                return true;
            case change_action::prime: default:
                return false;
        }
    }
}