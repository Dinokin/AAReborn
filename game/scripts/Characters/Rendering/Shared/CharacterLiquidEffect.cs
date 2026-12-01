using Godot;
using AAReborn.Formats.Original.Models;
using LiquidTailMode = AAReborn.Content.Original.OriginalEncounterCatalog.LiquidTailMode;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterLiquidEffect : Node3D
{
    private const double MissLifetime = 3;
    private const int MaximumContacts = 8;
    internal readonly record struct LaunchParameters(
        float MinimumSpeed,
        float MaximumSpeed,
        float YawSpread,
        float PitchSpread,
        LiquidTailMode Tail,
        bool AttractStart);
    internal sealed record BodyState(
        Transform3D Pose,
        Vector3 Velocity,
        float GravityScale,
        string? AttachedBone,
        Transform3D Attachment);
    internal sealed class State(XxModel mesh, BpsModel physics, bool condom)
    {
        internal readonly XxModel Mesh = mesh;
        internal readonly BpsModel Physics = physics;
        internal readonly bool Condom = condom;
        internal readonly Dictionary<string, BodyState> Bodies = [];
        internal readonly HashSet<string> HairContacts = [];
        internal bool Stored;
        internal bool Active = true;
    }

    private State _state = null!;
    private Node3D _target = null!;
    private CharacterLiquidState _owner = null!;
    private CharacterPhysics _physics = null!;
    private CharacterPhysics? _targetPhysics;
    private CharacterPhysics.LiquidBody[] _bodies = [];
    private readonly record struct TargetBone(Skeleton3D Skeleton, int Index);
    private readonly Dictionary<string, TargetBone> _targetBones = [];
    private Action? _hit;
    private Vector3 _velocity;
    private LaunchParameters _parameters;
    private double _age;
    private bool _restoring;

    internal static CharacterLiquidEffect Launch(
        XxModel mesh,
        BpsModel physics,
        Node3D targetModel,
        CharacterLiquidState liquidStateOwner,
        Transform3D transform,
        Vector3 velocity,
        LaunchParameters parameters,
        bool condom,
        Action hit)
    {
        var launchState = new State(mesh, physics, condom);
        var effect = Restore(launchState, targetModel);
        effect._owner = liquidStateOwner;
        effect._hit = hit;
        effect._velocity = velocity;
        effect._parameters = parameters;
        effect.Transform = transform;
        effect._restoring = false;

        return effect;
    }

    internal static CharacterLiquidEffect Restore(State savedState, Node3D targetModel)
    {
        var effect = new CharacterLiquidEffect
        {
            Name = "LiquidEffect",
            _state = savedState,
            _target = targetModel,
            _restoring = true,
            ProcessPhysicsPriority = -1,
        };
        var lighting = CharacterLighting.ForModel(targetModel)!.Binding;
        var rig = CharacterModel.BuildLiquid(effect, savedState.Mesh, lighting);
        effect._physics = new CharacterPhysics();
        effect._physics.AddCarrier(rig, savedState.Physics);
        effect.AddChild(effect._physics);

        return effect;
    }

    public override void _EnterTree()
    {
        _targetPhysics = _target.GetNodeOrNull<CharacterPhysics>("CharacterPhysics");
        _physics.UseUpperCollisionLayers = _targetPhysics?.UseUpperCollisionLayers == true;
    }

    public override void _Ready()
    {
        _bodies = _physics.LiquidBodies();
        _targetPhysics?.RegisterLiquidSource(_physics);
        BindTargetBones();
        for (int bodyIndex = 0; bodyIndex < _bodies.Length; bodyIndex++)
        {
            var body = _bodies[bodyIndex];
            var rigidBody = body.Node;
            rigidBody.ContactMonitor = true;
            rigidBody.MaxContactsReported = MaximumContacts;
            rigidBody.ContinuousCd = true;
            rigidBody.BodyEntered += collider => Hit(body, collider);
            if (_restoring && _state.Bodies.TryGetValue(body.Bone, out var saved))
            {
                rigidBody.GlobalTransform = _target.GlobalTransform * saved.Pose;
                rigidBody.LinearVelocity = saved.Velocity;
                rigidBody.GravityScale = saved.GravityScale;
                if (saved.AttachedBone is not null)
                {
                    FixBody(rigidBody);
                }
            }
            else
            {
                float tailFactor = TailFactor(bodyIndex);
                float speed = Mathf.Lerp(_parameters.MinimumSpeed, _parameters.MaximumSpeed, Random.Shared.NextSingle());
                float yaw = Mathf.DegToRad((Random.Shared.NextSingle() * 2 - 1) * _parameters.YawSpread);
                float pitch = Mathf.DegToRad((Random.Shared.NextSingle() * 2 - 1) * _parameters.PitchSpread);
                var direction = _velocity.Rotated(GlobalBasis.Y, yaw).Rotated(GlobalBasis.X, pitch);
                rigidBody.LinearVelocity = direction * speed * tailFactor;
                rigidBody.GravityScale *= tailFactor;
                if (_parameters.AttractStart)
                {
                    rigidBody.GlobalPosition = GlobalPosition;
                }
            }
        }
    }

    public override void _ExitTree()
    {
        _targetPhysics?.UnregisterLiquidSource(_physics);
    }

    internal void BindTargetBones()
    {
        _targetBones.Clear();
        foreach (var skeleton in _target.FindChildren("*", "Skeleton3D", owned: false).Cast<Skeleton3D>())
        {
            if (IsAncestorOf(skeleton))
                continue;

            for (int bone = 0, boneCount = skeleton.GetBoneCount(); bone < boneCount; bone++)
            {
                string name = skeleton.GetBoneName(bone);
                _targetBones.TryAdd(name, new(skeleton, bone));
            }
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        _age += delta;
        if (!_state.Active || !_state.Stored && _age >= MissLifetime)
        {
            QueueFree();

            return;
        }
        if (_bodies.Length == 0)
            return;

        var targetInverse = _target.GlobalTransform.AffineInverse();
        foreach (var body in _bodies)
        {
            var previousBodyState = _state.Bodies.GetValueOrDefault(body.Bone);
            if (previousBodyState?.AttachedBone is { } bone && _targetBones.TryGetValue(bone, out var targetBone))
            {
                var pose = targetBone.Skeleton.GlobalTransform * targetBone.Skeleton.GetBoneGlobalPose(targetBone.Index);
                body.Node.GlobalTransform = pose * previousBodyState.Attachment;
            }
            var local = targetInverse * body.Node.GlobalTransform;
            var attachment = previousBodyState?.Attachment ?? Transform3D.Identity;
            _state.Bodies[body.Bone] = new BodyState(
                local,
                body.Node.LinearVelocity,
                body.Node.GravityScale,
                previousBodyState?.AttachedBone,
                attachment);
        }
    }

    private void Hit(CharacterPhysics.LiquidBody body, Node collider)
    {
        if (collider is not RigidBody3D targetBody || collider.GetParent() is not CharacterPhysics targetPhysics || targetPhysics != _targetPhysics ||
            _state.Bodies.GetValueOrDefault(body.Bone)?.AttachedBone is not null || _state.HairContacts.Contains(body.Bone))
            return;

        string? bone = targetPhysics.LiquidAttachmentBone(targetBody);
        if (bone is null)
        {
            // The native contact callback consumes the particle's attachment attempt on hair contact.
            _state.HairContacts.Add(body.Bone);

            return;
        }
        if (!_targetBones.TryGetValue(bone, out var targetBone))
            return;

        var pose = targetBone.Skeleton.GlobalTransform * targetBone.Skeleton.GetBoneGlobalPose(targetBone.Index);
        var attachment = pose.AffineInverse() * body.Node.GlobalTransform;
        var local = _target.GlobalTransform.AffineInverse() * body.Node.GlobalTransform;
        _state.Bodies[body.Bone] = new BodyState(
            local,
            Vector3.Zero,
            body.Node.GravityScale,
            bone,
            attachment);
        bool firstHit = !_state.Stored;
        if (firstHit)
        {
            RecordRegionHit(body.Node, targetBody, bone);
        }
        FixBody(body.Node);
        if (firstHit)
        {
            _state.Stored = true;
            _owner.Add(_state);
            _hit?.Invoke();
        }
    }

    private void RecordRegionHit(RigidBody3D body, RigidBody3D targetBody, string bone)
    {
        var directBodyState = PhysicsServer3D.BodyGetDirectState(body.GetRid());
        ulong targetInstanceId = targetBody.GetInstanceId();
        for (int contactIndex = 0, contactCount = directBodyState.GetContactCount(); contactIndex < contactCount; contactIndex++)
        {
            if (directBodyState.GetContactColliderId(contactIndex) != targetInstanceId)
            {
                continue;
            }

            var worldPoint = directBodyState.GetContactColliderPosition(contactIndex);
            var localPoint = targetBody.GlobalTransform.AffineInverse() * worldPoint;
            var region = _owner.ClassifyHit(bone, localPoint);
            _owner.RecordHit(region);

            return;
        }
    }

    private static void FixBody(RigidBody3D body)
    {
        body.CustomIntegrator = true;
        body.LinearVelocity = Vector3.Zero;
        body.AngularVelocity = Vector3.Zero;
        body.CollisionLayer = 0;
        body.CollisionMask = 0;
        body.AxisLockLinearX = true;
        body.AxisLockLinearY = true;
        body.AxisLockLinearZ = true;
        body.AxisLockAngularX = true;
        body.AxisLockAngularY = true;
        body.AxisLockAngularZ = true;
    }

    private float TailFactor(int bodyIndex)
    {
        const float slowFactor = 0.1f;

        return _parameters.Tail switch
        {
            LiquidTailMode.Uniform => 1,
            LiquidTailMode.Slow => bodyIndex == _bodies.Length - 1 ? 1 : slowFactor,
            LiquidTailMode.Graduated => (bodyIndex + 1f) / _bodies.Length,
            _ => throw new InvalidDataException("Unknown original liquid tail mode."),
        };
    }
}
