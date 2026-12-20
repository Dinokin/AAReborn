using AAReborn.Formats.Original.Models;
using Godot;
using static AAReborn.Characters.Rendering.Shared.NativeCharacter;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterPhysics
{
    private const ushort LiquidProjectileGroup = 1 << 14;
    private LiquidBody[] _colliders = [];
    private BpsModel? _collisionAsset;
    private int _streams;
    private ulong _targetVersion = ulong.MaxValue;
    private Target[] _targets = [];
    private ColliderBinding[] _colliderBindings = [];
    internal CharacterSkeleton TargetSkeleton => Hair.Body;

    internal void SetLiquidTarget(BpsModel? asset)
    {
        if (!ReferenceEquals(_collisionAsset, asset))
            _targetVersion = ulong.MaxValue;

        _collisionAsset = asset;
    }

    internal string ContactBone(int index) => _targets[index].Definition.Name;

    private void FitTargets()
    {
        ulong version = TargetSkeleton.GetVersion();

        if (version != _targetVersion)
        {
            var targets = new List<Target>();

            foreach (BpsBody definition in _collisionAsset?.Bodies ?? [])
            {
                if ((definition.CollidesWith & LiquidProjectileGroup) == 0)
                    continue;

                int bone = TargetSkeleton.FindBone(definition.Name);

                if (bone >= 0)
                    targets.Add(new Target(bone, definition));
            }

            _targets = targets.ToArray();
            _colliders = new LiquidBody[_targets.Length];
            _colliderBindings = new ColliderBinding[_targets.Length];

            for (int i = 0; i < _targets.Length; i++)
            {
                ref readonly Target target = ref _targets[i];
                _colliderBindings[i] = new ColliderBinding(target.Bone, target.Definition.Local);
            }

            _targetVersion = version;
        }

        for (int i = 0; i < _targets.Length; i++)
        {
            ref readonly Target target = ref _targets[i];
            _colliders[i] = LiquidBody.Create(target.Definition, TargetSkeleton.GetBoneGlobalPose(target.Bone));
        }

        SubmitTargets(Operation.Targets, 0);
    }

    private unsafe void SubmitTargets(Operation operation, float seconds)
    {
        fixed (LiquidBody* bodies = _colliders)
        fixed (ColliderBinding* bindings = _colliderBindings)
        {
            var frame = new Frame((nint)bodies, _colliders.Length, seconds, (nint)bindings, TargetSkeleton.Handle, TargetSkeleton.GlobalTransform);
            Submit(operation, ref frame);
        }
    }

    internal static Transform3D RigidTransform(Transform3D bone, Transform3D local)
    {
        var normalized = new Transform3D(new Basis(bone.Basis.X.Normalized(), bone.Basis.Y.Normalized(), bone.Basis.Z.Normalized()), bone.Origin);

        return (normalized * local).Orthonormalized();
    }

    internal unsafe ulong Launch(LiquidBody[] bodies, Link[] links, Particle[] particles)
    {
        if (_streams == 0)
            FitTargets();

        fixed (LiquidBody* body = bodies)
        {
            fixed (Link* joint = links)
            {
                fixed (Particle* particle = particles)
                {
                    var request = new LaunchInput((nint)body, (nint)joint, (nint)particle, bodies.Length, links.Length, 0);
                    Submit(Operation.Launch, ref request);
                    _streams++;
                    SetPhysicsProcess(true);

                    return request.Id;
                }
            }
        }
    }

    internal unsafe void Synchronize(ulong id, Particle[] particles, CharacterLiquidEffect.Binding[] bindings, in EffectFrame frame)
    {
        fixed (Particle* output = particles)
        fixed (CharacterLiquidEffect.Binding* joints = bindings)
        {
            var request = new StreamFrame(id, (nint)output, particles.Length, (nint)joints, TargetSkeleton.Handle, TargetSkeleton.GlobalTransform, frame);
            Submit(Operation.Sync, ref request);
        }
    }

    internal void RemoveLiquid(ulong id)
    {
        if (Secondary.Runtime is null)
            return;

        Submit(Operation.Remove, ref id);

        if (--_streams == 0)
            SetPhysicsProcess(false);
    }

    private void Submit<T>(Operation operation, ref T request) where T : unmanaged
    {
        Secondary.Runtime!.Bind(Part.Liquid, 0, (int)operation, ref request);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_streams == 0)
            return;

        if (_targetVersion != TargetSkeleton.GetVersion())
            FitTargets();

        SubmitTargets(Operation.Advance, (float)delta);
    }

    private enum Operation
    {
        Targets = 0,
        Launch = 1,
        Advance = 2,
        Sync = 3,
        Remove = 4
    }

    private readonly record struct Target(int Bone, BpsBody Definition);
    private readonly record struct ColliderBinding(int Bone, Transform3D Local);
    private readonly record struct Frame(nint Targets, int Count, float Seconds, nint Bindings, ulong Skeleton, Transform3D World);
    private readonly record struct LaunchInput(nint Bodies, nint Links, nint Particles, int Count, int LinkCount, ulong Id);
    internal readonly record struct EffectFrame(ulong Rig, Transform3D Target, Transform3D Effect);
    private readonly record struct StreamFrame(ulong Id, nint Particles, int Count, nint Bindings, ulong Skeleton, Transform3D World, EffectFrame Frame);

    internal readonly record struct Pose(Vector3 Origin, Quaternion Rotation)
    {
        internal Transform3D Transform => new(new Basis(Rotation), Origin);

        internal static Pose From(Transform3D transform) => new(transform.Origin, transform.Basis.GetRotationQuaternion());
    }

    internal record struct Particle(Pose Transform, Vector3 Velocity, float Gravity, int Attached, int Contact, Vector3 ContactPoint);

    internal record struct LiquidBody(Pose Rest, Vector3 Size, float Radius, float Mass, float Friction, float Bounce, float Drag, float SpinDrag, Vector3 AngularFactor, Vector3 LinearFactor, BpsShape Shape, ushort Group, ushort Mask)
    {
        internal static LiquidBody Create(BpsBody body, Transform3D pose)
        {
            const float minimumSize = 0.01f;
            const float maximumSize = 30;
            const float minimumMass = 0.01f;
            const float maximumMass = 1000;
            Vector3 scale = body.ScaleShape ? pose.Basis.AxisLengths() : Vector3.One;
            float transverse = Mathf.Max(scale.X, scale.Z);
            float radiusScale = body.Shape == BpsShape.Sphere ? Mathf.Max(scale.Y, transverse) : transverse;
            float radius = Mathf.Clamp(body.Radius * radiusScale, minimumSize, maximumSize);
            Vector3 size = (body.Size.Abs() * scale).Clamp(Vector3.One * minimumSize, Vector3.One * maximumSize);
            float mass = body.MotionState == BpsMotionState.Kinematic || body.Mass <= 0 ? 0 : Mathf.Clamp(body.Mass, minimumMass, maximumMass);
            float bounce = body.Mass <= 0 && body.Restitution == 1 ? 0 : Mathf.Clamp(body.Restitution, 0, 1);

            return new LiquidBody(Pose.From(RigidTransform(pose, body.Local)), size, radius, mass, Mathf.Clamp(body.Friction, 0, 1), bounce, Damping(body.LinearDamping), Damping(body.AngularDamping), body.AngularFactor, body.LinearFactor, body.Shape, body.Group, body.CollidesWith);
        }

        private static float Damping(float damping)
        {
            int ticks = Engine.PhysicsTicksPerSecond;

            return ticks * (1 - Mathf.Pow(1 - Mathf.Clamp(damping, 0, 1), 1f / ticks));
        }
    }

    internal readonly record struct Link(int First, int Second, Pose Parent, Pose Child, Vector3 LinearLower, Vector3 AngularLower, Vector3 LinearUpper, Vector3 AngularUpper, Vector3 LinearStiffness, Vector3 AngularStiffness, Vector3 LinearDamping, Vector3 AngularDamping)
    {
        internal static Link Create(BpsJoint joint, ReadOnlySpan<LiquidBody> bodies, int first, int second) => Create(joint, bodies[first].Rest.Transform.AffineInverse() * bodies[second].Rest.Transform, first, second);

        internal static Link Create(BpsJoint joint, Transform3D relative, int first, int second)
        {
            Transform3D parent = relative * joint.Local;

            if (joint.ParentBasis is { } basis)
                parent.Basis = basis;

            return new Link(first, second, Pose.From(parent), Pose.From(joint.Local), joint.LinearLower, joint.AngularLower, joint.LinearUpper, joint.AngularUpper, joint.LinearStiffness, joint.AngularStiffness, joint.LinearDamping, joint.AngularDamping);
        }
    }
}