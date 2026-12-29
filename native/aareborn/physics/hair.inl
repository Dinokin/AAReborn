#include "hair_joint.inl"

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
        rigid_body::body_input* bodies;
        const bone_binding* bones;
        const rigid_body::joint_source* links;
        Transform3D* anchors;
        int32_t count, link_count, hair_count, neck;
        uint8_t* fit_bones;
        int32_t fit_capacity;
    };

    static_assert(sizeof(bone_binding) == 120 && sizeof(chain_input) == 64);

    struct strand_pose
    {
        Vec3 position;
        Quat rotation;

        static strand_pose from(const Transform3D& pose)
        {
            auto q = pose.basis.get_rotation_quaternion();

            return {Vec3(float3(pose.origin)), Quat(q.x, q.y, q.z, q.w)};
        }

        strand_pose blend(const strand_pose& next, float weight) const
        {
            return {interpolate(position, next.position, weight), rotation.SLERP(next.rotation, weight)};
        }
    };

    template <class T>
    struct samples
    {
        T previous, current;

        void push(const T& pose, bool initialize)
        {
            previous = initialize ? pose : current;
            current = pose;
        }

        T at(float weight) const
        {
            if (weight == 0)
                return previous;
            if constexpr (std::is_same_v<T, Vec3>)
                return interpolate(previous, current, weight);
            else if constexpr (std::is_same_v<T, Quat>)
                return weight == 1 ? current : previous.SLERP(current, weight);
            else
                return weight == 1 ? current : previous.blend(current, weight);
        }
    };

    struct writeback
    {
        int index, translation;
    };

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

    struct chains final : BroadPhaseLayerInterface, ObjectVsBroadPhaseLayerFilter, ObjectLayerPairFilter
    {
        static constexpr auto reset_distance_squared = .25f;
        static constexpr auto gravity = 9.81f;
        std::vector<segment> segments;
        std::vector<collision_filter> filters;
        fixed_step ticks;
        int neck_bone = -1;
        samples<strand_pose> head;
        strand_pose mount;
        std::vector<samples<strand_pose>> targets;
        std::vector<samples<Vec3>> forces, translations;
        std::vector<samples<Quat>> rotations;
        std::vector<int> driven;
        std::vector<wind_body> wind_bodies;
        std::vector<writeback> output;
        std::vector<initial_tilt> tilts;
        std::vector<JPH::Ref<TwoBodyConstraint>> constraints;
        PhysicsSystem physics;
        uint64_t sampled = UINT64_MAX;
        Vector3 origin;
        bool campus = false;
        bool wind_enabled = false;
        bool reset = true;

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
            return "Hair";
        }
        #endif
        bool ShouldCollide(ObjectLayer, BroadPhaseLayer) const override
        {
            return true;
        }

        bool ShouldCollide(ObjectLayer first, ObjectLayer second) const override
        {
            const auto& a = filters[first];
            const auto& b = filters[second];
            return (a.group & b.mask) && (b.group & a.mask);
        }

        ~chains() override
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
            for (auto i = 0; i < input.count; ++i)
            {
                const auto& anchor = input.bones[i];
                if (!(anchor.flags & back_anchor))
                    continue;

                const auto& root = input.bodies[i].rest.origin;
                if (root.z >= center.z || root.y <= center.y)
                    continue;

                if (tips.empty())
                {
                    for (auto j = 0; j < input.count; ++j)
                    {
                        const auto& body = input.bodies[j];
                        if (body.mass > 0 && body.rest.origin.y <= center.y && body.rest.origin.z > center.z && ShouldCollide(static_cast<ObjectLayer>(j), static_cast<ObjectLayer>(pelvis)))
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
            if (!input.bodies || !input.bones || input.count <= 0 || static_cast<uint>(input.count) >= cObjectLayerInvalid || input.link_count < 0 || (input.link_count && !input.links))
                return false;

            if (!input.anchors || input.hair_count <= 0 || input.hair_count > input.count || input.neck < 0 || input.neck >= skeleton.get_bone_count())
                return false;

            if (input.fit_bones && input.fit_capacity < skeleton.get_bone_count())
                return false;

            const auto neck = skeleton.get_bone_global_rest(input.neck);
            campus = skeleton.detail != nullptr;
            neck_bone = input.neck;
            const uint capacity = std::max(64, input.count);
            physics.Init(capacity, 1, capacity * 8, capacity * 4, *this, *this, *this);
            auto& bodies = physics.GetBodyInterfaceNoLock();
            int pelvis = -1;
            auto force_count = 0;
            auto translation_count = 0;
            segments.reserve(input.count);
            filters.reserve(input.count);
            AACharacterRig* rig = nullptr;
            auto multiple_rigs = false;
            for (auto i = 0; i < input.count; ++i)
            {
                auto& spec = input.bodies[i];
                const auto& bone = input.bones[i];
                if (!i || input.bones[i - 1].rig != bone.rig)
                    rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(bone.rig));

                if (!rig || bone.bone < 0 || bone.bone >= rig->get_bone_count() || (i >= input.hair_count && rig != &skeleton))
                    return false;

                // Joint anchors precede head and length adjustments. Collision shapes use fitted bones.
                if (i < input.hair_count)
                    input.anchors[i] = rigid_body::rigid(compose(neck, input.anchors[i]), bone.local);

                static_cast<void>(rigid_body::prepare_body(spec, {rig->get_bone_global_rest(bone.bone), bone.local, bone.flags & scale_shape, bone.flags & kinematic}));
                if (i >= input.hair_count)
                    spec.mass = 0;
                else if (spec.mass > 0)
                    wind_bodies.push_back({i, spec.linear_factor});

                filters.push_back({spec.group, spec.mask});
                Body* body = rigid_body::create_body(bodies, spec, spec.rest, {static_cast<ObjectLayer>(i), 0, spec.mass > 0});
                if (!body)
                    return false;

                int parent = rig->get_bone_parent(bone.bone);
                const auto& q = spec.rest.rotation;
                Vector3 center(spec.rest.origin.x, spec.rest.origin.y, spec.rest.origin.z);
                Vector3 offset = parent < 0 ? center : rig->get_bone_global_rest(parent).affine_inverse().xform(center);
                segments.push_back({bone, body, Basis(Quaternion(q.x, q.y, q.z, q.w)), offset, bone.local.inverse()});
                // Campus characters are about 20 units tall.
                constexpr auto campus_gravity_scale = 10.f;
                auto& binding = segments.back().binding;
                if (campus && i < input.hair_count)
                    binding.gravity *= campus_gravity_scale;

                if (body->IsDynamic())
                    bodies.SetGravityFactor(body->GetID(), bone.flags & local_gravity ? 0.f : -binding.gravity / gravity);
                if (!body->IsDynamic() || (bone.flags & local_gravity))
                {
                    driven.push_back(i);
                    if (body->IsDynamic())
                        ++force_count;
                }
                if (bone.flags & hip)
                    pelvis = i;
                if (bone.flags & write)
                {
                    if (!output.empty() && bone.rig != segments[output.front().index].binding.rig)
                        multiple_rigs = true;

                    output.push_back({i, (bone.flags & translate) ? translation_count++ : -1});
                }
            }

            if (pelvis >= 0)
                fit_back_hair(input, pelvis);

            std::sort(output.begin(), output.end(), [this](writeback a, writeback b)
            {
                return segments[a.index].binding.bone < segments[b.index].binding.bone;
            });
            // Keep the original sort's tie order within each rig.
            if (multiple_rigs)
                std::stable_sort(output.begin(), output.end(), [this](writeback a, writeback b)
                {
                    return segments[a.index].binding.rig < segments[b.index].binding.rig;
                });
            targets.resize(driven.size() - force_count);
            forces.resize(force_count);
            rotations.resize(output.size());
            translations.resize(translation_count);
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

                const auto link = rigid_body::prepare_link(source, nullptr, input.anchors);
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
                    rigid_body::configure_joint(settings, link, SixDOFConstraintSettings::EAxis::RotationX);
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
                const Vector3 draws {runtime_random::unit(), runtime_random::unit(), runtime_random::unit()};
                const auto force = (direction * draws).normalized() * (runtime_random::unit() * strength);
                const auto impulse = Vec3(force.x, force.y, force.z) * Vec3(target.linear_factor);
                if (!impulse.IsNearZero())
                    bodies.AddImpulse(segments[target.index].body->GetID(), impulse);
            }
        }

        void capture(const strand_pose& anchor, bool initialize)
        {
            auto inverse = anchor.rotation.Conjugated();
            for (size_t i = 0; i < output.size(); ++i)
            {
                const auto& joint = output[i];
                const auto* body = segments[joint.index].body;
                rotations[i].push(inverse * body->GetRotation(), initialize);
                if (joint.translation >= 0)
                    translations[joint.translation].push(inverse * (body->GetCenterOfMassPosition() - anchor.position), initialize);
            }
        }

        bool advance(const simulation_frame& frame, const Transform3D& world, AACharacterRig& skeleton)
        {
            auto& bodies = physics.GetBodyInterfaceNoLock();
            bool initialize = reset || frame.seconds > fixed_step::maximum_delta || (!campus && origin.distance_squared_to(frame.world.origin) > reset_distance_squared);
            if (initialize)
                ticks = {};

            ticks.advance(frame.seconds);
            auto neck = skeleton.get_bone_global_pose(neck_bone);
            rigid_body::normalize_axes(neck.basis);
            mount = strand_pose::from(neck);
            head.push(campus ? mount : strand_pose::from(compose(world, neck)), initialize);
            uint64_t current_rig = 0;
            AACharacterRig* rig = nullptr;
            Transform3D initial_world;
            size_t target_index = 0, force_index = 0;
            const size_t count = initialize ? segments.size() : driven.size();
            for (size_t i = 0; i < count; ++i)
            {
                size_t index = initialize ? i : driven[i];
                const auto& part = segments[index];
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
                        {
                            if (tilt.rig == current_rig)
                            {
                                Vector3 anchor = rig->get_bone_global_pose(tilt.anchor).origin;
                                Basis rotation(Vector3(1, 0, 0), tilt.pitch);
                                initial_world = compose(world, Transform3D(rotation, anchor - rotation.xform(anchor)));
                                break;
                            }
                        }
                    }
                }

                const auto& joint = rig->get_bone_global_pose(bone.bone);
                if (dynamic && (bone.flags & local_gravity))
                {
                    auto acceleration = world.basis.xform(joint.basis.get_column(1)).normalized() * bone.gravity;
                    auto force = Vec3(float3(acceleration)) / part.body->GetMotionProperties()->GetInverseMass();
                    forces[force_index++].push(force, initialize);
                }

                if (dynamic && !initialize)
                    continue;

                auto pose = campus && !initialize ? joint : compose(initialize && (bone.flags & tilt_on_reset) ? initial_world : world, joint);
                rigid_body::normalize_axes(pose.basis);
                auto target = strand_pose::from(compose(pose, bone.local));
                if (!dynamic)
                    targets[target_index++].push(target, initialize);

                if (initialize)
                    bodies.SetPositionRotationAndVelocity(id, target.position, target.rotation, Vec3::sZero(), Vec3::sZero());
            }

            if (initialize && !ticks.count)
                capture(head.current, true);

            constexpr auto duration = fixed_step::seconds;
            const bool apply_gust = ticks.count && wind_enabled && !frame.wind.is_zero_approx();
            const float strength = apply_gust ? frame.wind.length() : 0.f;
            for (auto tick = 0; tick < ticks.count; ++tick)
            {
                float weight = ticks.sample(tick);
                target_index = 0;
                force_index = 0;
                for (int index : driven)
                {
                    const auto* body = segments[index].body;
                    if (body->IsDynamic())
                    {
                        bodies.AddForce(body->GetID(), forces[force_index++].at(weight));
                    }
                    else
                    {
                        auto pose = targets[target_index++].at(weight);
                        bodies.MoveKinematic(body->GetID(), pose.position, pose.rotation, duration);
                    }
                }

                if (apply_gust)
                    apply_wind(frame.wind, strength);

                // One collision pass per tick left visible strand reversals at foot contact.
                constexpr auto collision_steps = 2;
                if (!rigid_body::step_rigid(physics, duration, collision_steps))
                    return false;

                if (tick >= ticks.count - 2)
                    capture(head.at(weight), initialize && !tick);
            }

            reset = false;
            if (!campus)
                origin = frame.world.origin;

            sampled = frame.frame;

            return true;
        }

        bool apply(const simulation_frame& frame, AACharacterRig& rig, uint64_t body_rig)
        {
            if (sampled != frame.frame && frame.seconds > 0)
            {
                auto* skeleton = ObjectDB::get_instance<AACharacterRig>(ObjectID(body_rig));
                if (!skeleton)
                    return false;

                // DEVIATION: AA2 used KYS on campus. Simulate detailed hair in avatar space so
                // fixed-tick travel and instant waypoint turns don't kick the strands between frames.
                Transform3D world;
                if (!campus)
                {
                    float scale = frame.world.basis.get_column(0).length();
                    if (scale == 0)
                        return true;

                    world = Transform3D(frame.world.basis.orthonormalized(), frame.world.origin / scale);
                }

                if (!advance(frame, world, *skeleton))
                    return false;
            }

            if (reset)
                return true;

            auto first = std::lower_bound(output.begin(), output.end(), frame.rig, [this](writeback joint, uint64_t id)
            {
                return segments[joint.index].binding.rig < id;
            });
            if (first == output.end() || segments[first->index].binding.rig != frame.rig)
                return true;

            const float blend = ticks.blend();
            for (auto it = first; it != output.end(); ++it)
            {
                const auto& part = segments[it->index];
                const auto& bone = part.binding;
                if (bone.rig != frame.rig)
                    break;

                // Interpolate in neck space so the roots follow the current animated head.
                auto q = mount.rotation * rotations[it - output.begin()].at(blend);
                Basis orientation(Quaternion(q.GetX(), q.GetY(), q.GetZ(), q.GetW()));

                const bool revision = (bone.flags & revise) && part.body->IsActive();
                if (revision)
                {
                    auto angles = part.rest.transpose_xform(orientation).get_euler(EulerOrder::ZYX);
                    orientation = part.rest * Basis::from_euler(limited(angles, bone.angle_min, bone.angle_max), EulerOrder::ZYX);
                }

                int parent = rig.get_bone_parent(bone.bone);
                const auto& parent_pose = parent < 0 ? Transform3D() : rig.get_bone_global_pose(parent);
                auto& pose = rig.modify(bone.bone);
                if (it->translation >= 0)
                {
                    auto parent_inverse = parent_pose.affine_inverse();
                    auto p = mount.position + mount.rotation * translations[it->translation].at(blend);
                    Vector3 origin_in_rig(p.GetX(), p.GetY(), p.GetZ());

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
                const auto& binding = *static_cast<const chain_input*>(input.payload);
                if (!fitted->bind(binding, *skeleton))
                    return false;

                if (binding.fit_bones)
                {
                    // Creator only needs to refit hair when an edit moves the neck or a bound collider.
                    auto mark = [&](int bone)
                    {
                        while (bone >= 0 && !binding.fit_bones[bone])
                        {
                            binding.fit_bones[bone] = 1;
                            bone = skeleton->get_bone_parent(bone);
                        }
                    };

                    mark(binding.neck);
                    for (int i = binding.hair_count; i < binding.count; ++i)
                        mark(binding.bones[i].bone);
                }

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
