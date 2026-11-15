using Godot;
using Flag = Godot.PhysicsServer3D.G6DofJointAxisFlag;
using Param = Godot.PhysicsServer3D.G6DofJointAxisParam;

internal partial class CharacterPhysics : Node3D
{
    private const float MinimumBodySize = 0.01f;
    private const float MaximumBodySize = 30;
    private const float MinimumBodyMass = 0.01f;
    private const float MaximumBodyMass = 1000;
    private const float StandardGravity = 9.8f;
    private const float MaximumDamping = 0.999999f;
    private const int AxisCount = 3;
    private const int NoBone = -1;
    private const int SupportedJointType = 0;
    private const float InertiaScale = 0.4f;
    private const float MinimumInertia = 0.001f;

    // Firmer accessory motion; only hair/clothing carriers opt in.
    private const float MotionStiffnessScale = 1.10f;
    private const float MotionDampingScale = 1.15f;
    private sealed record Body(
        CharacterRig Rig,
        int Bone,
        BpsBody Data,
        RigidBody3D Node,
        Transform3D BoneRest,
        Transform3D RigidRest,
        int ParentBone,
        Vector3 ParentRestOrigin,
        float Inertia);
    private sealed record Joint(
        Rid Rid,
        Body A,
        Body B,
        BpsJoint Data,
        Transform3D FrameA,
        Transform3D FrameB,
        Vector3 AngularRest);
    private readonly List<(CharacterRig Rig, BpsModel Model, bool FloorGravity, bool TuneMotion)> _carriers = [];
    private readonly List<Body> _bodies = [];
    private readonly List<Joint> _joints = [];
    private Body[] _writeback = [];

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
            RemoveChild(body.Node);
            body.Node.QueueFree();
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
        foreach (var (rig, model, floorGravity, tuneMotion) in _carriers)
        {
            var bodies = new Body?[model.Bodies.Length];
            for (int i = 0; i < bodies.Length; i++)
            {
                int index = FindBodyBone(rig, model, i);
                if (index >= 0)
                {
                    var data = model.Bodies[i];
                    var bodyData = floorGravity ? data with
                    {
                        LocalGravity = false
                    } : data;
                    float dampingScale = tuneMotion ? MotionDampingScale : 1;
                    bodies[i] = CreateBody(
                        rig,
                        index,
                        bodyData,
                        dampingScale);
                }
            }
            foreach (var joint in model.Joints)
            {
                if (joint.Type == SupportedJointType && bodies[joint.A] is { } a && bodies[joint.B] is { } b && !(a.Node.Freeze && b.Node.Freeze))
                {
                    global::CharacterPhysics.Body computedA = a;
                    global::CharacterPhysics.Body computedB = b;
                    global::BpsJoint computedData = tuneMotion ? joint with
                    {
                        LinearStiffness = joint.LinearStiffness * MotionStiffnessScale,
                        AngularStiffness = joint.AngularStiffness * MotionStiffnessScale,
                    } : joint;
                    CreateJoint(computedA, computedB, computedData);
                }
            }
        }
        // Bullet's BPS masks require permission from both bodies. Godot can collide on a one-way match.
        for (int i = 0; i < _bodies.Count; i++)
        {
            for (int j = i + 1; j < _bodies.Count; j++)
            {
                var a = _bodies[i].Node;
                var b = _bodies[j].Node;
                if (((a.CollisionLayer & b.CollisionMask) != 0) != ((b.CollisionLayer & a.CollisionMask) != 0))
                {
                    a.AddCollisionExceptionWith(b);
                    b.AddCollisionExceptionWith(a);
                }
            }
        }

