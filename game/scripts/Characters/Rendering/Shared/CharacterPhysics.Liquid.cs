using AAReborn.Formats.Original.Models;
using Godot;
using static AAReborn.Characters.Rendering.Shared.NativeCharacter;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterPhysics
{
    private const ushort LiquidProjectileGroup = 1 << 14;
    private readonly List<CharacterLiquidEffect> _effects = [];
    private ColliderBinding[] _colliderBindings = [];
    private LiquidBody[] _colliders = [];
    private BpsModel? _collisionAsset;
    private StreamFrame[] _frames = [];

    private bool _liquidPaused;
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

    private void PrepareTargets()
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
    }

    private Frame TargetFrame(nint bodies, nint bindings, float seconds) => new(bodies, _colliders.Length, seconds, bindings, TargetSkeleton.Handle, _colliders.Length == 0 ? Transform3D.Identity : TargetSkeleton.GlobalTransform);

    private unsafe void SubmitTargets(Operation operation, float seconds)
    {
        if (operation == Operation.Targets)
            PrepareTargets();

        fixed (LiquidBody* bodies = _colliders)
        {
            fixed (ColliderBinding* bindings = _colliderBindings)
            {
                Frame frame = TargetFrame((nint)bodies, (nint)bindings, seconds);
                Submit(operation, ref frame);
            }
        }
    }

    internal unsafe ulong Launch(in CharacterLiquidEffect.LaunchBatch batch, in CharacterLiquidEffect.Emitter emitter, ReadOnlySpan<Link> links)
    {
        if (_streams == 0)
            PrepareTargets();

        fixed (LiquidBody* bodies = _colliders)
        {
            fixed (ColliderBinding* bindings = _colliderBindings)
            {
                fixed (Link* joint = links)
                {
                    Frame targets = _streams == 0 ? TargetFrame((nint)bodies, (nint)bindings, 0) : default;
                    var request = new LaunchInput(batch, emitter, (nint)joint, links.Length, _streams == 0 ? (nint)(&targets) : 0, 0);
                    Submit(Operation.Launch, ref request);
                    _streams++;
                    SetPhysicsProcess(true);

                    return request.Id;
                }
            }
        }
    }

    internal void RegisterLiquid(CharacterLiquidEffect effect)
    {
        _effects.Add(effect);

        if (_frames.Length < _effects.Count)
            _frames = new StreamFrame[_effects.Capacity];
    }

    internal unsafe void Synchronize(CharacterLiquidEffect first, double delta)
    {
        CharacterSkeleton skeleton = TargetSkeleton;
        _frames[0] = first.PrepareFrame(skeleton);
        var count = 1;

        foreach (CharacterLiquidEffect effect in _effects)
        {
            if (effect.CanSynchronize(delta))
                _frames[count++] = effect.PrepareFrame(skeleton);
        }

        fixed (StreamFrame* frames = _frames)
        {
            var batch = new StreamBatch((nint)frames, count, skeleton.Handle, skeleton.GlobalTransform, first.TargetWorld);
            Submit(Operation.Sync, ref batch);
        }

        GC.KeepAlive(_effects);
    }

    internal void RemoveLiquid(ulong id, CharacterLiquidEffect effect)
    {
        _effects.Remove(effect);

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

        float seconds = delta > 0 && !_liquidPaused ? (float)delta : 0;

        if (_targetVersion != TargetSkeleton.GetVersion())
            SubmitTargets(Operation.Targets, seconds);
        else if (seconds > 0)
            SubmitTargets(Operation.Advance, seconds);

        foreach (CharacterLiquidEffect effect in _effects)
            effect.Synchronized = false;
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
    private readonly record struct LaunchInput(CharacterLiquidEffect.LaunchBatch Batch, CharacterLiquidEffect.Emitter Settings, nint Links, int LinkCount, nint Targets, ulong Id);
    private readonly record struct StreamBatch(nint Frames, int Count, ulong Skeleton, Transform3D World, Transform3D TargetWorld);
    internal readonly record struct StreamFrame(ulong Id, nint Particles, int Count, nint Bindings, ulong Rig, Transform3D EffectWorld);

    internal readonly record struct Pose(Vector3 Origin, Quaternion Rotation);

    internal record struct Particle(Pose Transform, Vector3 Velocity, float Gravity, int Attached, int Contact, Vector3 ContactPoint);

    internal record struct LiquidBody(Pose Rest, Vector3 Size, float Radius, float Mass, float Friction, float Bounce, float Drag, float SpinDrag, Vector3 AngularFactor, Vector3 LinearFactor, BpsShape Shape, ushort Group, ushort Mask)
    {
        internal static LiquidBody FromDefinition(BpsBody body) => new(default, body.Size, body.Radius, body.Mass, body.Friction, body.Restitution, body.LinearDamping, body.AngularDamping, body.AngularFactor, body.LinearFactor, body.Shape, body.Group, body.CollidesWith);
    }

    internal readonly record struct Link(int First, int Second, Transform3D Local, Basis Parent, int OverrideParent, Vector3 LinearLower, Vector3 AngularLower, Vector3 LinearUpper, Vector3 AngularUpper, Vector3 LinearStiffness, Vector3 AngularStiffness, Vector3 LinearDamping, Vector3 AngularDamping)
    {
        internal static Link Create(BpsJoint joint, int first, int second) => new(first, second, joint.Local, joint.ParentBasis.GetValueOrDefault(), joint.ParentBasis.HasValue ? 1 : 0, joint.LinearLower, joint.AngularLower, joint.LinearUpper, joint.AngularUpper, joint.LinearStiffness, joint.AngularStiffness, joint.LinearDamping, joint.AngularDamping);
    }
}