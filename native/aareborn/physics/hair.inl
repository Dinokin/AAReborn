namespace hair
{
    enum class binding_operation : int32_t
    {
        chains = 2
    };

    enum motion : int32_t
    {
        write = 1,
        translate = 2,
        local_gravity = 4,
        revise = 8,
        back_anchor = 16,
        hip = 32,
        tilt_on_reset = 64,
        scale_shape = 128,
        kinematic = 256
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
        Float3 linear_factor;
    };

    struct chain_input
    {
        liquid::body_input* bodies;
        const bone_binding* bones;
        const liquid::joint_source* links;
        Transform3D* anchors;
        int32_t count, link_count, hair_count, neck;
    };

    static_assert(sizeof(bone_binding) == 120 && sizeof(chain_input) == 48);

    struct segment
    {
        bone_binding binding;
        Body* body;
        Basis rest;
        Vector3 parent_offset;
        Transform3D inverse;
    };

    struct collision_filter
    {
        uint16_t group, mask;
    };

    struct initial_tilt
    {
        uint64_t rig;
        int anchor;
        float pitch;
    };

    constexpr float original_step_rate = 60;
    constexpr float original_iterations = 10;
    constexpr float spring_gain = original_step_rate / original_iterations;

    enum class angular_limit : uint8_t { fixed, limited, free };

    struct angular_axis
    {
        AngleConstraintPart row;
        Vec3 direction;
        float lower, upper, stiffness, gain;
        float minimum_impulse, maximum_impulse;
        angular_limit limit;

        float interior_slope() const
        {
            // For positive denominators |atan(r)| <= |r|. Keep a margin for roundoff.
            return limit == angular_limit::free ? 1.0f : .5f * std::min(-lower, upper);
        }

        void prepare(Body& parent, Body& child, float angle, float seconds)
        {
            float bias = 0;
            minimum_impulse = -FLT_MAX;
            maximum_impulse = FLT_MAX;
            if (limit != angular_limit::fixed)
            {
                // A previous stop impulse must never carry into a capped spring or the opposite stop.
                row.Deactivate();
                if (limit == angular_limit::limited && angle < lower)
                {
                    minimum_impulse = 0;
                }
                else if (limit == angular_limit::limited && angle > upper)
                {
                    maximum_impulse = 0;
                }
                else
                {
                    if (stiffness <= 0 || angle == 0)
                        return;

                    // AA2Play 0x660620 drives a target velocity with a separate torque cap.
                    float torque = -angle * stiffness;
                    bias = -torque * gain;
                    maximum_impulse = std::abs(torque) * seconds;
                    minimum_impulse = -maximum_impulse;
                }
            }

            row.CalculateConstraintProperties(parent, child, direction, bias);
        }
    };

    template<class Translation>
    struct hair_joint final : TwoBodyConstraint
    {
        Translation translation;
        Quat parent_frame, child_frame;
        angular_axis axes[3];
        float interior_x, interior_z;
        bool linear_springs = false;
        bool angular_stops = false;
        bool angular_velocity = false;

        template<class Settings>
        hair_joint(Body& parent, Body& child, const Settings& settings, const liquid::link& link)
            : TwoBodyConstraint(parent, child, settings), translation(parent, child, settings),
              parent_frame(link.parent.rotation), child_frame(link.child.rotation)
        {
            for (int i = 0; i < 3; ++i)
            {
                auto& axis = axes[i];
                axis.lower = Vec3(link.source.lower[1])[i];
                axis.upper = Vec3(link.source.upper[1])[i];
                axis.stiffness = Vec3(link.source.stiffness[1])[i];
                axis.gain = Vec3(link.source.damping[1])[i] * spring_gain;
                axis.limit = axis.lower == axis.upper ? angular_limit::fixed : axis.lower < axis.upper ? angular_limit::limited : angular_limit::free;
                angular_stops |= axis.limit != angular_limit::free;
                angular_velocity |= axis.limit != angular_limit::free || axis.stiffness > 0;
                if constexpr (std::is_same_v<Translation, SixDOFConstraint>)
                {
                    if (settings.mMotorSettings[i].mSpringSettings.mMode == ESpringMode::StiffnessAndDamping)
                    {
                        translation.SetMotorState(static_cast<SixDOFConstraint::EAxis>(i), EMotorState::Velocity);
                        linear_springs = true;
                    }
                }
            }

            interior_x = axes[0].interior_slope();
            interior_z = axes[2].interior_slope();
        }

        EConstraintSubType GetSubType() const override { return EConstraintSubType::User1; }

        Mat44 GetConstraintToBody1Matrix() const override
        {
            if constexpr (std::is_same_v<Translation, PointConstraint>)
                return Mat44::sRotationTranslation(parent_frame, translation.GetLocalSpacePoint1());

            return translation.GetConstraintToBody1Matrix();
        }

        Mat44 GetConstraintToBody2Matrix() const override
        {
            if constexpr (std::is_same_v<Translation, PointConstraint>)
                return Mat44::sRotationTranslation(child_frame, translation.GetLocalSpacePoint2());

            return translation.GetConstraintToBody2Matrix();
        }

        void NotifyShapeChanged(const BodyID& id, Vec3Arg offset) override { translation.NotifyShapeChanged(id, offset); }
        JPH::Ref<ConstraintSettings> GetConstraintSettings() const override { return nullptr; }
        #ifdef JPH_DEBUG_RENDERER
        void DrawConstraint(DebugRenderer* renderer) const override { translation.DrawConstraint(renderer); }
        #endif

        template<bool PositionOnly>
        Vec3 update_axes()
        {
            // AA2Play 0x66ed41 uses the Euler joint axes, which diverge from child-local axes during bends.
            Quat parent = mBody1->GetRotation() * parent_frame;
            Quat child = mBody2->GetRotation() * child_frame;
            Vec3 parent_z = parent.RotateAxisZ();
            Vec3 child_x = child.RotateAxisX();
            Vec3 middle = parent_z.Cross(child_x).NormalizedOr(parent.RotateAxisY());
            axes[1].direction = middle;

            // Jolt's ZYX extraction, with X and Z sharing one SIMD atan2.
            Quat relative = parent.Conjugated() * child;
            float x = relative.GetX();
            float y = relative.GetY();
            float z = relative.GetZ();
            float w = relative.GetW();
            float x_sin = 2 * (w * x + y * z);
            float x_cos = 1 - 2 * (x * x + y * y);
            float z_sin = 2 * (w * z + x * y);
            float z_cos = 1 - 2 * (y * y + z * z);
            float pitch = JPH::ASin(2 * (w * y - z * x));
            if constexpr (PositionOnly)
            {
                if (x_cos > 0 && z_cos > 0 && std::abs(x_sin) < interior_x * x_cos && std::abs(z_sin) < interior_z * z_cos)
                    return Vec3(0, pitch, 0);
            }

            axes[0].direction = middle.Cross(parent_z);
            axes[2].direction = child_x.Cross(middle);
            Vec4 bends = Vec4::sATan2(Vec4(x_sin, z_sin, 0, 0), Vec4(x_cos, z_cos, 1, 1));

            return Vec3(bends.GetX(), pitch, bends.GetY());
        }

        void update_linear_springs()
        {
            auto parent = mBody1->GetCenterOfMassTransform() * GetConstraintToBody1Matrix();
            auto child = mBody2->GetCenterOfMassTransform() * GetConstraintToBody2Matrix().GetTranslation();
            Vec3 displacement = parent.Multiply3x3Transposed(Vec3(child - parent.GetTranslation()));
            Vec3 velocity = Vec3::sZero();
            for (int i = 0; i < 3; ++i)
            {
                auto motor = static_cast<SixDOFConstraint::EAxis>(i);
                if (translation.GetMotorState(motor) != EMotorState::Velocity)
                    continue;

                auto& settings = translation.GetMotorSettings(motor);
                const auto& spring = settings.mSpringSettings;
                float force = -displacement[i] * spring.mStiffness;
                velocity.SetComponent(i, force * (spring.mDamping * spring_gain));
                settings.SetForceLimit(std::abs(force));
            }

            translation.SetTargetVelocityCS(velocity);
        }

        void ResetWarmStart() override
        {
            translation.ResetWarmStart();
            for (auto& axis : axes)
                axis.row.Deactivate();
        }

        void SetupVelocityConstraint(float seconds) override
        {
            if constexpr (std::is_same_v<Translation, SixDOFConstraint>)
                if (linear_springs)
                    update_linear_springs();

            translation.SetupVelocityConstraint(seconds);
            if (!angular_velocity)
                return;

            Vec3 angles = update_axes<false>();
            for (int i = 0; i < 3; ++i)
                axes[i].prepare(*mBody1, *mBody2, angles[i], seconds);
        }

        void WarmStartVelocityConstraint(float ratio) override
        {
            translation.WarmStartVelocityConstraint(ratio);
            if (!angular_velocity)
                return;

            for (auto& axis : axes)
                if (axis.row.IsActive())
                    axis.row.WarmStart(*mBody1, *mBody2, ratio);
        }

        bool SolveVelocityConstraint(float seconds) override
        {
            bool applied = translation.SolveVelocityConstraint(seconds);
            if (!angular_velocity)
                return applied;

            for (auto& axis : axes)
                if (axis.row.IsActive())
                    applied |= axis.row.SolveVelocityConstraint(*mBody1, *mBody2, axis.direction, axis.minimum_impulse, axis.maximum_impulse);

            return applied;
        }

        bool SolvePositionConstraint(float seconds, float baumgarte) override
        {
            if (!angular_stops)
                return translation.SolvePositionConstraint(seconds, baumgarte);

            Vec3 angles = update_axes<true>();
            bool applied = false;
            for (int i = 0; i < 3; ++i)
            {
                auto& axis = axes[i];
                if (axis.limit == angular_limit::free)
                    continue;

                float error = angles[i] - std::clamp(angles[i], axis.lower, axis.upper);
                if (error == 0)
                    continue;

                axis.row.CalculateConstraintProperties(*mBody1, *mBody2, axis.direction);
                applied |= axis.row.SolvePositionConstraint(*mBody1, *mBody2, error, baumgarte);
            }

            return translation.SolvePositionConstraint(seconds, baumgarte) || applied;
        }
    };

    struct chains final : BroadPhaseLayerInterface, ObjectVsBroadPhaseLayerFilter, ObjectLayerPairFilter
    {
        static constexpr auto maximum_delta = .1;
        static constexpr auto reset_distance_squared = .25f;
        static constexpr auto gravity = 9.81f;
        std::vector<segment> segments;
        std::vector<collision_filter> filters;
        std::vector<int> driven;
        std::vector<wind_body> wind_bodies;
        std::vector<int> output;
        std::vector<initial_tilt> tilts;
        std::vector<JPH::Ref<TwoBodyConstraint>> constraints;
        PhysicsSystem physics;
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
            const auto& a = filters[first];
            const auto& b = filters[second];
            return (a.group & b.mask) && (b.group & a.mask);
        }

        ~chains()
        {
            for (const auto& joint : constraints)
                physics.RemoveConstraint(joint);

            for (const auto& part : segments)
            {
                auto id = part.body->GetID();
                physics.GetBodyInterfaceNoLock().RemoveBody(id);
                physics.GetBodyInterfaceNoLock().DestroyBody(id);
            }
        }

        void fit_back_hair(const chain_input& input, int pelvis)
        {
            const auto& collider = input.bodies[pelvis];
            const auto& center = collider.rest.origin;
            std::vector<int> tips;
            for (int i = 0; i < input.count; ++i)
            {
                const auto& anchor = input.bones[i];
                if (!(anchor.flags & back_anchor))
                    continue;

                const auto& root = input.bodies[i].rest.origin;
                if (root.z >= center.z || root.y <= center.y)
                    continue;

                if (tips.empty())
                {
                    for (int j = 0; j < input.count; ++j)
                    {
                        const auto& body = input.bodies[j];
                        if (body.mass > 0 && body.rest.origin.y <= center.y && body.rest.origin.z > center.z && ShouldCollide(ObjectLayer(j), ObjectLayer(pelvis)))
                            tips.push_back(j);
                    }

                    if (tips.empty())
                        return;
                }

                // Keep the first matching tip in input order for each anchor.
                for (int j : tips)
                {
                    if (input.bones[j].rig != anchor.rig)
                        continue;

                    const auto& tip = input.bodies[j].rest.origin;
                    float fraction = (root.y - center.y) / (root.y - tip.y);
                    if (std::abs(root.x + fraction * (tip.x - root.x) - center.x) >= collider.radius || root.z + fraction * (tip.z - root.z) <= center.z)
                        continue;

                    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(anchor.rig));
                    for (auto& part : segments)
                    {
                        if (part.binding.rig != anchor.rig || (part.binding.flags & tilt_on_reset) || !part.body->IsDynamic())
                            continue;

                        int parent = rig->get_bone_parent(part.binding.bone);
                        while (parent >= 0 && parent != anchor.bone)
                            parent = rig->get_bone_parent(parent);

                        if (parent == anchor.bone)
                            part.binding.flags |= tilt_on_reset;
                    }

                    tilts.push_back({anchor.rig, anchor.bone, std::atan2(tip.z - root.z, root.y - tip.y)});
                    break;
                }
            }
        }

        bool bind(const chain_input& input, AACharacterRig& skeleton)
        {
            if (!input.bodies || !input.bones || input.count <= 0 || uint(input.count) >= cObjectLayerInvalid || input.link_count < 0 || (input.link_count && !input.links))
                return false;

            if (!input.anchors || input.hair_count <= 0 || input.hair_count > input.count || input.neck < 0 || input.neck >= skeleton.get_bone_count())
                return false;

            const auto neck = skeleton.get_bone_global_rest(input.neck);
            const uint capacity = std::max(64, input.count);
            physics.Init(capacity, 1, capacity * 8, capacity * 4, *this, *this, *this);
            auto& bodies = physics.GetBodyInterfaceNoLock();
            int pelvis = -1;
            segments.reserve(input.count);
            filters.reserve(input.count);
            for (auto i = 0; i < input.count; ++i)
            {
                auto& spec = input.bodies[i];
                const auto& bone = input.bones[i];
                auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(bone.rig));
                if (!rig || bone.bone < 0 || bone.bone >= rig->get_bone_count())
                    return false;

                // Joint anchors precede head and length adjustments. Collision shapes use fitted bones.
                if (i < input.hair_count)
                    liquid::anchor(neck, input.anchors[i], bone.local, input.anchors[i]);

                liquid::prepare_body(spec, {rig->get_bone_global_rest(bone.bone), bone.local, bone.flags & scale_shape, bone.flags & kinematic}, nullptr);
                if (i >= input.hair_count)
                    spec.mass = 0;
                else if (spec.mass > 0)
                    wind_bodies.push_back({i, spec.linear_factor});

                filters.push_back({spec.group, spec.mask});
                Body* body = liquid::world::create_body(bodies, spec, spec.rest, {ObjectLayer(i), 0, spec.mass > 0});
                if (!body)
                    return false;

                int parent = rig->get_bone_parent(bone.bone);
                const auto& q = spec.rest.rotation;
                Vector3 center(spec.rest.origin.x, spec.rest.origin.y, spec.rest.origin.z);
                Vector3 offset = parent < 0 ? center : rig->get_bone_global_rest(parent).affine_inverse().xform(center);
                segments.push_back({bone, body, Basis(Quaternion(q.x, q.y, q.z, q.w)), offset, bone.local.inverse()});
                if (body->IsDynamic())
                    bodies.SetGravityFactor(body->GetID(), bone.flags & local_gravity ? 0.f : -bone.gravity / gravity);
                if (!body->IsDynamic() || (bone.flags & local_gravity))
                    driven.push_back(i);
                if (bone.flags & hip)
                    pelvis = i;
                if (bone.flags & write)
                    output.push_back(i);
            }

            if (pelvis >= 0)
                fit_back_hair(input, pelvis);

            std::sort(output.begin(), output.end(), [this](int a, int b) { return segments[a].binding.bone < segments[b].binding.bone; });
            // Keep the original sort's tie order within each rig.
            std::stable_sort(output.begin(), output.end(), [this](int a, int b) { return segments[a].binding.rig < segments[b].binding.rig; });
            constraints.reserve(input.link_count);
            for (auto i = 0; i < input.link_count; ++i)
            {
                const auto& source = input.links[i];
                if (source.first < 0 || source.first >= input.hair_count || source.second < 0 || source.second >= input.hair_count || source.first == source.second)
                    return false;

                auto& a = *segments[source.first].body;
                auto& b = *segments[source.second].body;
                if (!a.IsDynamic() && !b.IsDynamic())
                    continue;

                const auto link = liquid::prepare_link(source, nullptr, input.anchors);
                TwoBodyConstraint* joint;
                if (Vec3(source.lower[0]) == Vec3(source.upper[0]))
                {
                    PointConstraintSettings settings;
                    settings.mSpace = EConstraintSpace::LocalToBodyCOM;
                    settings.mPoint1 = Vec3(link.parent.origin);
                    settings.mPoint2 = Vec3(link.child.origin);
                    joint = new hair_joint<PointConstraint>(a, b, settings, link);
                }
                else
                {
                    SixDOFConstraintSettings settings;
                    liquid::world::configure_joint(settings, link, SixDOFConstraintSettings::EAxis::RotationX);
                    joint = new hair_joint<SixDOFConstraint>(a, b, settings, link);
                }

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

        void apply_wind(const Vector3& direction, float strength)
        {
            auto& bodies = physics.GetBodyInterfaceNoLock();
            for (const auto& target : wind_bodies)
            {
                const Vector3 draws{ runtime_random::unit(), runtime_random::unit(), runtime_random::unit() };
                const auto force = (direction * draws).normalized() * (runtime_random::unit() * strength);
                const auto impulse = Vec3(force.x, force.y, force.z) * Vec3(target.linear_factor);
                if (!impulse.IsNearZero())
                    bodies.AddImpulse(segments[target.index].body->GetID(), impulse);
            }
        }

        bool advance(const simulation_frame& frame, const Transform3D& world)
        {
            auto& bodies = physics.GetBodyInterfaceNoLock();
            auto seconds = static_cast<float>(std::min(frame.seconds, maximum_delta));
            bool initialize = reset || frame.seconds > maximum_delta || origin.distance_squared_to(frame.world.origin) > reset_distance_squared;
            uint64_t current_rig = 0;
            AACharacterRig* rig = nullptr;
            Transform3D initial_world;
            const size_t count = initialize ? segments.size() : driven.size();
            for (size_t i = 0; i < count; ++i)
            {
                const auto& part = segments[initialize ? i : driven[i]];
                const auto& bone = part.binding;
                auto id = part.body->GetID();
                bool dynamic = part.body->IsDynamic();

                if (current_rig != bone.rig)
                {
                    current_rig = bone.rig;
                    rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(current_rig));
                    if (!rig)
                        return false;

                    if (initialize)
                    {
                        initial_world = world;
                        for (const auto& tilt : tilts)
                            if (tilt.rig == current_rig)
                            {
                                Vector3 anchor = rig->get_bone_global_pose(tilt.anchor).origin;
                                Basis rotation(Vector3(1, 0, 0), tilt.pitch);
                                initial_world = compose(world, Transform3D(rotation, anchor - rotation.xform(anchor)));
                                break;
                            }
                    }
                }

                const auto& joint = rig->get_bone_global_pose(bone.bone);
                if (!initialize && dynamic)
                {
                    auto acceleration = world.basis.xform(joint.basis.get_column(1)).normalized() * bone.gravity;
                    bodies.AddForce(id, Vec3(float3(acceleration)) / part.body->GetMotionProperties()->GetInverseMass());
                    continue;
                }

                auto pose = compose(initialize && (bone.flags & tilt_on_reset) ? initial_world : world, joint);
                liquid::normalize_axes(pose.basis);

                auto target = compose(pose, bone.local);
                auto rotation = target.basis.get_rotation_quaternion();
                Vec3 position(float3(target.origin));
                Quat orientation(rotation.x, rotation.y, rotation.z, rotation.w);
                if (initialize)
                    bodies.SetPositionRotationAndVelocity(id, position, orientation, Vec3::sZero(), Vec3::sZero());
                else
                    bodies.MoveKinematic(id, position, orientation, seconds);

                if (dynamic && (bone.flags & local_gravity))
                {
                    auto acceleration = pose.basis.get_column(1).normalized() * bone.gravity;
                    bodies.AddForce(id, Vec3(float3(acceleration)) / part.body->GetMotionProperties()->GetInverseMass());
                }
            }

            reset = false;
            origin = frame.world.origin;
            sampled = frame.frame;
            int steps = std::max(1, static_cast<int>(std::ceil(seconds * original_step_rate - .0001f)));
            return step_rigid(physics, seconds, steps);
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

            auto first = std::lower_bound(output.begin(), output.end(), frame.rig, [this](int index, uint64_t id) { return segments[index].binding.rig < id; });
            if (first == output.end() || segments[*first].binding.rig != frame.rig)
                return true;

            const auto inverse = world.inverse();
            for (auto it = first; it != output.end(); ++it)
            {
                const auto& part = segments[*it];
                const auto& bone = part.binding;
                if (bone.rig != frame.rig)
                    break;

                auto q = part.body->GetRotation();
                Basis orientation = inverse.basis * Basis(Quaternion(q.GetX(), q.GetY(), q.GetZ(), q.GetW()));
                const bool revision = (bone.flags & revise) && part.body->IsActive();
                if (revision)
                {
                    auto angles = (part.rest.transposed() * orientation).get_euler(EulerOrder::ZYX);
                    orientation = part.rest * Basis::from_euler(limited(angles, bone.angle_min, bone.angle_max), EulerOrder::ZYX);
                }

                int parent = rig.get_bone_parent(bone.bone);
                const auto& parent_pose = parent < 0 ? Transform3D() : rig.get_bone_global_pose(parent);
                auto& pose = rig.modify(bone.bone);
                if (bone.flags & translate)
                {
                    auto parent_inverse = parent_pose.affine_inverse();
                    auto p = part.body->GetCenterOfMassPosition();
                    Vector3 origin_in_rig = inverse.xform(Vector3(p.GetX(), p.GetY(), p.GetZ()));
                    if (revision && parent >= 0)
                    {
                        auto displacement = parent_inverse.xform(origin_in_rig) - part.parent_offset;
                        origin_in_rig = parent_pose.xform(part.parent_offset + limited(displacement, bone.position_min, bone.position_max));
                    }

                    auto local = compose(compose(parent_inverse, Transform3D(orientation, origin_in_rig)), part.inverse);
                    pose.rotation = local.basis.get_rotation_quaternion();
                    pose.local.origin = local.origin;
                }
                else
                {
                    pose.rotation = (parent_pose.basis.inverse() * orientation * part.inverse.basis).get_rotation_quaternion();
                }

                pose.dirty = true;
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

                auto* skeleton = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
                if (!skeleton)
                    return false;

                auto fitted = std::make_unique<chains>();
                if (!fitted->bind(*static_cast<const chain_input*>(input.payload), *skeleton))
                    return false;

                simulation = std::move(fitted);
                return true;
            }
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
            default:
                return false;
        }
    }
}