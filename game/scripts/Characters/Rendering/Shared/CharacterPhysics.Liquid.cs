using AAReborn.Formats.Original.Models;
using Godot;
using static AAReborn.Characters.Rendering.Shared.NativeCharacter;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterPhysics
{
    private const ushort LiquidProjectileGroup = 1 << 14;
    private ColliderBinding[] _colliderBindings = [];
    private LiquidBody[] _colliders = [];
    private BpsModel? _collisionAsset;
    private int _streams;
    private ulong _targetVersion = ulong.MaxValue;
    private Target[] _targets = [];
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

            for (var i = 0; i < _targets.Length; i++)
            {
                ref readonly Target target = ref _targets[i];
                _colliderBindings[i] = new ColliderBinding(target.Bone, target.Definition.Local, target.Definition.ScaleShape ? 1 : 0, target.Definition.MotionState == BpsMotionState.Kinematic ? 1 : 0);
            }

            _targetVersion = version;
        }

        for (var i = 0; i < _targets.Length; i++)
            _colliders[i] = LiquidBody.FromDefinition(_targets[i].Definition);

        SubmitTargets(Operation.Targets, 0);
    }

    private unsafe void SubmitTargets(Operation operation, float seconds)
    {
        fixed (LiquidBody* bodies = _colliders)
        {
            fixed (ColliderBinding* bindings = _colliderBindings)
            {
                var frame = new Frame((nint)bodies, _colliders.Length, seconds, (nint)bindings, TargetSkeleton.Handle, TargetSkeleton.GlobalTransform);
                Submit(operation, ref frame);
            }
        }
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
        {
            fixed (CharacterLiquidEffect.Binding* joints = bindings)
            {
                var request = new StreamFrame(id, (nint)output, particles.Length, (nint)joints, TargetSkeleton.Handle, TargetSkeleton.GlobalTransform, frame);
                Submit(Operation.Sync, ref request);
            }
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
    private readonly record struct ColliderBinding(int Bone, Transform3D Local, int ScaleShape, int Kinematic);
    private readonly record struct Frame(nint Targets, int Count, float Seconds, nint Bindings, ulong Skeleton, Transform3D World);
    private readonly record struct LaunchInput(nint Bodies, nint Links, nint Particles, int Count, int LinkCount, ulong Id);
    internal readonly record struct EffectFrame(ulong Rig, Transform3D Target, Transform3D Effect);
    private readonly record struct StreamFrame(ulong Id, nint Particles, int Count, nint Bindings, ulong Skeleton, Transform3D World, EffectFrame Frame);

    internal readonly record struct BodySource(Transform3D Pose, Transform3D Local, int ScaleShape, int Kinematic);
    internal readonly record struct JointSource(Transform3D Local, Basis Parent, int OverrideParent);
    internal readonly record struct Pose(Vector3 Origin, Quaternion Rotation);

    internal record struct Particle(Pose Transform, Vector3 Velocity, float Gravity, int Attached, int Contact, Vector3 ContactPoint);

    internal record struct LiquidBody(Pose Rest, Vector3 Size, float Radius, float Mass, float Friction, float Bounce, float Drag, float SpinDrag, Vector3 AngularFactor, Vector3 LinearFactor, BpsShape Shape, ushort Group, ushort Mask)
    {
        internal static LiquidBody FromDefinition(BpsBody body) => new(default, body.Size, body.Radius, body.Mass, body.Friction, body.Restitution, body.LinearDamping, body.AngularDamping, body.AngularFactor, body.LinearFactor, body.Shape, body.Group, body.CollidesWith);

        internal static unsafe LiquidBody Create(BpsBody body, Transform3D pose, CharacterLiquidEffect.Binding* binding = null)
        {
            var source = new BodySource(pose, body.Local, body.ScaleShape ? 1 : 0, body.MotionState == BpsMotionState.Kinematic ? 1 : 0);
            LiquidBody result = FromDefinition(body);
            PrepareBody(ref result, source, binding);

            return result;
        }
    }

    internal readonly record struct Link(int First, int Second, Pose Parent, Pose Child, Vector3 LinearLower, Vector3 AngularLower, Vector3 LinearUpper, Vector3 AngularUpper, Vector3 LinearStiffness, Vector3 AngularStiffness, Vector3 LinearDamping, Vector3 AngularDamping)
    {
        internal static unsafe Link Create(BpsJoint joint, ReadOnlySpan<LiquidBody> bodies, int first, int second)
        {
            fixed (LiquidBody* source = bodies)
            {
                return Build(joint, new Endpoints(first, second), source, null);
            }
        }

        internal static unsafe Link Hair(BpsJoint joint, ReadOnlySpan<Transform3D> anchors, int first, int second)
        {
            Transform3D* pair = stackalloc Transform3D[2]
            {
                anchors[joint.BodyAIndex], anchors[joint.BodyBIndex]
            };

            return Build(joint, new Endpoints(first, second), null, pair);
        }

        private static unsafe Link Build(BpsJoint joint, Endpoints pair, LiquidBody* bodies, Transform3D* anchors)
        {
            var source = new JointSource(joint.Local, joint.ParentBasis.GetValueOrDefault(), joint.ParentBasis.HasValue ? 1 : 0);
            var link = new Link(pair.First, pair.Second, default, default, joint.LinearLower, joint.AngularLower, joint.LinearUpper, joint.AngularUpper, joint.LinearStiffness, joint.AngularStiffness, joint.LinearDamping, joint.AngularDamping);
            PrepareLink(ref link, source, bodies, anchors);

            return link;
        }

        private readonly record struct Endpoints(int First, int Second);
    }
}