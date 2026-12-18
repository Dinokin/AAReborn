#pragma once
#include <Jolt/Physics/Constraints/SwingTwistConstraint.h>
#include <Jolt/Physics/Collision/Shape/SphereShape.h>

namespace
{
    constexpr auto secondary_capacity = 1024;
    constexpr uint secondary_buckets = 16;

    struct secondary_world
    {
        PhysicsSystem physics;
        TempAllocatorImpl scratch {4096};
        std::bitset<secondary_capacity> used;
        int insertions = 0;

        secondary_world()
        {
            static layers<secondary_buckets> layers;
            physics.Init(secondary_capacity, 1, 64, 64, layers, layers, layers);
        }
    };

    enum class secondary_kind : int
    {
        tissue,
        ribbon,
        pendant
    };

    struct secondary_fit
    {
        secondary_kind kind;
        float radius, depth, support, flexibility;
        bool chest = false;
    };

    struct secondary_frame
    {
        Float3 center;
        Float4 rotation;
        Float3 contact;
        float radius;

        Mat44 matrix() const { return Mat44::sRotationTranslation(Quat(rotation), Vec3(center)); }
    };

    struct secondary
    {
        secondary_world& owner;
        secondary_frame previous;
        secondary_fit fit;
        Body* moving;
        Body* pivot = nullptr;
        JPH::Ref<TwoBodyConstraint> joint;
        BodyID contact;
        ObjectLayer layer;

        secondary(secondary_world& world, const secondary_fit& shape, const secondary_frame& pose, ObjectLayer slot) : owner(world), previous(pose), fit(shape), layer(slot)
        {
            owner.used.set(layer);
            if (fit.kind == secondary_kind::pendant)
                create_joint();
            else
                create_surface();
        }

        void create_joint()
        {
            auto& bodies = owner.physics.GetBodyInterface();
            Mat44 mount = previous.matrix();
            RefConst<Shape> bead = new SphereShape(fit.radius);
            pivot = bodies.CreateBodyWithoutID(BodyCreationSettings(bead, mount.GetTranslation(), Quat(previous.rotation), EMotionType::Kinematic, layer));
            moving = bodies.CreateBodyWithoutID(BodyCreationSettings(bead, mount * (Vec3::sAxisY() * -fit.depth), Quat(previous.rotation), EMotionType::Dynamic, layer));
            SwingTwistConstraintSettings hinge;
            hinge.mSpace = EConstraintSpace::LocalToBodyCOM;
            hinge.mPosition2 = Vec3::sAxisY() * fit.depth;
            hinge.mTwistAxis1 = hinge.mTwistAxis2 = Vec3::sAxisY();
            hinge.mPlaneAxis1 = hinge.mPlaneAxis2 = Vec3::sAxisX();
            hinge.mNormalHalfConeAngle = hinge.mPlaneHalfConeAngle = 0.65f;
            joint = hinge.Create(*pivot, *moving);
        }

