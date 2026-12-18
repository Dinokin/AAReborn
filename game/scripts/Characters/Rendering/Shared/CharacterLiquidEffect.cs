using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using Godot;
using static AAReborn.Characters.Rendering.Shared.CharacterPhysics;
using LiquidTailMode = AAReborn.Content.Original.OriginalEncounterCatalog.LiquidTailMode;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterLiquidEffect : Node3D
{
    private const double MissLifetime = 3;
    private const int SupportedJointType = 0;
    private double _age;
    private Binding[] _bindings = [];
    private Action? _hit;
    private CharacterLiquidState _owner = null!;
    private OriginalEncounterCatalog.LiquidEmitterDefinition _parameters = null!;
    private Particle[] _particles = [];
    private CharacterPhysics _physics = null!;
    private CharacterRig _rig = null!;
    private State _state = null!;
    private ulong _stream;
    private Node3D _target = null!;
    private Vector3 _velocity;

    internal static CharacterLiquidEffect Launch(State state, Node3D targetModel, CharacterLiquidState owner, Shot shot)
    {
        CharacterLiquidEffect effect = Restore(state, targetModel);
        effect._owner = owner;
        effect._hit = shot.Hit;
        effect._velocity = shot.Velocity;
        effect._parameters = shot.Emitter;
        effect.Transform = shot.Transform;

        return effect;
    }

    internal static CharacterLiquidEffect Restore(State savedState, Node3D targetModel)
    {
        var effect = new CharacterLiquidEffect { Name = "LiquidEffect", _state = savedState, _target = targetModel, ProcessPhysicsPriority = 1 };
        effect._rig = CharacterModel.BuildLiquid(effect, savedState.Mesh, CharacterLighting.ForModel(targetModel)?.Binding);

        return effect;
    }

    public override void _Ready()
    {
        _physics = _target.GetNode<CharacterPhysics>("CharacterPhysics");
        BpsModel model = _state.Physics;

        if (model.Bodies.Length == 0)
            return;

        var bodies = new LiquidBody[model.Bodies.Length];
        _particles = new Particle[bodies.Length];
        _bindings = new Binding[bodies.Length];
        Transform3D world = GlobalTransform;
        Transform3D targetWorld = _target.GlobalTransform;

        for (var i = 0; i < bodies.Length; i++)
        {
            BpsBody definition = model.Bodies[i];
            int bone = _rig.Find(definition.Name);

            if (bone < 0)
                throw new InvalidDataException($"Missing liquid bone {definition.Name}.");

            Transform3D rest = _rig.Skeleton.GetBoneGlobalRest(bone);
            bodies[i] = LiquidBody.Create(definition, rest);
            _bindings[i] = new Binding(bone, definition.Local.AffineInverse(), rest.Basis.AxisLengths());
            ref readonly BodyState saved = ref _state.Bodies[i];

            if (_state.Initialized)
            {
                _particles[i] = new Particle(Pose.From(targetWorld * saved.Pose), saved.Velocity, saved.Gravity, saved.AttachedBone is null ? 0 : 1, -1, default);
            }
            else
            {
                float tail = TailFactor(i);
                float speed = Mathf.Lerp(_parameters.MinimumSpeed, _parameters.MaximumSpeed, Random.Shared.NextSingle());
                float yaw = Mathf.DegToRad((Random.Shared.NextSingle() * 2 - 1) * _parameters.YawSpread);
                float pitch = Mathf.DegToRad((Random.Shared.NextSingle() * 2 - 1) * _parameters.PitchSpread);
                Vector3 direction = _velocity.Rotated(world.Basis.Y.Normalized(), yaw).Rotated(world.Basis.X.Normalized(), pitch);
                Transform3D initial = world * bodies[i].Rest.Transform;

                if (_parameters.AttractStart)
                    initial.Origin = world.Origin;

                _particles[i] = new Particle(Pose.From(initial), direction * speed * tail, _parameters.Gravity * tail, 0, -1, default);
            }
        }

        var links = new Link[model.Joints.Length];
        var count = 0;

        foreach (BpsJoint joint in model.Joints)
        {
            if (joint.Type == SupportedJointType)
                links[count++] = Link.Create(joint, bodies, joint.BodyAIndex, joint.BodyBIndex);
        }

        Array.Resize(ref links, count);
        _stream = _physics.Launch(bodies, links, _particles);
    }

    public override void _ExitTree()
    {
        if (_stream != 0)
        {
            _physics.RemoveLiquid(_stream);
            _stream = 0;
        }

        RequestReady();
    }

    public override void _PhysicsProcess(double delta)
    {
        _age += delta;

        if (!_state.Active || (!_state.Stored && _age >= MissLifetime))
        {
            QueueFree();

            return;
        }

        if (_stream == 0)
            return;

        CharacterSkeleton skeleton = _physics.TargetSkeleton;
        Transform3D targetWorld = skeleton.GlobalTransform;

        for (var i = 0; i < _particles.Length; i++)
        {
            ref readonly BodyState saved = ref _state.Bodies[i];

            if (saved.AttachedBone is null)
                continue;

            int bone = skeleton.FindBone(saved.AttachedBone);

            if (bone >= 0)
                _particles[i].Transform = Pose.From(targetWorld * skeleton.GetBoneGlobalPose(bone) * saved.Attachment);
        }

        _physics.Synchronize(_stream, _particles);
        Transform3D targetInverse = _target.GlobalTransform.AffineInverse();
        Transform3D inverse = GlobalTransform.AffineInverse();
        var firstHit = false;

        for (var i = 0; i < _particles.Length; i++)
        {
            ref Particle particle = ref _particles[i];
            ref BodyState saved = ref _state.Bodies[i];
            Transform3D world = particle.Transform.Transform;

            if (particle.Attached == 0 && particle.Contact >= 0)
            {
                string bone = _physics.ContactBone(particle.Contact);
                Transform3D boneWorld = targetWorld * skeleton.GetBoneGlobalPose(skeleton.FindBone(bone));
                saved.AttachedBone = bone;
                saved.Attachment = boneWorld.AffineInverse() * world;
                particle.Attached = 1;

                if (!_state.Stored)
                {
                    _owner.RecordHit(_owner.ClassifyHit(bone, particle.ContactPoint));
                    _state.Stored = true;
                    firstHit = true;
                }
            }

            saved.Pose = targetInverse * world;
            saved.Velocity = particle.Velocity;
            saved.Gravity = particle.Gravity;

            if (_state.Physics.Bodies[i].Writeback)
                WriteBone(i, inverse * world);
        }

        _state.Initialized = true;

        if (firstHit)
        {
            _owner.Add(_state);
            _hit?.Invoke();
        }
    }

    private void WriteBone(int index, Transform3D rigid)
    {
        ref readonly Binding binding = ref _bindings[index];
        Transform3D pose = rigid * binding.Inverse;
        pose.Basis *= Basis.FromScale(binding.Scale);

        if (!_state.Physics.Bodies[index].CopyTranslation)
            pose.Origin = _rig.Skeleton.GetBoneGlobalPose(binding.Bone).Origin;

        _rig.Skeleton.SetBoneGlobalPose(binding.Bone, pose);
    }

    private float TailFactor(int bodyIndex)
    {
        const float slowFactor = 0.1f;

        return _parameters.Tail switch
        {
            LiquidTailMode.Uniform => 1,
            LiquidTailMode.Slow => bodyIndex == _particles.Length - 1 ? 1 : slowFactor,
            LiquidTailMode.Graduated => (bodyIndex + 1f) / _particles.Length,
            _ => throw new InvalidDataException("Unknown original liquid tail mode.")
        };
    }

    internal readonly record struct Shot(Transform3D Transform, Vector3 Velocity, OriginalEncounterCatalog.LiquidEmitterDefinition Emitter, Action Hit);

    internal record struct BodyState(Transform3D Pose, Vector3 Velocity, float Gravity, string? AttachedBone, Transform3D Attachment);

    private readonly record struct Binding(int Bone, Transform3D Inverse, Vector3 Scale);

    internal sealed class State(XxModel mesh, BpsModel physics, bool condom)
    {
        internal readonly BodyState[] Bodies = new BodyState[physics.Bodies.Length];
        internal readonly bool Condom = condom;
        internal readonly XxModel Mesh = mesh;
        internal readonly BpsModel Physics = physics;
        internal bool Active = true;
        internal bool Initialized;
        internal bool Stored;
    }
}