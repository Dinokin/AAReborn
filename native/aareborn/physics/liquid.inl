namespace liquid
{
    enum class operation : int32_t
    {
        targets,
        launch,
        advance,
        sync,
        remove
    };

    using rigid_body::body_input;
    using rigid_body::joint_source;
    using rigid_body::link;
    using rigid_body::pose;

    struct particle_frame
    {
        pose transform;
        Float3 velocity;
        float gravity;
        int attached, contact;
        Float3 contact_point;
    };

    struct collider_binding
    {
        int bone;
        Transform3D local;
        int scale_shape, kinematic;
    };

    struct effect_binding
    {
        int bone, copy_translation, target_bone;
        Transform3D inverse;
        Vector3 scale;
        Transform3D attachment, local;
    };

    enum class tail_mode : int
    {
        uniform,
        slow,
        graduated
    };

    struct emitter
    {
        Transform3D world;
        Vector3 velocity;
        float minimum, maximum, gravity, yaw, pitch;
        tail_mode tail;
        int attract, restore, count;
    };

    struct shot
    {
        const Transform3D& saved;
        int index;
        const Vector3& yaw_axis;
        const Vector3& pitch_axis;
    };

    static_assert(sizeof(emitter) == 96);

    int prepare_particle(particle_frame& particle, const body_input& body, const emitter& settings, const shot& input)
    {
        if (settings.restore)
        {
            particle.transform = rigid_body::rigid_pose(compose(settings.world, input.saved));
            return 1;
        }

        float tail;
        switch (settings.tail)
        {
            case tail_mode::uniform:
                tail = 1;
                break;
            case tail_mode::slow:
                tail = input.index == settings.count - 1 ? 1.f : .1f;
                break;
            case tail_mode::graduated:
                tail = (input.index + 1.f) / settings.count;
                break;
            default:
                return 0;
        }

        const float speed = settings.minimum + (settings.maximum - settings.minimum) * runtime_random::fraction();
        const float yaw = Math::deg_to_rad((runtime_random::fraction() * 2 - 1) * settings.yaw);
        const float pitch = Math::deg_to_rad((runtime_random::fraction() * 2 - 1) * settings.pitch);
        const auto& world = settings.world;
        const auto direction = settings.velocity.rotated(input.yaw_axis, yaw).rotated(input.pitch_axis, pitch);
        auto initial = compose(world, rigid_body::transform_of(body.rest));
        if (settings.attract)
            initial.origin = world.origin;

        const auto velocity = direction * speed * tail;
        particle.transform = rigid_body::rigid_pose(initial);
        particle.velocity = Float3(velocity.x, velocity.y, velocity.z);
        particle.gravity = settings.gravity * tail;
        return 1;
    }

    struct launch_source
    {
        Transform3D local, saved;
        int bone, scale_shape, kinematic;
    };

    struct launch_batch
    {
        uint64_t rig;
        body_input* bodies;
        const launch_source* sources;
        particle_frame* particles;
        effect_binding* bindings;
        int count;
    };

    static_assert(sizeof(launch_source) == 108 && sizeof(launch_batch) == 48);

    int prepare_particles(const launch_batch& batch, const emitter& settings)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(batch.rig));
        if (!rig)
            return 0;

        const auto yaw_axis = settings.restore ? Vector3() : settings.world.basis.get_column(1).normalized();
        const auto pitch_axis = settings.restore ? Vector3() : settings.world.basis.get_column(0).normalized();
        for (auto i = 0; i < batch.count; ++i)
        {
            const auto& source = batch.sources[i];
            const auto lengths = rigid_body::prepare_body(batch.bodies[i], {rig->get_bone_global_rest(source.bone), source.local, source.scale_shape, source.kinematic});
            batch.bindings[i].inverse = source.local.affine_inverse();
            batch.bindings[i].scale = lengths;
            if (!prepare_particle(batch.particles[i], batch.bodies[i], settings, {source.saved, i, yaw_axis, pitch_axis}))
                return 0;
        }

        return 1;
    }

    struct frame
    {
        body_input* targets;
        int count;
        float seconds;
        const collider_binding* bindings;
        uint64_t skeleton;
        Transform3D world;
    };

    struct launch
    {
        launch_batch batch;
        emitter settings;
        const joint_source* joints;
        int joint_count;
        frame* targets;
        handle id;
    };

    struct stream_frame
    {
        handle id;
        particle_frame* frames;
        int count;
        effect_binding* bindings;
        uint64_t rig;
        Transform3D effect_world;
    };

    struct stream_batch
    {
        const stream_frame* frames;
        int count;
        uint64_t skeleton;
        Transform3D world, target_world;
    };

    static_assert(sizeof(stream_batch) == 120 && offsetof(stream_batch, skeleton) == 16);
    static_assert(sizeof(collider_binding) == 60 && sizeof(effect_binding) == 168);
    static_assert(sizeof(particle_frame) == 64);
    static_assert(sizeof(launch) == 176 && sizeof(frame) == 80 && sizeof(stream_frame) == 88 && offsetof(stream_frame, effect_world) == 40);

    struct particle
    {
        Body* body = nullptr;
        uint16_t group, mask;
        int contact = -1;
        Float3 point {};
    };

    struct stream
    {
        std::vector<particle> particles;
        std::vector<JPH::Ref<TwoBodyConstraint>> joints;
    };

    struct target
    {
        BodyID body;
        uint16_t group, mask;
        int bone;
        pose last;
    };

    struct world final : ContactListener
    {
        static constexpr uint capacity = 1024;
        static constexpr ObjectLayer collider = 0;
        static constexpr ObjectLayer drop = 1;
        static constexpr ObjectLayer fixed = 2;
        static constexpr auto gravity = 9.8f;
        PhysicsSystem physics;
        slots<stream> streams;
        std::vector<target> targets;
        int active = 0;
        int dynamic_particles = 0;
        bool settled = false;

        struct filter final : BroadPhaseLayerInterface, ObjectVsBroadPhaseLayerFilter, ObjectLayerPairFilter
        {
            uint GetNumBroadPhaseLayers() const override
            {
                return 1;
            }

            BroadPhaseLayer GetBroadPhaseLayer(ObjectLayer) const override
            {
                return BroadPhaseLayer(0);
            }
            #if defined(JPH_EXTERNAL_PROFILE) || defined(JPH_PROFILE_ENABLED)
            const char* GetBroadPhaseLayerName(BroadPhaseLayer) const override
            {
                return "Liquid";
            }
            #endif
            bool ShouldCollide(ObjectLayer layer, BroadPhaseLayer) const override
            {
                return layer != fixed;
            }

            bool ShouldCollide(ObjectLayer a, ObjectLayer b) const override
            {
                return (a == collider && b == drop) || (b == collider && a == drop);
            }
        };

        world()
        {
            static filter layers;
            physics.Init(capacity, 1, capacity * 4, capacity, layers, layers, layers);
            physics.SetGravity(Vec3(0, -gravity, 0));
            physics.SetContactListener(this);
        }

        ~world() override
        {
            physics.SetContactListener(nullptr);
            streams.for_each([this](stream& shot)
            {
                clear(shot);
            });
            clear_targets();
        }

        ValidateResult OnContactValidate(const Body& a, const Body& b, RVec3Arg, const CollideShapeResult&) override
        {
            bool first = a.GetObjectLayer() == drop;
            auto& part = *reinterpret_cast<particle*>((first ? a : b).GetUserData());
            const auto& surface = targets[(first ? b : a).GetUserData()];
            return (part.group & surface.mask) && (surface.group & part.mask) ? ValidateResult::AcceptAllContactsForThisBodyPair : ValidateResult::RejectAllContactsForThisBodyPair;
        }

        void OnContactAdded(const Body& a, const Body& b, const ContactManifold& manifold, ContactSettings&) override
        {
            bool first = a.GetObjectLayer() == drop;
            auto& part = *reinterpret_cast<particle*>((first ? a : b).GetUserData());
            if (part.contact >= 0)
                return;

            const Body& surface = first ? b : a;
            part.contact = static_cast<int>(surface.GetUserData());
            auto point = first ? manifold.GetWorldSpaceContactPointOn2(0) : manifold.GetWorldSpaceContactPointOn1(0);
            Vec3 local = surface.GetRotation().Conjugated() * (point - surface.GetCenterOfMassPosition());
            local.StoreFloat3(&part.point);
        }

        void destroy(BodyID id)
        {
            auto& bodies = physics.GetBodyInterfaceNoLock();
            bodies.RemoveBody(id);
            bodies.DestroyBody(id);
        }

        void clear_targets()
        {
            for (const auto& surface : targets)
                destroy(surface.body);
            targets.clear();
        }

        void clear(stream& shot)
        {
            for (const auto& joint : shot.joints)
                physics.RemoveConstraint(joint);
            shot.joints.clear();
            for (const auto& part : shot.particles)
            {
                if (part.body)
                {
                    dynamic_particles -= part.body->IsDynamic();
                    destroy(part.body->GetID());
                }
            }
        }

        Body* create(const body_input& input, const pose& transform, particle* part, uint64_t tag)
        {
            ObjectLayer layer = part ? (input.mass > 0 ? drop : fixed) : collider;
            return rigid_body::create_body(physics.GetBodyInterfaceNoLock(), input, transform, {layer, tag, layer == drop});
        }

        bool bind_targets(const frame& input)
        {
            clear_targets();
            settled = false;
            targets.reserve(input.count);
            for (auto i = 0; i < input.count; ++i)
            {
                const auto& spec = input.targets[i];
                Body* body = create(spec, spec.rest, nullptr, i);
                if (!body)
                    return false;

                targets.push_back({body->GetID(), spec.group, spec.mask, input.bindings[i].bone, spec.rest});
            }

            return true;
        }

        void connect(stream& shot, const link& joint)
        {
            auto& a = *shot.particles[joint.source.first].body;
            auto& b = *shot.particles[joint.source.second].body;
            if (!a.IsDynamic() && !b.IsDynamic())
                return;

            auto* constraint = make_joint(a, b, joint);
            shot.joints.emplace_back(constraint);
            physics.AddConstraint(constraint);
        }

        static SixDOFConstraint* make_joint(Body& a, Body& b, const link& joint)
        {
            using axis = SixDOFConstraintSettings::EAxis;
            SixDOFConstraintSettings settings;
            settings.mSwingType = ESwingType::Cone;
            rigid_body::configure_joint(settings, joint, axis::Num);
            auto* constraint = static_cast<SixDOFConstraint*>(settings.Create(a, b));
            for (auto i = 0; i < axis::Num; ++i)
            {
                if (settings.mMotorSettings[i].mSpringSettings.mMode == ESpringMode::StiffnessAndDamping)
                    constraint->SetMotorState(static_cast<axis>(i), EMotorState::Position);
            }

            return constraint;
        }

        bool spawn(launch& input)
        {
            handle id = streams.create();
            auto& shot = *streams.find(id);
            shot.particles.resize(input.batch.count);
            auto& bodies = physics.GetBodyInterfaceNoLock();
            for (auto i = 0; i < input.batch.count; ++i)
            {
                auto& part = shot.particles[i];
                const auto& spec = input.batch.bodies[i];
                const auto& state = input.batch.particles[i];
                part.group = spec.group;
                part.mask = spec.mask;
                part.body = create(spec, state.transform, &part, reinterpret_cast<uint64_t>(&part));
                if (!part.body)
                {
                    clear(shot);
                    streams.erase(id);
                    return false;
                }

                if (part.body->IsDynamic())
                {
                    ++dynamic_particles;
                    bodies.SetLinearVelocity(part.body->GetID(), Vec3(state.velocity));
                    bodies.SetGravityFactor(part.body->GetID(), state.gravity / gravity);
                    if (state.attached)
                        attach(*part.body);
                }
            }

            shot.joints.reserve(input.joint_count);
            for (auto i = 0; i < input.joint_count; ++i)
                connect(shot, rigid_body::prepare_link(input.joints[i], input.batch.bodies, nullptr));

            input.id = id;
            ++active;
            return true;
        }

        void attach(Body& body)
        {
            --dynamic_particles;
            auto& bodies = physics.GetBodyInterfaceNoLock();
            auto id = body.GetID();
            bodies.SetLinearAndAngularVelocity(id, Vec3::sZero(), Vec3::sZero());
            bodies.SetObjectLayer(id, fixed);
            bodies.SetMotionType(id, EMotionType::Kinematic, EActivation::DontActivate);
        }

        bool sync(const stream_frame& input, AACharacterRig& skeleton, const Transform3D& world, const Transform3D& target_inverse)
        {
            auto* shot = streams.find(input.id);
            if (!shot || static_cast<int>(shot->particles.size()) != input.count)
                return false;

            auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
            if (!rig || !input.bindings || !input.frames)
                return false;

            const auto effect_inverse = input.effect_world.affine_inverse();
            auto& bodies = physics.GetBodyInterfaceNoLock();
            auto attached = false;
            int previous_bone = -1;
            Transform3D target_pose;
            for (auto i = 0; i < input.count; ++i)
            {
                auto& part = shot->particles[i];
                auto& state = input.frames[i];
                Body& body = *part.body;
                state.contact = part.contact;
                auto& binding = input.bindings[i];

                if (!body.IsDynamic())
                {
                    if (binding.target_bone >= 0)
                    {
                        if (previous_bone != binding.target_bone || rig == &skeleton)
                        {
                            previous_bone = binding.target_bone;
                            target_pose = compose(world, skeleton.get_bone_global_pose(previous_bone));
                        }

                        state.transform = rigid_body::rigid_pose(compose(target_pose, binding.attachment));
                    }

                    bodies.SetPositionAndRotationWhenChanged(body.GetID(), Vec3(state.transform.origin), Quat(state.transform.rotation), EActivation::DontActivate);
                }
                else
                {
                    if (part.contact >= 0)
                    {
                        attach(body);
                        attached = true;
                        state.contact_point = part.point;
                        part.contact = -1;
                    }

                    body.GetCenterOfMassPosition().StoreFloat3(&state.transform.origin);
                    body.GetRotation().GetXYZW().StoreFloat4(&state.transform.rotation);
                    body.GetLinearVelocity().StoreFloat3(&state.velocity);
                }

                const auto& origin = state.transform.origin;
                const auto& rotation = state.transform.rotation;
                const Transform3D world_pose(Basis(Quaternion(rotation.x, rotation.y, rotation.z, rotation.w)), Vector3(origin.x, origin.y, origin.z));

                if (!state.attached && state.contact >= 0)
                {
                    if (static_cast<size_t>(state.contact) >= targets.size())
                        return false;

                    binding.target_bone = targets[state.contact].bone;
                    const auto bone = compose(world, skeleton.get_bone_global_pose(binding.target_bone));
                    binding.attachment = compose(bone.affine_inverse(), world_pose);
                    state.attached = 1;
                }

                binding.local = compose(target_inverse, world_pose);

                if (binding.bone < 0)
                    continue;

                auto local = compose(compose(effect_inverse, world_pose), binding.inverse);
                local.basis = local.basis.scaled_local(binding.scale);

                if (!binding.copy_translation)
                    local.origin = rig->get_bone_global_pose(binding.bone).origin;

                const int parent = rig->get_bone_parent(binding.bone);
                rig->set_bone_pose(binding.bone, parent < 0 ? local : compose(rig->get_bone_global_pose(parent).affine_inverse(), local));
            }

            if (attached)
                for (const auto& joint : shot->joints)
                {
                    if (!joint->GetBody1()->IsDynamic() && !joint->GetBody2()->IsDynamic())
                        joint->SetEnabled(false);
                }

            return true;
        }

        void move_target(const target& surface, const pose& goal, float seconds)
        {
            auto& bodies = physics.GetBodyInterfaceNoLock();
            if (settled)
                bodies.SetPositionRotationAndVelocity(surface.body, Vec3(surface.last.origin), Quat(surface.last.rotation), Vec3::sZero(), Vec3::sZero());

            bodies.MoveKinematic(surface.body, Vec3(goal.origin), Quat(goal.rotation), seconds);
        }
    };

    bool update_targets(world& simulation, frame& update, bool initialize)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(update.skeleton));
        if (!rig || update.count < 0 || (update.count && (!update.targets || !update.bindings)))
            return false;

        const bool advance = update.seconds > 0;
        if (!initialize && advance && update.count != static_cast<int>(simulation.targets.size()))
            return false;

        const auto bone_count = static_cast<unsigned>(rig->get_bone_count());
        for (auto i = 0; i < update.count; ++i)
        {
            if (static_cast<unsigned>(update.bindings[i].bone) >= bone_count)
                return false;
        }

        const float ticks = initialize ? static_cast<float>(Engine::get_singleton()->get_physics_ticks_per_second()) : 0.f;
        int previous_bone = -1;
        Transform3D joint;
        for (auto i = 0; i < update.count; ++i)
        {
            const auto& binding = update.bindings[i];
            if (previous_bone != binding.bone)
            {
                previous_bone = binding.bone;
                joint = rig->get_bone_global_pose(previous_bone);
                if (!initialize)
                    rigid_body::normalize_axes(joint.basis);
            }

            auto& spec = update.targets[i];
            if (initialize)
                rigid_body::prepare_properties(spec, binding.scale_shape ? joint.basis.get_scale_abs() : Vector3(1, 1, 1), binding.kinematic, ticks);

            const auto local = initialize ? rigid_body::rigid(joint, binding.local) : compose(joint, binding.local).orthonormalized();
            spec.rest = rigid_body::rigid_pose(compose(update.world, local));
            if (!initialize && advance)
            {
                auto& surface = simulation.targets[i];
                if (simulation.dynamic_particles)
                    simulation.move_target(surface, spec.rest, update.seconds);
                else
                    surface.last = spec.rest;
            }
        }

        if (initialize && !simulation.bind_targets(update))
            return false;

        if (!advance)
            return true;

        // Preserve the last target pose while idle so the next sweep spans just one tick.
        simulation.settled = simulation.dynamic_particles == 0;
        if (simulation.settled)
            return true;

        if (initialize)
            for (auto i = 0; i < update.count; ++i)
                simulation.move_target(simulation.targets[i], update.targets[i].rest, update.seconds);

        constexpr auto collision_steps = 2;
        return rigid_body::step_rigid(simulation.physics, update.seconds, collision_steps);
    }

    bool bind(std::unique_ptr<world>& simulation, const binding_input& input)
    {
        auto command = static_cast<operation>(input.operation);
        if (command == operation::launch && !simulation)
            simulation = std::make_unique<world>();
        if (!simulation)
            return false;

        switch (command)
        {
            case operation::targets:
            case operation::advance:
                return input.size == sizeof(frame) && update_targets(*simulation, *static_cast<frame*>(input.payload), command == operation::targets);
            case operation::launch:
            {
                if (input.size != sizeof(launch))
                    return false;

                auto& request = *static_cast<launch*>(input.payload);
                const auto& batch = request.batch;
                if (!batch.bodies || !batch.particles || !batch.sources || !batch.bindings || batch.count <= 0 || request.joint_count < 0 || (request.joint_count && !request.joints))
                    return false;

                for (auto i = 0; i < request.joint_count; ++i)
                {
                    const auto& joint = request.joints[i];
                    if (static_cast<unsigned>(joint.first) >= static_cast<unsigned>(batch.count) || static_cast<unsigned>(joint.second) >= static_cast<unsigned>(batch.count) || joint.first == joint.second)
                        return false;
                }

                if (!prepare_particles(batch, request.settings) || (request.targets && !update_targets(*simulation, *request.targets, true)))
                    return false;

                return simulation->spawn(request);
            }
            case operation::sync:
            {
                if (input.size != sizeof(stream_batch))
                    return false;

                const auto& batch = *static_cast<const stream_batch*>(input.payload);
                auto* skeleton = ObjectDB::get_instance<AACharacterRig>(ObjectID(batch.skeleton));
                if (!skeleton)
                    return false;

                const auto target_inverse = batch.target_world.affine_inverse();
                for (auto i = 0; i < batch.count; ++i)
                {
                    if (!simulation->sync(batch.frames[i], *skeleton, batch.world, target_inverse))
                        return false;
                }

                return true;
            }
            case operation::remove:
            {
                if (input.size != sizeof(handle))
                    return false;

                handle id = *static_cast<handle*>(input.payload);
                auto* shot = simulation->streams.find(id);
                if (!shot)
                    return false;

                simulation->clear(*shot);
                simulation->streams.erase(id);
                if (--simulation->active == 0)
                    simulation.reset();

                return true;
            }
            default:
                return false;
        }
    }
}
