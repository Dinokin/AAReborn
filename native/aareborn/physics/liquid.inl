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

    enum class shape_type : int32_t
    {
        sphere,
        capsule,
        box
    };

    struct pose
    {
        Float3 origin;
        Float4 rotation;
    };

    struct body_input
    {
        pose rest;
        Float3 size;
        float radius, mass, friction, bounce, drag, spin_drag;
        Float3 angular_factor, linear_factor;
        shape_type shape;
        uint16_t group, mask;
    };

    struct link
    {
        int first, second;
        pose parent, child;
        Float3 lower[2], upper[2], stiffness[2], damping[2];
    };

    struct particle_frame
    {
        pose transform;
        Float3 velocity;
        float gravity;
        int attached, contact;
        Float3 contact_point;
    };

    struct launch
    {
        body_input* bodies;
        link* joints;
        particle_frame* frames;
        int count, joint_count;
        handle id;
    };

    struct frame
    {
        body_input* targets;
        int count;
        float seconds;
    };

    struct stream_frame
    {
        handle id;
        particle_frame* frames;
        int count;
    };

    static_assert(sizeof(body_input) == 96 && sizeof(link) == 160 && sizeof(particle_frame) == 64);
    static_assert(sizeof(launch) == 40 && sizeof(frame) == 16 && sizeof(stream_frame) == 24);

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
    };

    struct world final : ContactListener
    {
        static constexpr uint capacity = 1024;
        static constexpr ObjectLayer collider = 0;
        static constexpr ObjectLayer drop = 1;
        static constexpr ObjectLayer fixed = 2;
        static constexpr auto gravity = 9.8f;
        PhysicsSystem physics;
        JobSystemSingleThreaded jobs {cMaxPhysicsJobs};
        TempAllocatorImplWithMallocFallback scratch {512 * 1024};
        slots<stream> streams;
        std::vector<target> targets;
        int active = 0;

        struct filter final : BroadPhaseLayerInterface, ObjectVsBroadPhaseLayerFilter, ObjectLayerPairFilter
        {
            uint GetNumBroadPhaseLayers() const override { return 1; }
            BroadPhaseLayer GetBroadPhaseLayer(ObjectLayer) const override { return BroadPhaseLayer(0); }
            #if defined(JPH_EXTERNAL_PROFILE) || defined(JPH_PROFILE_ENABLED)
            const char* GetBroadPhaseLayerName(BroadPhaseLayer) const override { return "Liquid"; }
            #endif
            bool ShouldCollide(ObjectLayer layer, BroadPhaseLayer) const override { return layer != fixed; }
            bool ShouldCollide(ObjectLayer a, ObjectLayer b) const override { return (a == collider && b == drop) || (b == collider && a == drop); }
        };

        world()
        {
            static filter layers;
            physics.Init(capacity, 1, capacity * 4, capacity, layers, layers, layers);
            physics.SetGravity(Vec3(0, -gravity, 0));
            physics.SetContactListener(this);
        }

        ~world()
        {
            physics.SetContactListener(nullptr);
            streams.for_each([this](stream& shot) { clear(shot); });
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
            Vec3 local = surface.GetRotation().Conjugated() * (point - surface.GetPosition());
            local.StoreFloat3(&part.point);
        }

        void destroy(BodyID id)
        {
            auto& bodies = physics.GetBodyInterface();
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
                    destroy(part.body->GetID());
            }
        }

        Body* create(const body_input& input, const pose& transform, particle* part, uint64_t tag)
        {
            ObjectLayer layer = part ? (input.mass > 0 ? drop : fixed) : collider;
            return create_body(physics.GetBodyInterface(), input, transform, {layer, tag, layer == drop});
        }

        struct body_options
        {
            ObjectLayer layer;
            uint64_t tag;
            bool dynamic;
        };

        static Body* create_body(BodyInterface& bodies, const body_input& input, const pose& transform, body_options options)
        {
            JPH::RefConst<Shape> shape;
            switch (input.shape)
            {
                case shape_type::sphere:
                    shape = new SphereShape(input.radius);
                    break;
                case shape_type::capsule:
                    shape = new CapsuleShape(input.size.y * .5f, input.radius);
                    break;
                case shape_type::box:
                    shape = new BoxShape(Vec3(input.size), std::min(.05f, Vec3(input.size).ReduceMin()));
                    break;
                default:
                    return nullptr;
            }

            BodyCreationSettings settings(shape, Vec3(transform.origin), Quat(transform.rotation), options.dynamic ? EMotionType::Dynamic : EMotionType::Kinematic, options.layer);
            settings.mUserData = options.tag;
            settings.mFriction = input.friction;
            settings.mRestitution = input.bounce;
            if (options.dynamic)
            {
                settings.mMotionQuality = EMotionQuality::LinearCast;
                settings.mLinearDamping = input.drag;
                settings.mAngularDamping = input.spin_drag;
                settings.mOverrideMassProperties = EOverrideMassProperties::CalculateInertia;
                settings.mMassPropertiesOverride.mMass = input.mass;
                settings.mInertiaMultiplier = input.angular_factor.x > 0 ? 1 / input.angular_factor.x : 1;
                uint axes = 0;
                for (auto axis = 0; axis < 3; ++axis)
                {
                    if (Vec3(input.linear_factor)[axis] != 0)
                        axes |= 1u << axis;
                    if (Vec3(input.angular_factor)[axis] != 0)
                        axes |= 1u << (axis + 3);
                }
                if (axes)
                    settings.mAllowedDOFs = static_cast<EAllowedDOFs>(axes);
            }

            Body* body = bodies.CreateBody(settings);
            if (body)
                bodies.AddBody(body->GetID(), options.dynamic ? EActivation::Activate : EActivation::DontActivate);

            return body;
        }

        bool bind_targets(const frame& input)
        {
            clear_targets();
            targets.reserve(input.count);
            for (auto i = 0; i < input.count; ++i)
            {
                const auto& spec = input.targets[i];
                Body* body = create(spec, spec.rest, nullptr, i);
                if (!body)
                    return false;

                targets.push_back({body->GetID(), spec.group, spec.mask});
            }

            return true;
        }

        void connect(stream& shot, const link& joint)
        {
            auto& a = *shot.particles[joint.first].body;
            auto& b = *shot.particles[joint.second].body;
            if (!a.IsDynamic() && !b.IsDynamic())
                return;

            auto* constraint = make_joint(a, b, joint, ESwingType::Cone);
            shot.joints.emplace_back(constraint);
            physics.AddConstraint(constraint);
        }

        static SixDOFConstraint* make_joint(Body& a, Body& b, const link& joint, ESwingType swing)
        {
            SixDOFConstraintSettings settings;
            settings.mSwingType = swing;
            settings.mSpace = EConstraintSpace::LocalToBodyCOM;
            settings.mPosition1 = Vec3(joint.parent.origin);
            settings.mAxisX1 = Quat(joint.parent.rotation).RotateAxisX();
            settings.mAxisY1 = Quat(joint.parent.rotation).RotateAxisY();
            settings.mPosition2 = Vec3(joint.child.origin);
            settings.mAxisX2 = Quat(joint.child.rotation).RotateAxisX();
            settings.mAxisY2 = Quat(joint.child.rotation).RotateAxisY();
            using axis = SixDOFConstraintSettings::EAxis;
            for (auto i = 0; i < axis::Num; ++i)
            {
                float lower = Vec3(joint.lower[i / 3])[i % 3];
                float upper = Vec3(joint.upper[i / 3])[i % 3];
                if (lower == upper)
                {
                    settings.MakeFixedAxis(static_cast<axis>(i));
                    continue;
                }

                if (lower < upper)
                    settings.SetLimitedAxis(static_cast<axis>(i), lower, upper);

                float stiffness = Vec3(joint.stiffness[i / 3])[i % 3];
                if (stiffness > 0)
                    settings.mMotorSettings[i] = MotorSettings(ESpringMode::StiffnessAndDamping, stiffness, Vec3(joint.damping[i / 3])[i % 3]);
            }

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
            shot.particles.resize(input.count);
            auto& bodies = physics.GetBodyInterface();
            for (auto i = 0; i < input.count; ++i)
            {
                auto& part = shot.particles[i];
                const auto& spec = input.bodies[i];
                const auto& state = input.frames[i];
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
                    bodies.SetLinearVelocity(part.body->GetID(), Vec3(state.velocity));
                    bodies.SetGravityFactor(part.body->GetID(), state.gravity / gravity);
                    if (state.attached)
                        attach(*part.body);
                }
            }

            shot.joints.reserve(input.joint_count);
            for (auto i = 0; i < input.joint_count; ++i)
                connect(shot, input.joints[i]);

            input.id = id;
            ++active;
            return true;
        }

        void attach(Body& body)
        {
            auto& bodies = physics.GetBodyInterface();
            auto id = body.GetID();
            bodies.SetLinearAndAngularVelocity(id, Vec3::sZero(), Vec3::sZero());
            bodies.SetObjectLayer(id, fixed);
            bodies.SetMotionType(id, EMotionType::Kinematic, EActivation::DontActivate);
        }

        bool sync(const stream_frame& input)
        {
            auto* shot = streams.find(input.id);
            if (!shot || static_cast<int>(shot->particles.size()) != input.count)
                return false;

            auto& bodies = physics.GetBodyInterface();
            auto attached = false;
            for (auto i = 0; i < input.count; ++i)
            {
                auto& part = shot->particles[i];
                auto& state = input.frames[i];
                Body& body = *part.body;
                state.contact = part.contact;
                if (!body.IsDynamic())
                {
                    bodies.SetPositionAndRotationWhenChanged(body.GetID(), Vec3(state.transform.origin), Quat(state.transform.rotation), EActivation::DontActivate);
                    continue;
                }

                if (part.contact >= 0)
                {
                    attach(body);
                    attached = true;
                    state.contact_point = part.point;
                    part.contact = -1;
                }

                body.GetPosition().StoreFloat3(&state.transform.origin);
                body.GetRotation().GetXYZW().StoreFloat4(&state.transform.rotation);
                body.GetLinearVelocity().StoreFloat3(&state.velocity);
            }

            if (attached)
                for (const auto& joint : shot->joints)
                {
                    if (!joint->GetBody1()->IsDynamic() && !joint->GetBody2()->IsDynamic())
                        joint->SetEnabled(false);
                }

            return true;
        }

        bool advance(const frame& input)
        {
            if (input.count != static_cast<int>(targets.size()) || input.seconds <= 0)
                return false;

            auto& bodies = physics.GetBodyInterface();
            for (auto i = 0; i < input.count; ++i)
            {
                const auto& transform = input.targets[i].rest;
                bodies.MoveKinematic(targets[i].body, Vec3(transform.origin), Quat(transform.rotation), input.seconds);
            }
            return physics.Update(input.seconds, 2, &scratch, &jobs) == EPhysicsUpdateError::None;
        }
    };

    bool bind(std::unique_ptr<world>& simulation, const binding_input& input)
    {
        auto command = static_cast<operation>(input.operation);
        if (command == operation::targets && !simulation)
            simulation = std::make_unique<world>();
        if (!simulation)
            return false;

        switch (command)
        {
            case operation::targets:
            case operation::advance:
                {
                    if (input.size != sizeof(frame))
                        return false;

                    auto& update = *static_cast<frame*>(input.payload);
                    if (update.count < 0 || (update.count && !update.targets))
                        return false;

                    return command == operation::targets ? simulation->bind_targets(update) : simulation->advance(update);
                }
            case operation::launch:
                {
                    if (input.size != sizeof(launch))
                        return false;

                    auto& request = *static_cast<launch*>(input.payload);
                    if (!request.bodies || !request.frames || request.count <= 0 || request.joint_count < 0 || (request.joint_count && !request.joints))
                        return false;

                    for (auto i = 0; i < request.joint_count; ++i)
                    {
                        const auto& joint = request.joints[i];
                        if (static_cast<unsigned>(joint.first) >= static_cast<unsigned>(request.count) || static_cast<unsigned>(joint.second) >= static_cast<unsigned>(request.count) || joint.first == joint.second)
                            return false;
                    }
                    return simulation->spawn(request);
                }
            case operation::sync:
                return input.size == sizeof(stream_frame) && simulation->sync(*static_cast<stream_frame*>(input.payload));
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