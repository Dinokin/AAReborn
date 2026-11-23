using Godot;
using SixDofJointAxisFlag = Godot.PhysicsServer3D.G6DofJointAxisFlag;
using Param = Godot.PhysicsServer3D.G6DofJointAxisParam;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.AI;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterPhysics : Node3D
{
    private const float MinimumBodySize = 0.01f;
    private const float MaximumBodySize = 30;
    private const float MinimumBodyMass = 0.01f;
    private const float MaximumBodyMass = 1000;
    private const float StandardGravity = 9.8f;
    private const int AxisCount = 3;
    private const int NoBone = -1;
    private const int SupportedJointType = 0;
    private const float InertiaScale = 0.4f;
    private const float MinimumInertia = 0.001f;
    private const int BpsCollisionLayerCount = 16;
    private const float BulletLimitErrorReduction = 0.2f;

    // Firmer accessory motion; only hair/clothing carriers opt in.
    private const float MotionStiffnessScale = 1.10f;
    private const float MotionDampingScale = 1.15f;
    private sealed record Body(
        CharacterRig Rig,
        int Bone,
        BpsBody Definition,
        RigidBody3D RigidBody,
        Transform3D BoneRest,
        Transform3D RigidRest,
        int ParentBone,
        Vector3 ParentRestOrigin,
        float Inertia);
    private sealed record Joint(
        Rid Rid,
        Body BodyA,
        Body BodyB,
        BpsJoint Definition,
        Transform3D FrameA,
        Transform3D FrameB,
        Vector3 AngularRest);
    private readonly List<(CharacterRig Rig, BpsModel Model, bool FloorGravity, bool TuneMotion)> _carriers = [];
    private readonly List<Body> _bodies = [];
    private readonly List<Joint> _joints = [];
    private Body[] _writeback = [];

    internal bool UseUpperCollisionLayers
    {
        get; set;
    }
    internal bool UseRigScaleForWriteback
    {
        get; init;
    }

    internal bool WritesBone(Skeleton3D rig, int bone)
    {
        foreach (var body in _writeback)
        {
            if (body.Bone == bone && body.Rig.Skeleton == rig)
                return true;
        }

        return false;
    }

    public void AddCarrier(
        CharacterRig rig,
        BpsModel? model,
        bool floorGravity = false,
        bool tuneMotion = false)
    {
        if (model is not null)
        {
            var carrier = (rig, model, floorGravity, tuneMotion);
            _carriers.Add(carrier);
        }
    }

    internal void RemoveCarrier(CharacterRig rig)
    {
        _carriers.RemoveAll(
            carrier => ReferenceEquals(carrier.Rig, rig));
    }

    internal void RebuildForPose(Action setPose)
    {
        // The old joints are anchored to the old pose. Recreate them with the new bodies
        // instead of teleporting the existing colliders and carrying their velocities across.
        ClearJoints();
        foreach (var body in _bodies)
        {
            RemoveChild(body.RigidBody);
            body.RigidBody.QueueFree();
        }
        _bodies.Clear();
        setPose();
        BindBodies();
    }

    public override void _Ready()
    {
        BindBodies();
    }

    private void BindBodies()
    {
        _liquidAttachmentBones.Clear();
        foreach (var (rig, model, floorGravity, tuneMotion) in _carriers)
        {
            var bodies = new Body?[model.Bodies.Length];
            for (int bodyIndex = 0; bodyIndex < bodies.Length; bodyIndex++)
            {
                int boneIndex = FindBodyBone(rig, model, bodyIndex);
                if (boneIndex >= 0)
                {
                    var bodyDefinition = model.Bodies[bodyIndex];
                    var bodyData = floorGravity ? bodyDefinition with
                    {
                        LocalGravity = false
                    } : bodyDefinition;
                    float dampingScale = tuneMotion ? MotionDampingScale : 1;
                    bodies[bodyIndex] = CreateBody(
                        rig,
                        boneIndex,
                        bodyData,
                        dampingScale);
                    if (ReferenceEquals(model, _bodyCollisionAsset) && bodies[bodyIndex] is { } target)
                        _liquidAttachmentBones.Add(target.RigidBody, target.Definition.Name);
                }
            }
            foreach (var joint in model.Joints)
            {
                if (joint.Type == SupportedJointType && bodies[joint.BodyAIndex] is { } bodyA && bodies[joint.BodyBIndex] is { } bodyB && !(bodyA.RigidBody.Freeze && bodyB.RigidBody.Freeze))
                {
                    global::AAReborn.Characters.Rendering.Shared.CharacterPhysics.Body jointBodyA = bodyA;
                    global::AAReborn.Characters.Rendering.Shared.CharacterPhysics.Body jointBodyB = bodyB;
                    global::AAReborn.Formats.Original.Models.BpsJoint jointDefinition = tuneMotion ? joint with
                    {
                        LinearStiffness = joint.LinearStiffness * MotionStiffnessScale,
                        AngularStiffness = joint.AngularStiffness * MotionStiffnessScale,
                    } : joint;
                    CreateJoint(jointBodyA, jointBodyB, jointDefinition);
                }
            }
        }
        // Bullet's BPS masks require permission from both bodies. Godot can collide on a one-way match.
        for (int bodyIndexA = 0; bodyIndexA < _bodies.Count; bodyIndexA++)
        {
            for (int bodyIndexB = bodyIndexA + 1; bodyIndexB < _bodies.Count; bodyIndexB++)
            {
                var bodyA = _bodies[bodyIndexA];
                var bodyB = _bodies[bodyIndexB];
                if (HasOneWayCollision(bodyA.Definition, bodyB.Definition))
                {
                    bodyA.RigidBody.AddCollisionExceptionWith(bodyB.RigidBody);
                    bodyB.RigidBody.AddCollisionExceptionWith(bodyA.RigidBody);
                }
            }
        }

        foreach (var source in _liquidSources)
            SetLiquidContactExceptions(source, ignore: true);

        _writeback = _bodies.Where(
            body => body.Definition.Writeback && !body.RigidBody.Freeze)
            .OrderBy(
                body => body.Bone)
            .ToArray();
        SetMeta("dynamic_bodies", _writeback.Length);
        SetMeta("constraints", _joints.Count);
        bool hasBodies = _bodies.Count != 0;
        SetPhysicsProcess(hasBodies);
    }

    private static bool HasOneWayCollision(BpsBody bodyA, BpsBody bodyB)
    {
        return ((bodyA.Group & bodyB.CollidesWith) != 0) != ((bodyB.Group & bodyA.CollidesWith) != 0);
    }

    private static int FindBodyBone(CharacterRig rig, BpsModel model, int body)
    {
        int bone = rig.Find(model.Bodies[body].Name);
        if (bone >= 0 || model.Bodies[body].Mass > 0)
        {
            return bone;
        }

        // Modded BPS anchors can retain an old name after the model's parent bone is renamed.
        int parentBoneIndex = NoBone;
        foreach (var joint in model.Joints)
        {
            if (joint.Type != SupportedJointType || joint.BodyAIndex != body)
            {
                continue;
            }

            int childBoneIndex = rig.Find(model.Bodies[joint.BodyBIndex].Name);
            if (childBoneIndex < 0)
            {
                continue;
            }

            int candidate = rig.Skeleton.GetBoneParent(childBoneIndex);
            if (candidate < 0 || (parentBoneIndex >= 0 && parentBoneIndex != candidate))
            {
                return NoBone;
            }

            parentBoneIndex = candidate;
        }

        return parentBoneIndex;
    }

    public override void _ExitTree()
    {
        ClearJoints();
    }

    private void ClearJoints()
    {
        foreach (var joint in _joints)
        {
            PhysicsServer3D.FreeRid(joint.Rid);
        }

        _joints.Clear();
    }

    internal void ApplyWind(Vector3 direction, float strength)
    {
        foreach (var body in _bodies)
        {
            if (body.RigidBody.Freeze)
                continue;

            var weights = new Vector3(CampusRandom.DrawUnit(), CampusRandom.DrawUnit(), CampusRandom.DrawUnit());
            var weightedDirection = direction * weights;
            float magnitude = CampusRandom.DrawUnit() * strength;
            // DEVIATION: original integrated BPS impulses in Bullet; now Godot uses its physics tick and bound body mass. Reason: Godot owns rigid-body integration.
            if (weightedDirection != Vector3.Zero && magnitude != 0)
                body.RigidBody.ApplyCentralImpulse(weightedDirection.Normalized() * magnitude * body.Definition.LinearFactor);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        foreach (var body in _bodies)
        {
            if (body.RigidBody.Freeze)
            {
                var bone = body.Rig.Skeleton.GetBoneGlobalPose(body.Bone);
                var boundTransform = RigidTransform(bone, body.Definition.Local);
                if (!body.RigidBody.Transform.IsEqualApprox(boundTransform))
                {
                    body.RigidBody.Transform = boundTransform;
                }
            }
            else if (body.Definition.LocalGravity && !body.RigidBody.Sleeping)
            {
                var bone = body.Rig.Skeleton.GetBoneGlobalPose(body.Bone);
                global::Godot.RigidBody3D rigidBody = body.RigidBody;
                global::Godot.Vector3 worldGravityForce = (GlobalBasis * bone.Basis.Y).Normalized() * (body.Definition.Gravity * body.RigidBody.Mass);
                rigidBody.ApplyCentralForce(worldGravityForce);
            }
        }
        foreach (var joint in _joints)
        {
            global::AAReborn.Characters.Rendering.Shared.CharacterPhysics.Joint springJoint = joint;
            float stepSeconds = (float)delta;
            ApplySpring(springJoint, stepSeconds);
        }

        foreach (var body in _writeback)
        {
            WriteBone(body);
        }
    }

    private Body? CreateBody(
        CharacterRig rig,
        int bone,
        BpsBody bodyDefinition,
        float dampingScale)
    {
        var pose = rig.Skeleton.GetBoneGlobalPose(bone);
        if (!pose.IsFinite() || Mathf.IsZeroApprox(pose.Basis.Determinant()))
        {
            return null;
        }

        var scale = bodyDefinition.ScaleShape ? AxisLengths(pose.Basis) : Vector3.One;
        float transverseScale = Mathf.Max(scale.X, scale.Z);
        float radiusScale = bodyDefinition.Shape == BpsShape.Sphere ? Mathf.Max(scale.Y, transverseScale) : transverseScale;
        float scaledRadius = bodyDefinition.Radius * radiusScale;
        float radius = Mathf.Clamp(scaledRadius, MinimumBodySize, MaximumBodySize);
        var scaledSize = bodyDefinition.Size.Abs() * scale;
        var minimumSize = Vector3.One * MinimumBodySize;
        var maximumSize = Vector3.One * MaximumBodySize;
        var boundedShapeDimensions = scaledSize.Clamp(minimumSize, maximumSize);
        Shape3D? shape = CreateShape(bodyDefinition.Shape, radius, boundedShapeDimensions);
        if (shape is null)
        {
            return null;
        }

        var initial = RigidTransform(pose, bodyDefinition.Local);
        int collisionLayerOffset = UseUpperCollisionLayers ? BpsCollisionLayerCount : 0;
        // AA2 moves both types with their bone, but only mode 1 contributes kinematic contact velocity (0x62B929).
        bool kinematic = bodyDefinition.MotionState == BpsMotionState.Kinematic;
        var rigidBody = new RigidBody3D
        {
            Name = $"BpsBody{_bodies.Count}",
            Transform = initial,
            Freeze = bodyDefinition.Mass <= 0 || kinematic,
            FreezeMode = kinematic ? RigidBody3D.FreezeModeEnum.Kinematic : RigidBody3D.FreezeModeEnum.Static,
            Mass = Mathf.Clamp(bodyDefinition.Mass, MinimumBodyMass, MaximumBodyMass),
            GravityScale = bodyDefinition.LocalGravity ? 0 : -bodyDefinition.Gravity / StandardGravity,
            LinearDampMode = RigidBody3D.DampMode.Replace,
            AngularDampMode = RigidBody3D.DampMode.Replace,
            LinearDamp = DampingRate(bodyDefinition.LinearDamping) * dampingScale,
            AngularDamp = DampingRate(bodyDefinition.AngularDamping) * dampingScale,
            CollisionLayer = (uint)bodyDefinition.Group << collisionLayerOffset,
            CollisionMask = (uint)bodyDefinition.CollidesWith << collisionLayerOffset,
            AxisLockLinearX = bodyDefinition.LinearFactor.X == 0,
            AxisLockLinearY = bodyDefinition.LinearFactor.Y == 0,
            AxisLockLinearZ = bodyDefinition.LinearFactor.Z == 0,
            AxisLockAngularX = bodyDefinition.AngularFactor.X == 0,
            AxisLockAngularY = bodyDefinition.AngularFactor.Y == 0,
            AxisLockAngularZ = bodyDefinition.AngularFactor.Z == 0,
            PhysicsMaterialOverride = new PhysicsMaterial
            {
                Friction = Mathf.Clamp(bodyDefinition.Friction, 0, 1),
                // Bullet multiplies restitution: a fixed body with 1 leaves the
                // accessory's bounce unchanged. Godot adds it instead, where
                // the neutral value is 0. Copying 1 made every contact elastic.
                Bounce = bodyDefinition.Mass <= 0 && bodyDefinition.Restitution == 1
                    ? 0 : Mathf.Clamp(bodyDefinition.Restitution, 0, 1),
            },
        };
        var collisionShape = new CollisionShape3D
        {
            Shape = shape
        };
        rigidBody.AddChild(collisionShape);
        AddChild(rigidBody);
        float width;
        if (bodyDefinition.Shape == BpsShape.Box)
        {
            width = boundedShapeDimensions.Length();
        }
        else
        {
            float halfHeight = boundedShapeDimensions.Y * 0.5f;
            width = Mathf.Max(radius, halfHeight);
        }
        int parentBoneIndex = rig.Skeleton.GetBoneParent(bone);
        var parentOrigin = parentBoneIndex >= 0 && bodyDefinition.Revision && bodyDefinition.CopyTranslation
            ? rig.Skeleton.GetBoneGlobalPose(parentBoneIndex).AffineInverse() * initial.Origin : Vector3.Zero;
        global::AAReborn.Characters.Rendering.Shared.CharacterRig bodyRig = rig;
        int bodyBoneIndex = bone;
        global::AAReborn.Formats.Original.Models.BpsBody storedBodyDefinition = bodyDefinition;
        global::Godot.RigidBody3D boundRigidBody = rigidBody;
        global::Godot.Transform3D boneRestTransform = pose;
        global::Godot.Transform3D rigidRestTransform = initial;
        int storedParentBoneIndex = parentBoneIndex;
        global::Godot.Vector3 parentLocalRestOrigin = parentOrigin;
        float estimatedInertia = rigidBody.Mass * width * width * InertiaScale;
        float boundedInertia = Mathf.Max(MinimumInertia, estimatedInertia);
        var boundBody = new Body(
            bodyRig,
            bodyBoneIndex,
            storedBodyDefinition,
            boundRigidBody,
            boneRestTransform,
            rigidRestTransform,
            storedParentBoneIndex,
            parentLocalRestOrigin,
            boundedInertia);
        _bodies.Add(boundBody);

        return boundBody;
    }

    private static Transform3D RigidTransform(Transform3D bone, Transform3D local)
    {
        // AA2 normalizes the bone axes before applying the BPS offset (0x476C00).
        var normalizedBone = new Transform3D(new Basis(bone.Basis.X.Normalized(), bone.Basis.Y.Normalized(), bone.Basis.Z.Normalized()), bone.Origin);

        return (normalizedBone * local).Orthonormalized();
    }

    private static Shape3D? CreateShape(BpsShape shape, float radius, Vector3 shapeDimensions)
    {
        switch (shape)
        {
            case BpsShape.Sphere:
                return new SphereShape3D
                {
                    Radius = radius
                };
            case BpsShape.Capsule:
                return new CapsuleShape3D
                {
                    Radius = radius,
                    Height = shapeDimensions.Y + 2 * radius
                };
            case BpsShape.Box:
                return new BoxShape3D
                {
                    Size = shapeDimensions * 2
                };
            default:
                return null;
        }
    }

    private void CreateJoint(Body bodyA, Body bodyB, BpsJoint jointDefinition)
    {
        var frameA = bodyA.RigidRest.AffineInverse() * bodyB.RigidRest * jointDefinition.Local;
        if (jointDefinition.ParentBasis is { } basis)
        {
            frameA.Basis = basis;
        }

        var rid = PhysicsServer3D.JointCreate();
        global::Godot.Rid jointRid = rid;
        global::Godot.Rid bodyARid = bodyA.RigidBody.GetRid();
        global::Godot.Transform3D bodyALocalJointFrame = frameA;
        global::Godot.Rid bodyBRid = bodyB.RigidBody.GetRid();
        PhysicsServer3D.JointMakeGeneric6Dof(
            jointRid,
            bodyARid,
            bodyALocalJointFrame,
            bodyBRid,
            jointDefinition.Local);
        PhysicsServer3D.JointDisableCollisionsBetweenBodies(rid, true);
        for (int axisIndex = 0; axisIndex < AxisCount; axisIndex++)
        {
            var axis = (Vector3.Axis)axisIndex;
            // Godot uses LinearRestitution to correct positional limit error.
            PhysicsServer3D.Generic6DofJointSetParam(rid, axis, Param.LinearRestitution, BulletLimitErrorReduction);
            PhysicsServer3D.Generic6DofJointSetParam(rid, axis, Param.AngularErp, BulletLimitErrorReduction);
            PhysicsServer3D.Generic6DofJointSetParam(
                rid,
                axis,
                Param.LinearLowerLimit,
                jointDefinition.LinearLower[axisIndex]);
            PhysicsServer3D.Generic6DofJointSetParam(
                rid,
                axis,
                Param.LinearUpperLimit,
                jointDefinition.LinearUpper[axisIndex]);
            global::Godot.Rid linearLimitJointRid = rid;
            global::Godot.Vector3.Axis linearLimitAxis = axis;
            bool enableLinearLimit = jointDefinition.LinearLower[axisIndex] <= jointDefinition.LinearUpper[axisIndex];
            PhysicsServer3D.Generic6DofJointSetFlag(
                linearLimitJointRid,
                linearLimitAxis,
                SixDofJointAxisFlag.EnableLinearLimit,
                enableLinearLimit);
            PhysicsServer3D.Generic6DofJointSetParam(
                rid,
                axis,
                Param.AngularLowerLimit,
                jointDefinition.AngularLower[axisIndex]);
            PhysicsServer3D.Generic6DofJointSetParam(
                rid,
                axis,
                Param.AngularUpperLimit,
                jointDefinition.AngularUpper[axisIndex]);
            global::Godot.Rid angularLimitJointRid = rid;
            global::Godot.Vector3.Axis angularLimitAxis = axis;
            bool enableAngularLimit = jointDefinition.AngularLower[axisIndex] <= jointDefinition.AngularUpper[axisIndex];
            PhysicsServer3D.Generic6DofJointSetFlag(
                angularLimitJointRid,
                angularLimitAxis,
                SixDofJointAxisFlag.EnableAngularLimit,
                enableAngularLimit);
        }
        var initialA = bodyA.RigidRest * frameA;
        var initialB = bodyB.RigidRest * jointDefinition.Local;
        var rest = (initialA.Basis.Inverse() * initialB.Basis).GetEuler(EulerOrder.Zyx);
        var joint = new Joint(
            rid,
            bodyA,
            bodyB,
            jointDefinition,
            frameA,
            jointDefinition.Local,
            rest);
        _joints.Add(joint);
    }

    private static void ApplySpring(Joint joint, float delta)
    {
        var bodyA = joint.BodyA.RigidBody;
        var bodyB = joint.BodyB.RigidBody;
        if ((bodyA.Freeze || bodyA.Sleeping) && (bodyB.Freeze || bodyB.Sleeping))
        {
            return;
        }
        // RigidBody velocities and applied forces are world-space. Conversation
        // interruptions rotate/offset each model, so local frames cannot be mixed
        // with those velocities (or passed as world-space force offsets).
        var frameA = bodyA.GlobalTransform * joint.FrameA;
        var frameB = bodyB.GlobalTransform * joint.FrameB;
        var inverse = frameA.Basis.Inverse();
        var offsetA = frameA.Origin - bodyA.GlobalPosition;
        var offsetB = frameB.Origin - bodyB.GlobalPosition;
        var separation = inverse * (frameB.Origin - frameA.Origin);
        var velocityA = bodyA.LinearVelocity + bodyA.AngularVelocity.Cross(offsetA);
        var velocityB = bodyB.LinearVelocity + bodyB.AngularVelocity.Cross(offsetB);
        var velocity = inverse * (velocityB - velocityA);
        var rotation = (inverse * frameB.Basis).GetEuler(EulerOrder.Zyx) - joint.AngularRest;
        var angularVelocity = inverse * (bodyB.AngularVelocity - bodyA.AngularVelocity);
        float mass = Reduced(
            bodyA.Freeze,
            bodyA.Mass,
            bodyB.Freeze,
            bodyB.Mass);
        float inertia = Reduced(
            bodyA.Freeze,
            joint.BodyA.Inertia,
            bodyB.Freeze,
            joint.BodyB.Inertia);
        var jointDefinition = joint.Definition;
        var force = frameA.Basis * Response(
            separation,
            velocity,
            jointDefinition.LinearLower,
            jointDefinition.LinearUpper,
            jointDefinition.LinearStiffness,
            jointDefinition.LinearDamping,
            mass,
            delta);
        var torque = frameA.Basis * Response(
            rotation,
            angularVelocity,
            jointDefinition.AngularLower,
            jointDefinition.AngularUpper,
            jointDefinition.AngularStiffness,
            jointDefinition.AngularDamping,
            inertia,
            delta);
        if (!bodyA.Freeze)
        {
            if (!force.IsZeroApprox())
            {
                global::Godot.RigidBody3D forceBodyA = bodyA;
                global::Godot.Vector3 reactionForce = -force;
                forceBodyA.ApplyForce(reactionForce, offsetA);
            }

            if (!torque.IsZeroApprox())
            {
                global::Godot.RigidBody3D torqueBodyA = bodyA;
                global::Godot.Vector3 reactionTorque = -torque;
                torqueBodyA.ApplyTorque(reactionTorque);
            }
        }
        if (!bodyB.Freeze)
        {
            if (!force.IsZeroApprox())
            {
                bodyB.ApplyForce(force, offsetB);
            }

            if (!torque.IsZeroApprox())
            {
                bodyB.ApplyTorque(torque);
            }
        }
    }

    private static float Reduced(
        bool fixedA,
        float a,
        bool fixedB,
        float b)
    {
        return fixedA ? b : fixedB ? a : a * b / (a + b);
    }

    private static float DampingRate(float damping)
    {
        // AA2 multiplies velocity by (1 - damping)^step (0x65E850). Godot applies a linear loss per tick.
        int ticksPerSecond = Engine.PhysicsTicksPerSecond;
        float velocityRetention = Mathf.Pow(1 - Mathf.Clamp(damping, 0, 1), 1f / ticksPerSecond);

        return (1 - velocityRetention) * ticksPerSecond;
    }

    private static Vector3 Response(
        Vector3 displacement,
        Vector3 speed,
        Vector3 lower,
        Vector3 upper,
        Vector3 stiffness,
        Vector3 damping,
        float mass,
        float step)
    {
        var response = Vector3.Zero;
        for (int axisIndex = 0; axisIndex < AxisCount; axisIndex++)
        {
            if (lower[axisIndex] == upper[axisIndex] || stiffness[axisIndex] <= 0)
            {
                continue;
            }
            // Apply the BPS spring separately from the engine's hard joint limits.
            float axisStiffness = stiffness[axisIndex];
            const float springMassScale = 0.20f;
            float stabilityStiffnessLimit = mass * springMassScale / (step * step);
            float rate = Mathf.Min(axisStiffness, stabilityStiffnessLimit);
            float nonnegativeDamping = Mathf.Max(damping[axisIndex], 0);
            float cappedDamping = Mathf.Min(nonnegativeDamping, 1);
            float doubledDamping = cappedDamping * 2;
            float rateMass = rate * mass;
            float dampingFrequency = Mathf.Sqrt(rateMass);
            float drag = doubledDamping * dampingFrequency;
            response[axisIndex] = -rate * displacement[axisIndex] - drag * speed[axisIndex];
        }

        return response;
    }

    private void WriteBone(Body body)
    {
        var skeleton = body.Rig.Skeleton;
        var currentBonePose = skeleton.GetBoneGlobalPose(body.Bone);
        var rigid = body.RigidBody.Transform;
        if (!rigid.IsFinite())
        {
            return;
        }
        // AA2 revises the active rigid transform before removing the local BPS offset.
        // Its writeback reads the settled transform directly once Bullet puts the body to sleep.
        if (body.Definition.Revision && !body.RigidBody.Sleeping)
        {
            var basis = body.RigidRest.Basis;
            var angles = (basis.Inverse() * rigid.Basis).GetEuler(EulerOrder.Zyx);
            var revisedAngles = Clamp(angles, body.Definition.RevisionLower, body.Definition.RevisionUpper);
            rigid.Basis = basis * Basis.FromEuler(revisedAngles, EulerOrder.Zyx);
            if (body.Definition.CopyTranslation && body.ParentBone >= 0)
            {
                var parentBonePose = skeleton.GetBoneGlobalPose(body.ParentBone);
                var parentLocalDisplacement = parentBonePose.AffineInverse() * rigid.Origin - body.ParentRestOrigin;
                rigid.Origin = parentBonePose * (body.ParentRestOrigin + Clamp(parentLocalDisplacement, body.Definition.PositionLower, body.Definition.PositionUpper));
            }
        }
        var pose = rigid * body.Definition.Local.AffineInverse();
        var scaleBasis = body.BoneRest.Basis;
        if (UseRigScaleForWriteback)
        {
            // Keep the slider's parent scale while physics supplies the bone's rotation.
            scaleBasis = skeleton.GetBoneRest(body.Bone).Basis;
            if (body.ParentBone >= 0)
                scaleBasis = skeleton.GetBoneGlobalPose(body.ParentBone).Basis * scaleBasis;
        }
        var boneScale = AxisLengths(scaleBasis);
        pose.Basis *= Basis.FromScale(boneScale);
        if (!body.Definition.CopyTranslation)
        {
            pose.Origin = currentBonePose.Origin;
        }

        skeleton.SetBoneGlobalPose(body.Bone, pose);
    }

    private static Vector3 Clamp(Vector3 components, Vector3 lower, Vector3 upper)
    {
        for (int axisIndex = 0; axisIndex < AxisCount; axisIndex++)
        {
            if (lower[axisIndex] <= upper[axisIndex])
            {
                components[axisIndex] = Mathf.Clamp(components[axisIndex], lower[axisIndex], upper[axisIndex]);
            }
        }

        return components;
    }

    private static Vector3 AxisLengths(Basis basis)
    {
        float xAxisLength = basis.X.Length();
        float yAxisLength = basis.Y.Length();
        float zAxisLength = basis.Z.Length();

        return new(xAxisLength, yAxisLength, zAxisLength);
    }
}
