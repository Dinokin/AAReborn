namespace rigid_body
{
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

    struct joint_source
    {
        int first, second;
        Transform3D local;
        Basis parent;
        int override_parent;
        Float3 lower[2], upper[2], stiffness[2], damping[2];
    };

    struct link
    {
        const joint_source& source;
        pose parent, child;
    };

    pose rigid_pose(const Transform3D& matrix)
    {
        const auto rotation = matrix.basis.get_rotation_quaternion();

        return {Float3(matrix.origin.x, matrix.origin.y, matrix.origin.z), Float4(rotation.x, rotation.y, rotation.z, rotation.w)};
    }

    struct definition
    {
        Transform3D pose, local;
        int scale_shape, kinematic;
    };

    Transform3D transform_of(const pose& source)
    {
        const auto& q = source.rotation;
        const auto& p = source.origin;
        return Transform3D(Basis(Quaternion(q.x, q.y, q.z, q.w)), Vector3(p.x, p.y, p.z));
    }

    void normalize_axes(Basis& basis)
    {
        for (auto axis = 0; axis < 3; ++axis)
            basis.set_column(axis, basis.get_column(axis).normalized());
    }

    Transform3D rigid(Transform3D bone, const Transform3D& local)
    {
        normalize_axes(bone.basis);
        return compose(bone, local).orthonormalized();
    }

    static_assert(sizeof(definition) == 104 && sizeof(joint_source) == 192 && sizeof(body_input) == 96);

    float drag(float damping, float ticks)
    {
        return ticks * (1 - std::pow(1 - std::clamp(damping, 0.f, 1.f), 1.f / ticks));
    }

    void prepare_properties(body_input& body, const Vector3& scale, bool kinematic, float ticks)
    {
        const float transverse = std::max(scale.x, scale.z);
        const float radius = body.shape == shape_type::sphere ? std::max(scale.y, transverse) : transverse;
        constexpr auto minimum = .01f;
        constexpr float maximum = 30;
        body.radius = std::clamp(body.radius * radius, minimum, maximum);
        body.size.x = std::clamp(std::abs(body.size.x) * scale.x, minimum, maximum);
        body.size.y = std::clamp(std::abs(body.size.y) * scale.y, minimum, maximum);
        body.size.z = std::clamp(std::abs(body.size.z) * scale.z, minimum, maximum);
        body.bounce = body.mass <= 0 && body.bounce == 1 ? 0 : std::clamp(body.bounce, 0.f, 1.f);
        body.mass = kinematic || body.mass <= 0 ? 0 : std::clamp(body.mass, .01f, 1000.f);
        body.friction = std::clamp(body.friction, 0.f, 1.f);
        body.drag = drag(body.drag, ticks);
        body.spin_drag = drag(body.spin_drag, ticks);
    }

    Vector3 prepare_body(body_input& body, const definition& source)
    {
        const auto lengths = source.pose.basis.get_scale_abs();
        prepare_properties(body, source.scale_shape ? lengths : Vector3(1, 1, 1), source.kinematic, static_cast<float>(Engine::get_singleton()->get_physics_ticks_per_second()));
        body.rest = rigid_pose(rigid(source.pose, source.local));

        return lengths;
    }

    link prepare_link(const joint_source& source, const body_input* bodies, const Transform3D* anchors)
    {
        const auto relative = anchors ? compose(anchors[source.first].inverse(), anchors[source.second]) : compose(transform_of(bodies[source.first].rest).affine_inverse(), transform_of(bodies[source.second].rest));
        auto parent = compose(relative, source.local);
        if (source.override_parent)
            parent.basis = source.parent;

        return {source, rigid_pose(parent), rigid_pose(source.local)};
    }

    struct body_options
    {
        ObjectLayer layer;
        uint64_t tag;
        bool dynamic;
    };

    Body* create_body(BodyInterface& bodies, const body_input& input, const pose& transform, body_options options)
    {
        RefConst<Shape> shape;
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

    void configure_joint(SixDOFConstraintSettings& settings, const link& joint, SixDOFConstraintSettings::EAxis end)
    {
        settings.mSpace = EConstraintSpace::LocalToBodyCOM;
        settings.mPosition1 = Vec3(joint.parent.origin);
        settings.mAxisX1 = Quat(joint.parent.rotation).RotateAxisX();
        settings.mAxisY1 = Quat(joint.parent.rotation).RotateAxisY();
        settings.mPosition2 = Vec3(joint.child.origin);
        settings.mAxisX2 = Quat(joint.child.rotation).RotateAxisX();
        settings.mAxisY2 = Quat(joint.child.rotation).RotateAxisY();
        using axis = SixDOFConstraintSettings::EAxis;
        for (auto i = 0; i < end; ++i)
        {
            float lower = Vec3(joint.source.lower[i / 3])[i % 3];
            float upper = Vec3(joint.source.upper[i / 3])[i % 3];
            if (lower == upper)
            {
                settings.MakeFixedAxis(static_cast<axis>(i));
                continue;
            }

            if (lower < upper)
                settings.SetLimitedAxis(static_cast<axis>(i), lower, upper);

            float stiffness = Vec3(joint.source.stiffness[i / 3])[i % 3];
            if (stiffness > 0)
                settings.mMotorSettings[i] = MotorSettings(ESpringMode::StiffnessAndDamping, stiffness, Vec3(joint.source.damping[i / 3])[i % 3]);
        }
    }

    // Hair and liquid step synchronously. Cloth workers have independent storage.
    struct rigid_workspace
    {
        // A 128 KiB pair queue plus 1024 contacts (~480 KiB), step arrays and islands.
        static constexpr uint scratch_bytes = 768 * 1024;
        JobSystemSingleThreaded jobs {cMaxPhysicsJobs};
        TempAllocatorImplWithMallocFallback scratch {scratch_bytes};
    };

    thread_local std::unique_ptr<rigid_workspace> rigid_work;

    bool step_rigid(PhysicsSystem& physics, float seconds, int steps)
    {
        if (!rigid_work)
            rigid_work = std::make_unique<rigid_workspace>();

        return physics.Update(seconds, steps, &rigid_work->scratch, &rigid_work->jobs) == EPhysicsUpdateError::None;
    }
}
