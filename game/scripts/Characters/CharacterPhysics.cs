using Godot;
using Flag = Godot.PhysicsServer3D.G6DofJointAxisFlag;
using Param = Godot.PhysicsServer3D.G6DofJointAxisParam;

internal partial class CharacterPhysics : Node3D
{
    private sealed record Body(CharacterRig Rig, int Bone, BpsBody Data, RigidBody3D Node,
        Transform3D BoneRest, Transform3D RigidRest, int ParentBone, Vector3 ParentRestOrigin, float Inertia)
    {
        public Basis RevisionBasis { get; set; } = RigidRest.Basis;
        public Vector3 RevisionParentOrigin { get; set; } = ParentRestOrigin;
    }
    private sealed record Joint(Rid Rid, Body A, Body B, BpsJoint Data, Transform3D FrameA,
        Transform3D FrameB, Vector3 AngularRest);
    internal readonly record struct Motion(BpsBody Data, Transform3D Rest, Transform3D Transform,
        Vector3 LinearVelocity, Vector3 AngularVelocity, bool Sleeping);

    private readonly List<(CharacterRig Rig, BpsModel Model, bool FloorGravity)> _carriers = [];
    private readonly List<Body> _bodies = [];
    private readonly List<Joint> _joints = [];
    private Body[] _writeback = [];

    public void AddCarrier(CharacterRig rig, BpsModel? model, bool floorGravity = false)
    {
        if (model is not null)
            _carriers.Add((rig, model, floorGravity));
    }

    internal Dictionary<(StringName Rig, string Bone), Motion> CaptureMotion()
    {
        var snapshot = new Dictionary<(StringName, string), Motion>();
        foreach (var body in _bodies)
        {
            var node = body.Node;
            if (!node.Freeze)
                snapshot.TryAdd((body.Rig.Skeleton.Name, body.Data.Name),
                    new Motion(body.Data, body.RigidRest, node.Transform, node.LinearVelocity, node.AngularVelocity, node.Sleeping));
        }
        return snapshot;
    }

    internal void RestoreMotion(Dictionary<(StringName Rig, string Bone), Motion> snapshot)
    {
        foreach (var body in _bodies)
        {
            if (body.Node.Freeze || !snapshot.TryGetValue((body.Rig.Skeleton.Name, body.Data.Name), out var motion) ||
                body.Data != motion.Data || !body.RigidRest.IsEqualApprox(motion.Rest) || !motion.Transform.IsFinite())
                continue;
            body.Node.Transform = motion.Transform;
            body.Node.LinearVelocity = motion.LinearVelocity;
            body.Node.AngularVelocity = motion.AngularVelocity;
            body.Node.Sleeping = motion.Sleeping;
        }
    }

    internal void MoveWithPose(Action setPose)
    {
        var previous = _bodies.Select(Target).ToArray();
        setPose();
        for (int i = 0; i < _bodies.Count; i++)
        {
            var body = _bodies[i];
            var node = body.Node;
            var target = Target(body);
            if (!target.IsFinite() || !previous[i].IsFinite() || target.IsEqualApprox(previous[i]))
                continue;

            // Move each body to the same relative point on the newly posed rig.
            var change = target * previous[i].AffineInverse();
            bool sleeping = node.Sleeping;
            node.Transform = change * node.Transform;
            if (!node.Freeze)
            {
                node.LinearVelocity = change.Basis * node.LinearVelocity;
                node.AngularVelocity = change.Basis * node.AngularVelocity;
                node.Sleeping = sleeping;
            }
            body.RevisionBasis = target.Basis;
            if (body.ParentBone >= 0 && body.Data.Revision && body.Data.CopyTranslation)
                body.RevisionParentOrigin = body.Rig.Skeleton.GetBoneGlobalPose(body.ParentBone).AffineInverse() * target.Origin;
        }

        static Transform3D Target(Body body) =>
            (body.Rig.Skeleton.GetBoneGlobalPose(body.Bone) * body.Data.Local).Orthonormalized();
    }

    public override void _Ready()
    {
        foreach (var (rig, model, floorGravity) in _carriers)
        {
            var bodies = new Body?[model.Bodies.Length];
            for (int i = 0; i < bodies.Length; i++)
            {
                int index = rig.Find(model.Bodies[i].Name);
                if (index >= 0)
                {
                    var data = model.Bodies[i];
                    bodies[i] = CreateBody(rig, index, floorGravity ? data with { LocalGravity = false } : data);
                }
            }
            foreach (var joint in model.Joints)
                if (joint.Type == 0 && bodies[joint.A] is { } a && bodies[joint.B] is { } b && !(a.Node.Freeze && b.Node.Freeze))
                    CreateJoint(a, b, joint);
        }
        // Bullet's BPS masks require permission from both bodies. Godot can collide on a one-way match.
        for (int i = 0; i < _bodies.Count; i++)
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
        _writeback = _bodies.Where(body => body.Data.Writeback && !body.Node.Freeze)
            .OrderBy(body => body.Bone).ToArray();
        SetMeta("dynamic_bodies", _writeback.Length);
        SetMeta("constraints", _joints.Count);
        SetPhysicsProcess(_writeback.Length != 0);
    }