        _writeback = _bodies.Where(
            body => body.Data.Writeback && !body.Node.Freeze)
            .OrderBy(
                body => body.Bone)
            .ToArray();
        SetMeta("dynamic_bodies", _writeback.Length);
        SetMeta("constraints", _joints.Count);
        bool computedEnable = _bodies.Count != 0;
        SetPhysicsProcess(computedEnable);
    }

    private static int FindBodyBone(CharacterRig rig, BpsModel model, int body)
    {
        int bone = rig.Find(model.Bodies[body].Name);
        if (bone >= 0 || model.Bodies[body].Mass > 0)
        {
            return bone;
        }

        // Modded BPS anchors can retain an old name after the model's parent bone is renamed.
        int parent = NoBone;
        foreach (var joint in model.Joints)
        {
            if (joint.Type != SupportedJointType || joint.A != body)
            {
                continue;
            }

            int child = rig.Find(model.Bodies[joint.B].Name);
            if (child < 0)
            {
                continue;
            }

            int candidate = rig.Skeleton.GetBoneParent(child);
            if (candidate < 0 || (parent >= 0 && parent != candidate))
            {
                return NoBone;
            }

            parent = candidate;
        }

        return parent;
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

    public override void _PhysicsProcess(double delta)
    {
        foreach (var body in _bodies)
        {
            if (body.Node.Freeze)
            {
                var bone = body.Rig.Skeleton.GetBoneGlobalPose(body.Bone);
                var target = (bone * body.Data.Local).Orthonormalized();
                if (!body.Node.Transform.IsEqualApprox(target))
                {
                    body.Node.Transform = target;
                }
            }
            else if (body.Data.LocalGravity && !body.Node.Sleeping)
            {
                var bone = body.Rig.Skeleton.GetBoneGlobalPose(body.Bone);
                global::Godot.RigidBody3D receiverNode = body.Node;
                global::Godot.Vector3 computedForce = (GlobalBasis * bone.Basis.Y).Normalized() * (body.Data.Gravity * body.Node.Mass);
                receiverNode.ApplyCentralForce(computedForce);
            }
        }
        foreach (var joint in _joints)
        {
            global::CharacterPhysics.Joint computedJoint = joint;
            float computedDelta = (float)delta;
            ApplySpring(computedJoint, computedDelta);
        }

        foreach (var body in _writeback)
        {
            WriteBone(body);
        }
    }

    private Body? CreateBody(
        CharacterRig rig,
        int bone,
        BpsBody data,
        float dampingScale)
    {
        var pose = rig.Skeleton.GetBoneGlobalPose(bone);
        if (!pose.IsFinite() || Mathf.IsZeroApprox(pose.Basis.Determinant()))
        {
            return null;
        }

        var scale = data.ScaleShape ? AxisLengths(pose.Basis) : Vector3.One;
        float transverseScale = Mathf.Max(scale.X, scale.Z);
        float radiusScale = data.Shape == BpsShape.Sphere ? Mathf.Max(scale.Y, transverseScale) : transverseScale;
        float computedValue = data.Radius * radiusScale;
        float radius = Mathf.Clamp(computedValue, MinimumBodySize, MaximumBodySize);
        var scaledSize = data.Size.Abs() * scale;
        var minimumSize = Vector3.One * MinimumBodySize;
        var maximumSize = Vector3.One * MaximumBodySize;
        var size = scaledSize.Clamp(minimumSize, maximumSize);
        Shape3D? shape = CreateShape(data.Shape, radius, size);
        if (shape is null)
        {
            return null;
        }

        var initial = (pose * data.Local).Orthonormalized();
        var node = new RigidBody3D
        {
            Name = $"BpsBody{_bodies.Count}",
            Transform = initial,
            Freeze = data.Mass <= 0,
            FreezeMode = RigidBody3D.FreezeModeEnum.Kinematic,
            Mass = Mathf.Clamp(data.Mass, MinimumBodyMass, MaximumBodyMass),
            GravityScale = data.LocalGravity ? 0 : -data.Gravity / StandardGravity,
            LinearDampMode = RigidBody3D.DampMode.Replace,
            AngularDampMode = RigidBody3D.DampMode.Replace,
            LinearDamp = DampingRate(data.LinearDamping) * dampingScale,
            AngularDamp = DampingRate(data.AngularDamping) * dampingScale,
            CollisionLayer = data.Group,
            CollisionMask = data.CollidesWith,
            AxisLockLinearX = data.LinearFactor.X == 0,
            AxisLockLinearY = data.LinearFactor.Y == 0,
            AxisLockLinearZ = data.LinearFactor.Z == 0,
            AxisLockAngularX = data.AngularFactor.X == 0,
            AxisLockAngularY = data.AngularFactor.Y == 0,
            AxisLockAngularZ = data.AngularFactor.Z == 0,
            PhysicsMaterialOverride = new PhysicsMaterial
            {
                Friction = Mathf.Clamp(data.Friction, 0, 1),
                // Bullet multiplies restitution: a fixed body with 1 leaves the
                // accessory's bounce unchanged. Godot adds it instead, where
                // the neutral value is 0. Copying 1 made every contact elastic.
                Bounce = data.Mass <= 0 && data.Restitution == 1
                    ? 0 : Mathf.Clamp(data.Restitution, 0, 1),
            },
        };
        var collisionShape = new CollisionShape3D
        {
            Shape = shape
        };
        node.AddChild(collisionShape);
        AddChild(node);
        float width;
        if (data.Shape == BpsShape.Box)
        {
            width = size.Length();
        }
        else
        {
            float halfHeight = size.Y * 0.5f;
            width = Mathf.Max(radius, halfHeight);
        }
        int parent = rig.Skeleton.GetBoneParent(bone);
        var parentOrigin = parent >= 0 && data.Revision && data.CopyTranslation
            ? rig.Skeleton.GetBoneGlobalPose(parent).AffineInverse() * initial.Origin : Vector3.Zero;
        global::CharacterRig computedRig = rig;
        int computedBone = bone;
        global::BpsBody computedData2 = data;
        global::Godot.RigidBody3D computedNode = node;
        global::Godot.Transform3D computedBoneRest = pose;
        global::Godot.Transform3D computedRigidRest = initial;
        int computedParentBone = parent;
        global::Godot.Vector3 computedParentRestOrigin = parentOrigin;
        float computedB3 = node.Mass * width * width * InertiaScale;
        float computedInertia = Mathf.Max(MinimumInertia, computedB3);
        var result = new Body(
            computedRig,
            computedBone,
            computedData2,
            computedNode,
            computedBoneRest,
            computedRigidRest,
            computedParentBone,
            computedParentRestOrigin,
            computedInertia);
        _bodies.Add(result);

        return result;
    }

    private static Shape3D? CreateShape(BpsShape shape, float radius, Vector3 size)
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
                    Height = size.Y + 2 * radius
                };
            case BpsShape.Box:
                return new BoxShape3D
                {
                    Size = size * 2
                };
            default:
                return null;
        }
    }

    private void CreateJoint(Body a, Body b, BpsJoint data)
    {
        var frameA = a.RigidRest.AffineInverse() * b.RigidRest * data.Local;
        if (data.ParentBasis is { } basis)
        {
            frameA.Basis = basis;
        }

        var rid = PhysicsServer3D.JointCreate();
        global::Godot.Rid computedJoint2 = rid;
        global::Godot.Rid computedBodyA = a.Node.GetRid();
        global::Godot.Transform3D computedLocalRefA = frameA;
        global::Godot.Rid computedBodyB = b.Node.GetRid();
        PhysicsServer3D.JointMakeGeneric6Dof(
            computedJoint2,
            computedBodyA,
            computedLocalRefA,
            computedBodyB,
            data.Local);
        PhysicsServer3D.JointDisableCollisionsBetweenBodies(rid, true);
        for (int i = 0; i < AxisCount; i++)
        {
            var axis = (Vector3.Axis)i;
            PhysicsServer3D.Generic6DofJointSetParam(
                rid,
                axis,
                Param.LinearLowerLimit,
                data.LinearLower[i]);
            PhysicsServer3D.Generic6DofJointSetParam(
                rid,
                axis,
                Param.LinearUpperLimit,
                data.LinearUpper[i]);
            global::Godot.Rid computedJoint3 = rid;
            global::Godot.Vector3.Axis computedAxis = axis;
            bool computedEnable2 = data.LinearLower[i] <= data.LinearUpper[i];
            PhysicsServer3D.Generic6DofJointSetFlag(
                computedJoint3,
                computedAxis,
                Flag.EnableLinearLimit,
                computedEnable2);
            PhysicsServer3D.Generic6DofJointSetParam(
                rid,
                axis,
                Param.AngularLowerLimit,
                data.AngularLower[i]);
            PhysicsServer3D.Generic6DofJointSetParam(
                rid,
                axis,
                Param.AngularUpperLimit,
                data.AngularUpper[i]);
            global::Godot.Rid computedJoint4 = rid;
            global::Godot.Vector3.Axis computedAxis2 = axis;
            bool computedEnable3 = data.AngularLower[i] <= data.AngularUpper[i];
            PhysicsServer3D.Generic6DofJointSetFlag(
                computedJoint4,
                computedAxis2,
                Flag.EnableAngularLimit,
                computedEnable3);
        }
        var initialA = a.RigidRest * frameA;
        var initialB = b.RigidRest * data.Local;
        var rest = (initialA.Basis.Inverse() * initialB.Basis).GetEuler(EulerOrder.Zyx);
        var joint = new Joint(
            rid,
            a,
            b,
            data,
            frameA,
            data.Local,
            rest);
        _joints.Add(joint);
    }

    private static void ApplySpring(Joint joint, float delta)
    {
        var a = joint.A.Node;
        var b = joint.B.Node;
        if ((a.Freeze || a.Sleeping) && (b.Freeze || b.Sleeping))
        {
            return;
        }
        // RigidBody velocities and applied forces are world-space. Conversation
        // interruptions rotate/offset each model, so local frames cannot be mixed
        // with those velocities (or passed as world-space force offsets).
        var frameA = a.GlobalTransform * joint.FrameA;
        var frameB = b.GlobalTransform * joint.FrameB;
        var inverse = frameA.Basis.Inverse();
        var offsetA = frameA.Origin - a.GlobalPosition;
        var offsetB = frameB.Origin - b.GlobalPosition;
        var separation = inverse * (frameB.Origin - frameA.Origin);
        var velocityA = a.LinearVelocity + a.AngularVelocity.Cross(offsetA);
        var velocityB = b.LinearVelocity + b.AngularVelocity.Cross(offsetB);
        var velocity = inverse * (velocityB - velocityA);
        var rotation = (inverse * frameB.Basis).GetEuler(EulerOrder.Zyx) - joint.AngularRest;
        var angularVelocity = inverse * (b.AngularVelocity - a.AngularVelocity);
        float mass = Reduced(
            a.Freeze,
            a.Mass,
            b.Freeze,
            b.Mass);
        float inertia = Reduced(
            a.Freeze,
            joint.A.Inertia,
            b.Freeze,
            joint.B.Inertia);
        var data = joint.Data;
        var force = frameA.Basis * Response(
            separation,
            velocity,
            data.LinearLower,
            data.LinearUpper,
            data.LinearStiffness,
            data.LinearDamping,
            mass,
            delta);
        var torque = frameA.Basis * Response(
            rotation,
            angularVelocity,
            data.AngularLower,
            data.AngularUpper,
            data.AngularStiffness,
            data.AngularDamping,
            inertia,
            delta);
        if (!a.Freeze)
        {
            if (!force.IsZeroApprox())
            {
                global::Godot.RigidBody3D receiverA = a;
                global::Godot.Vector3 computedForce2 = -force;
                receiverA.ApplyForce(computedForce2, offsetA);
            }

            if (!torque.IsZeroApprox())
            {
                global::Godot.RigidBody3D receiverA2 = a;
                global::Godot.Vector3 computedTorque = -torque;
                receiverA2.ApplyTorque(computedTorque);
            }
        }
        if (!b.Freeze)
        {
            if (!force.IsZeroApprox())
            {
                b.ApplyForce(force, offsetB);
            }

            if (!torque.IsZeroApprox())
            {
                b.ApplyTorque(torque);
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

    // BPS damping stores the fraction of velocity lost over one second in Bullet.
    private static float DampingRate(float damping)
    {
        float retainedVelocity = 1 - Mathf.Clamp(damping, 0, MaximumDamping);

        return -Mathf.Log(retainedVelocity);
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
        for (int i = 0; i < AxisCount; i++)
        {
            if (lower[i] == upper[i] || stiffness[i] <= 0)
            {
                continue;
            }
            // Apply the BPS spring separately from the engine's hard joint limits.
            float computedA2 = stiffness[i];
            const float springMassScale = 0.20f;
            float computedB2 = mass * springMassScale / (step * step);
            float rate = Mathf.Min(computedA2, computedB2);
            float nonnegativeDamping = Mathf.Max(damping[i], 0);
            float cappedDamping = Mathf.Min(nonnegativeDamping, 1);
            float doubledDamping = cappedDamping * 2;
            float rateMass = rate * mass;
            float dampingFrequency = Mathf.Sqrt(rateMass);
            float drag = doubledDamping * dampingFrequency;
            response[i] = -rate * displacement[i] - drag * speed[i];
        }

        return response;
    }

    private static void WriteBone(Body body)
    {
        var skeleton = body.Rig.Skeleton;
        var current = skeleton.GetBoneGlobalPose(body.Bone);
        var rigid = body.Node.Transform;
        if (!rigid.IsFinite())
        {
            return;
        }
        // AA2 revises the active rigid transform before removing the local BPS offset.
        // Its writeback reads the settled transform directly once Bullet puts the body to sleep.
        if (body.Data.Revision && !body.Node.Sleeping)
        {
            var basis = body.RigidRest.Basis;
            var angles = (basis.Inverse() * rigid.Basis).GetEuler(EulerOrder.Zyx);
            var revisedAngles = Clamp(angles, body.Data.RevisionLower, body.Data.RevisionUpper);
            rigid.Basis = basis * Basis.FromEuler(revisedAngles, EulerOrder.Zyx);
            if (body.Data.CopyTranslation && body.ParentBone >= 0)
            {
                var parent = skeleton.GetBoneGlobalPose(body.ParentBone);
                var offset = parent.AffineInverse() * rigid.Origin - body.ParentRestOrigin;
                rigid.Origin = parent * (body.ParentRestOrigin + Clamp(offset, body.Data.PositionLower, body.Data.PositionUpper));
            }
        }
        var pose = rigid * body.Data.Local.AffineInverse();
        var boneScale = AxisLengths(body.BoneRest.Basis);
        pose.Basis *= Basis.FromScale(boneScale);
        if (!body.Data.CopyTranslation)
        {
            pose.Origin = current.Origin;
        }

        skeleton.SetBoneGlobalPose(body.Bone, pose);
    }

    private static Vector3 Clamp(Vector3 value, Vector3 lower, Vector3 upper)
    {
        for (int i = 0; i < AxisCount; i++)
        {
            if (lower[i] <= upper[i])
            {
                value[i] = Mathf.Clamp(value[i], lower[i], upper[i]);
            }
        }

        return value;
    }

    private static Vector3 AxisLengths(Basis basis)
    {
        float computedX = basis.X.Length();
        float computedY = basis.Y.Length();
        float computedZ = basis.Z.Length();

        return new(computedX, computedY, computedZ);
    }
}
