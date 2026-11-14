using Godot;

internal partial class CharacterLiquidEffect : Node3D
{
    private const double MissLifetime = 3;
    private const int MaximumContacts = 8;
    internal enum TailMode
    {
        Uniform = 0,
        Slow = 1,
        Graduated = 2,
    }
    internal readonly record struct LaunchParameters(
        float MinimumSpeed,
        float MaximumSpeed,
        float YawSpread,
        float PitchSpread,
        TailMode Tail,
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
        internal bool Stored;
        internal bool Active = true;
    }

    private State _state = null!;
    private Node3D _target = null!;
    private CharacterLiquidState _owner = null!;
    private CharacterPhysics _physics = null!;
    private CharacterPhysics.LiquidBody[] _bodies = [];
    private readonly Dictionary<string, Skeleton3D> _targetBones = [];
    private Action? _hit;
    private Vector3 _velocity;
    private LaunchParameters _parameters;
    private double _age;
    private bool _restoring;

    internal static CharacterLiquidEffect Launch(
        XxModel mesh,
        BpsModel physics,
        Node3D target,
        CharacterLiquidState owner,
        Transform3D transform,
        Vector3 velocity,
        LaunchParameters parameters,
        bool condom,
        Action hit)
    {
        var state = new State(mesh, physics, condom);
        var effect = Restore(state, target);
        effect._owner = owner;
        effect._hit = hit;
        effect._velocity = velocity;
        effect._parameters = parameters;
        effect.Transform = transform;
        effect._restoring = false;

        return effect;
    }

    internal static CharacterLiquidEffect Restore(State state, Node3D target)
    {
        var effect = new CharacterLiquidEffect
        {
            Name = "LiquidEffect",
            _state = state,
            _target = target,
            _restoring = true,
            ProcessPhysicsPriority = -1,
        };
        var lighting = CharacterLighting.ForModel(target)!.Binding;
        var rig = CharacterModel.BuildLiquid(effect, state.Mesh, lighting);
        effect._physics = new CharacterPhysics();
        effect._physics.AddCarrier(rig, state.Physics);
        effect.AddChild(effect._physics);

        return effect;
    }

    public override void _Ready()
    {
        _bodies = _physics.LiquidBodies();
        foreach (var skeleton in _target.FindChildren("*", "Skeleton3D", owned: false).Cast<Skeleton3D>())
        {
            if (IsAncestorOf(skeleton))
            {
                continue;
            }
            for (int index = 0; index < skeleton.GetBoneCount(); index++)
            {
                string name = skeleton.GetBoneName(index);
                _targetBones.TryAdd(name, skeleton);
            }
        }
        for (int index = 0; index < _bodies.Length; index++)
        {
            var body = _bodies[index];
            var node = body.Node;
            node.ContactMonitor = true;
            node.MaxContactsReported = MaximumContacts;
            node.ContinuousCd = true;
            node.BodyEntered += collider => Hit(body, collider);
            if (_restoring && _state.Bodies.TryGetValue(body.Bone, out var saved))
            {
                node.GlobalTransform = _target.GlobalTransform * saved.Pose;
                node.LinearVelocity = saved.Velocity;
                node.GravityScale = saved.GravityScale;
                if (saved.AttachedBone is not null)
                {
                    FixBody(node);
                }
            }
            else
            {
                float factor = TailFactor(index);
                float speed = Mathf.Lerp(_parameters.MinimumSpeed, _parameters.MaximumSpeed, Random.Shared.NextSingle());
                float yaw = Mathf.DegToRad((Random.Shared.NextSingle() * 2 - 1) * _parameters.YawSpread);
                float pitch = Mathf.DegToRad((Random.Shared.NextSingle() * 2 - 1) * _parameters.PitchSpread);
                var direction = _velocity.Rotated(GlobalBasis.Y, yaw).Rotated(GlobalBasis.X, pitch);
                node.LinearVelocity = direction * speed * factor;
                node.GravityScale *= factor;
                if (_parameters.AttractStart)
                {
                    node.GlobalPosition = GlobalPosition;
                }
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
        foreach (var body in _bodies)
        {
            var previous = _state.Bodies.GetValueOrDefault(body.Bone);
            if (previous?.AttachedBone is { } bone && _targetBones.TryGetValue(bone, out var skeleton))
            {
                int index = skeleton.FindBone(bone);
                var pose = skeleton.GlobalTransform * skeleton.GetBoneGlobalPose(index);
                body.Node.GlobalTransform = pose * previous.Attachment;
            }
            var local = _target.GlobalTransform.AffineInverse() * body.Node.GlobalTransform;
            var attachment = previous?.Attachment ?? Transform3D.Identity;
            _state.Bodies[body.Bone] = new BodyState(
                local,
                body.Node.LinearVelocity,
                body.Node.GravityScale,
                previous?.AttachedBone,
                attachment);
        }
    }

    private void Hit(CharacterPhysics.LiquidBody body, Node collider)
    {
        if (collider is not RigidBody3D targetBody || !_target.IsAncestorOf(collider) || IsAncestorOf(collider) ||
            collider.GetParent() is not CharacterPhysics targetPhysics ||
            _state.Bodies.GetValueOrDefault(body.Bone)?.AttachedBone is not null)
        {
            return;
        }

        string bone = targetPhysics.BoneForBody(targetBody);
        if (!_targetBones.TryGetValue(bone, out var skeleton))
        {
            return;
        }

        int index = skeleton.FindBone(bone);
        var pose = skeleton.GlobalTransform * skeleton.GetBoneGlobalPose(index);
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

    private void RecordRegionHit(RigidBody3D body, RigidBody3D target, string bone)
    {
        var state = PhysicsServer3D.BodyGetDirectState(body.GetRid());
        ulong targetId = target.GetInstanceId();
        for (int index = 0; index < state.GetContactCount(); index++)
        {
            if (state.GetContactColliderId(index) != targetId)
            {
                continue;
            }

            var worldPoint = state.GetContactColliderPosition(index);
            var localPoint = target.GlobalTransform.AffineInverse() * worldPoint;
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

    private float TailFactor(int index)
    {
        const float slowFactor = 0.1f;

        return _parameters.Tail switch
        {
            TailMode.Uniform => 1,
            TailMode.Slow => index == _bodies.Length - 1 ? 1 : slowFactor,
            TailMode.Graduated => (index + 1f) / _bodies.Length,
            _ => throw new InvalidDataException("Unknown original liquid tail mode."),
        };
    }
}