        void create_surface()
        {
            JPH::Ref<surface_settings> surface = new surface_settings();
            surface->mInvBindMatrices.emplace_back(0, Mat44::sIdentity());
            constexpr float density_kg = 980;
            float mass = density_kg * 2 * fit.radius * fit.radius * fit.depth;
            float freedom = fit.radius * (0.36f - 0.21f * fit.support) * fit.flexibility;
            constexpr uint iterations = 3;
            constexpr float gravity = 9.81f;
            float sag = freedom * 0.30f;
            float compliance = sag / (mass * gravity);
            float volume_compliance = 0;
            float damping = (14 + 12 * fit.support) / fit.flexibility;
            float gravity_factor = 1;
            if (fit.chest)
            {
                // Three fixed base vertices leave just the tip free. A rigid volume locks its depth.
                float frequency = (3.4f + 1.6f * fit.support) / fit.flexibility;
                float omega = Math::TAU * frequency;
                float area_gradient = 4 * fit.radius * fit.radius;
                compliance = iterations / (mass * omega * omega);
                volume_compliance = compliance * area_gradient * area_gradient;
                damping = 0.5f * omega;
                gravity_factor = std::min(1.f, sag * omega * omega / gravity);
            }
            auto add = [&](Float3 rest, float limit)
            {
                auto index = static_cast<uint>(surface->mVertices.size());
                surface->mVertices.emplace_back(rest, Float3(0, 0, 0), limit > 0 ? 1 / mass : 0);
                surface->mSkinnedConstraints.emplace_back(index, limit, FLT_MAX, 0);
                surface->mSkinnedConstraints.back().mWeights[0] = surface_settings::SkinWeight(0, 1);
            };
            if (fit.kind == secondary_kind::tissue)
            {
                add(Float3(0, 0, 0), freedom);
                add(Float3(-fit.radius, -fit.radius, -fit.depth), 0);
                add(Float3(fit.radius, -fit.radius, -fit.depth), 0);
                add(Float3(0, fit.radius, -fit.depth), 0);
                surface->AddFace(surface_settings::Face(0, 1, 2));
                surface->AddFace(surface_settings::Face(0, 2, 3));
                surface->AddFace(surface_settings::Face(0, 3, 1));
                surface->AddFace(surface_settings::Face(1, 3, 2));
                surface->mVolumeConstraints.emplace_back(0, 2, 1, 3, volume_compliance);
                surface->CalculateVolumeConstraintVolumes();
                for (uint i = 1; i <= 3; ++i)
                    surface->mEdgeConstraints.emplace_back(0, i, compliance);
            }
            else
            {
                constexpr auto sections = 3;
                for (auto i = 0; i <= sections; ++i)
                {
                    float fraction = static_cast<float>(i) / sections;
                    add(Float3(0, -fit.depth * fraction, 0), fit.depth * fraction * 0.48f);
                    add(Float3(fit.radius, -fit.depth * fraction, 0), fit.depth * fraction * 0.48f);
                    if (i == 0)
                        continue;

                    uint edge = 2 * i;
                    surface->AddFace(surface_settings::Face(edge - 2, edge - 1, edge));
                    surface->AddFace(surface_settings::Face(edge, edge - 1, edge + 1));
                }
                surface_settings::VertexAttributes strap(0.000001f, 0.00001f, 0.04f);
                surface->CreateConstraints(&strap, 1, surface_settings::EBendType::Dihedral);
            }
            surface->CalculateEdgeLengths();
            surface->Optimize();
            surface->CalculateSkinnedConstraintNormals();
            SoftBodyCreationSettings settings(surface, RVec3::sZero(), Quat::sIdentity(), layer);
            settings.mUpdatePosition = false;
            settings.mAllowSleeping = false;
            settings.mNumIterations = iterations;
            settings.mLinearDamping = damping;
            settings.mGravityFactor = gravity_factor;
            settings.mVertexRadius = 0.002f;
            auto& bodies = owner.physics.GetBodyInterface();
            moving = bodies.CreateSoftBodyWithoutID(settings);
            Mat44 anchor = previous.matrix();
            soft().SkinVertices(Mat44::sIdentity(), &anchor, 1, true, owner.scratch);
            if (previous.radius > 0)
            {
                // CustomUpdate bypasses the normal broad-phase rebuild. Reclaim retired
                // tree nodes before repeated visibility changes exhaust Jolt's node pool.
                if (++owner.insertions == secondary_capacity / 2)
                {
                    owner.physics.OptimizeBroadPhase();
                    owner.insertions = 0;
                }

                BodyCreationSettings sphere(new SphereShape(previous.radius), Vec3(previous.contact), Quat::sIdentity(), EMotionType::Kinematic, layer);
                contact = bodies.CreateAndAddBody(sphere, EActivation::DontActivate);
            }
        }

        SoftBodyMotionProperties& soft() { return *static_cast<SoftBodyMotionProperties*>(moving->GetMotionProperties()); }

        ~secondary()
        {
            auto& bodies = owner.physics.GetBodyInterface();
            if (!contact.IsInvalid())
            {
                bodies.RemoveBody(contact);
                bodies.DestroyBody(contact);
            }
            joint = nullptr;
            if (pivot)
                bodies.DestroyBodyWithoutID(pivot);
            bodies.DestroyBodyWithoutID(moving);
            owner.used.reset(layer);
        }

        void swing(Mat44Arg target, float dt)
        {
            Quat rotation = target.GetQuaternion();
            pivot->MoveKinematic(target.GetTranslation(), rotation, dt);
            float drag = 1 / (1 + 5 * dt);
            moving->SetLinearVelocityClamped((moving->GetLinearVelocity() + owner.physics.GetGravity() * dt) * drag);
            moving->SetAngularVelocityClamped(moving->GetAngularVelocity() * drag);
            joint->SetupVelocityConstraint(dt);
            joint->WarmStartVelocityConstraint(0);
            for (auto pass = 0; pass < 4; ++pass)
                joint->SolveVelocityConstraint(dt);
            moving->AddPositionStep(moving->GetLinearVelocity() * dt);
            moving->AddRotationStep(moving->GetAngularVelocity() * dt);
            pivot->SetPositionAndRotationInternal(target.GetTranslation(), rotation);
            for (auto pass = 0; pass < 3; ++pass)
                joint->SolvePositionConstraint(dt, 0.7f);
        }

        void advance(const secondary_frame& pose, double elapsed, Float3& offset)
        {
            auto steps = static_cast<int>(std::ceil(static_cast<float>(elapsed / max_step)));
            for (auto step = 1; step <= steps; ++step)
            {
                float t = static_cast<float>(step) / steps;
                auto dt = static_cast<float>(elapsed / steps);
                Mat44 anchor = Mat44::sRotationTranslation(Quat(previous.rotation).SLERP(Quat(pose.rotation), t), interpolate(Vec3(previous.center), Vec3(pose.center), t));
                if (pivot)
                {
                    swing(anchor, dt);
                    continue;
                }

                if (!contact.IsInvalid())
                    owner.physics.GetBodyInterface().SetPosition(contact, interpolate(Vec3(previous.contact), Vec3(pose.contact), t), EActivation::DontActivate);
                soft().SkinVertices(Mat44::sIdentity(), &anchor, 1, false, owner.scratch);
                soft().CustomUpdate(dt, *moving, owner.physics);
            }
            Vec3 point = pivot ? moving->GetPosition() : soft().GetVertices()[fit.kind == secondary_kind::ribbon ? 6 : 0].mPosition;
            (pose.matrix().InversedRotationTranslation() * point).StoreFloat3(&offset);
            previous = pose;
        }
    };
}