    public override void _ExitTree()
    {
        foreach (var joint in _joints)
            PhysicsServer3D.FreeRid(joint.Rid);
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
                    body.Node.Transform = target;
            }
            else if (body.Data.LocalGravity && !body.Node.Sleeping)
            {
                var bone = body.Rig.Skeleton.GetBoneGlobalPose(body.Bone);
                body.Node.ApplyCentralForce(bone.Basis.Y.Normalized() * (body.Data.Gravity * body.Node.Mass));
            }
        }
        foreach (var joint in _joints)
            ApplySpring(joint, (float)delta);
        foreach (var body in _writeback)
            WriteBone(body);
    }

    private Body? CreateBody(CharacterRig rig, int bone, BpsBody data)
    {
        var pose = rig.Skeleton.GetBoneGlobalRest(bone);
        if (!pose.IsFinite() || Mathf.IsZeroApprox(pose.Basis.Determinant()))
            return null;
        var scale = data.ScaleShape ? AxisLengths(pose.Basis) : Vector3.One;
        float radiusScale = data.Shape == 0 ? Mathf.Max(scale.Y, Mathf.Max(scale.X, scale.Z)) : Mathf.Max(scale.X, scale.Z);
        float radius = Mathf.Clamp(data.Radius * radiusScale, 0.01f, 30);
        var size = (data.Size.Abs() * scale).Clamp(Vector3.One * 0.01f, Vector3.One * 30);
        Shape3D? shape = data.Shape switch
        {
            0 => new SphereShape3D { Radius = radius },
            1 => new CapsuleShape3D { Radius = radius, Height = size.Y + 2 * radius },
            2 => new BoxShape3D { Size = size * 2 },
            _ => null,
        };
        if (shape is null)
            return null;
        var initial = (pose * data.Local).Orthonormalized();
        var node = new RigidBody3D
        {
            Name = $"BpsBody{_bodies.Count}",
            Transform = initial,
            Freeze = data.Mass <= 0,
            FreezeMode = RigidBody3D.FreezeModeEnum.Kinematic,
            Mass = Mathf.Clamp(data.Mass, 0.01f, 1000),
            GravityScale = data.LocalGravity ? 0 : -data.Gravity / 9.8f,
            LinearDampMode = RigidBody3D.DampMode.Replace,
            AngularDampMode = RigidBody3D.DampMode.Replace,
            LinearDamp = DampingRate(data.LinearDamping),
            AngularDamp = DampingRate(data.AngularDamping),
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
                Bounce = Mathf.Clamp(data.Restitution, 0, 1),
            },
        };
        node.AddChild(new CollisionShape3D { Shape = shape });
        AddChild(node);
        float width = data.Shape == 2 ? size.Length() : Mathf.Max(radius, size.Y * 0.5f);
        int parent = rig.Skeleton.GetBoneParent(bone);
        var parentOrigin = parent >= 0 && data.Revision && data.CopyTranslation
            ? rig.Skeleton.GetBoneGlobalRest(parent).AffineInverse() * initial.Origin : Vector3.Zero;
        var result = new Body(rig, bone, data, node, pose, initial, parent, parentOrigin,
            Mathf.Max(0.001f, node.Mass * width * width * 0.4f));
        _bodies.Add(result);
        return result;
    }

    private void CreateJoint(Body a, Body b, BpsJoint data)
    {
        var frameA = a.RigidRest.AffineInverse() * b.RigidRest * data.Local;
        if (data.ParentBasis is { } basis)
            frameA.Basis = basis;
        var rid = PhysicsServer3D.JointCreate();
        PhysicsServer3D.JointMakeGeneric6Dof(rid, a.Node.GetRid(), frameA, b.Node.GetRid(), data.Local);
        PhysicsServer3D.JointDisableCollisionsBetweenBodies(rid, true);
        for (int i = 0; i < 3; i++)
        {
            var axis = (Vector3.Axis)i;
            PhysicsServer3D.Generic6DofJointSetParam(rid, axis, Param.LinearLowerLimit, data.LinearLower[i]);
            PhysicsServer3D.Generic6DofJointSetParam(rid, axis, Param.LinearUpperLimit, data.LinearUpper[i]);
            PhysicsServer3D.Generic6DofJointSetFlag(rid, axis, Flag.EnableLinearLimit, data.LinearLower[i] <= data.LinearUpper[i]);
            PhysicsServer3D.Generic6DofJointSetParam(rid, axis, Param.AngularLowerLimit, data.AngularLower[i]);
            PhysicsServer3D.Generic6DofJointSetParam(rid, axis, Param.AngularUpperLimit, data.AngularUpper[i]);
            PhysicsServer3D.Generic6DofJointSetFlag(rid, axis, Flag.EnableAngularLimit, data.AngularLower[i] <= data.AngularUpper[i]);
        }
        var initialA = a.RigidRest * frameA;
        var initialB = b.RigidRest * data.Local;
        var rest = (initialA.Basis.Inverse() * initialB.Basis).GetEuler(EulerOrder.Zyx);
        _joints.Add(new Joint(rid, a, b, data, frameA, data.Local, rest));
    }

    private static void ApplySpring(Joint joint, float delta)
    {
        var a = joint.A.Node;
        var b = joint.B.Node;
        if ((a.Freeze || a.Sleeping) && (b.Freeze || b.Sleeping))
            return;
        var frameA = a.Transform * joint.FrameA;
        var frameB = b.Transform * joint.FrameB;
        var inverse = frameA.Basis.Inverse();
        var offsetA = frameA.Origin - a.Position;
        var offsetB = frameB.Origin - b.Position;
        var separation = inverse * (frameB.Origin - frameA.Origin);
        var velocityA = a.LinearVelocity + a.AngularVelocity.Cross(offsetA);
        var velocityB = b.LinearVelocity + b.AngularVelocity.Cross(offsetB);
        var velocity = inverse * (velocityB - velocityA);
        var rotation = (inverse * frameB.Basis).GetEuler(EulerOrder.Zyx) - joint.AngularRest;
        var angularVelocity = inverse * (b.AngularVelocity - a.AngularVelocity);
        float mass = Reduced(a.Freeze, a.Mass, b.Freeze, b.Mass);
        float inertia = Reduced(a.Freeze, joint.A.Inertia, b.Freeze, joint.B.Inertia);
        var data = joint.Data;
        var force = frameA.Basis * Response(separation, velocity, data.LinearLower, data.LinearUpper,
            data.LinearStiffness, data.LinearDamping, mass, delta);
        var torque = frameA.Basis * Response(rotation, angularVelocity, data.AngularLower, data.AngularUpper,
            data.AngularStiffness, data.AngularDamping, inertia, delta);
        if (!a.Freeze)
        {
            if (!force.IsZeroApprox())
                a.ApplyForce(-force, offsetA);
            if (!torque.IsZeroApprox())
                a.ApplyTorque(-torque);
        }
        if (!b.Freeze)
        {
            if (!force.IsZeroApprox())
                b.ApplyForce(force, offsetB);
            if (!torque.IsZeroApprox())
                b.ApplyTorque(torque);
        }
    }

    private static float Reduced(bool fixedA, float a, bool fixedB, float b) =>
        fixedA ? b : fixedB ? a : a * b / (a + b);

    // BPS damping stores the fraction of velocity lost over one second in Bullet.
    private static float DampingRate(float damping) => -Mathf.Log(1 - Mathf.Clamp(damping, 0, 0.999999f));

    private static Vector3 Response(Vector3 displacement, Vector3 speed, Vector3 lower, Vector3 upper,
        Vector3 stiffness, Vector3 damping, float mass, float step)
    {
        var response = Vector3.Zero;
        for (int i = 0; i < 3; i++)
        {
            if (lower[i] == upper[i] || stiffness[i] <= 0)
                continue;
            // Apply the BPS spring separately from the engine's hard joint limits.
            float rate = Mathf.Min(stiffness[i], mass * 0.20f / (step * step));
            float drag = Mathf.Min(Mathf.Max(damping[i], 0), 1) * 2 * Mathf.Sqrt(rate * mass);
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
            return;
        // AA2 revises the active rigid transform before removing the local BPS offset.
        // Its writeback reads the settled transform directly once Bullet puts the body to sleep.
        if (body.Data.Revision && !body.Node.Sleeping)
        {
            var basis = body.RevisionBasis;
            var angles = (basis.Inverse() * rigid.Basis).GetEuler(EulerOrder.Zyx);
            rigid.Basis = basis * Basis.FromEuler(Clamp(angles, body.Data.RevisionLower, body.Data.RevisionUpper), EulerOrder.Zyx);
            if (body.Data.CopyTranslation && body.ParentBone >= 0)
            {
                var parent = skeleton.GetBoneGlobalPose(body.ParentBone);
                var offset = parent.AffineInverse() * rigid.Origin - body.RevisionParentOrigin;
                rigid.Origin = parent * (body.RevisionParentOrigin + Clamp(offset, body.Data.PositionLower, body.Data.PositionUpper));
            }
        }
        var pose = rigid * body.Data.Local.AffineInverse();
        pose.Basis *= Basis.FromScale(AxisLengths(body.BoneRest.Basis));
        if (!body.Data.CopyTranslation)
            pose.Origin = current.Origin;
        skeleton.SetBoneGlobalPose(body.Bone, pose);
    }

    private static Vector3 Clamp(Vector3 value, Vector3 lower, Vector3 upper)
    {
        for (int i = 0; i < 3; i++)
            if (lower[i] <= upper[i])
                value[i] = Mathf.Clamp(value[i], lower[i], upper[i]);
        return value;
    }

    private static Vector3 AxisLengths(Basis basis) => new(basis.X.Length(), basis.Y.Length(), basis.Z.Length());
}
