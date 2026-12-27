using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared.Materials;
using Godot;
using LiquidTailMode = AAReborn.Rendering.Characters.Shared.Physics.OriginalLiquidEmitter.LiquidTailMode;
using static AAReborn.Rendering.Characters.Shared.Physics.CharacterPhysics;

namespace AAReborn.Rendering.Characters.Shared.Physics;

internal partial class CharacterLiquidEffect : Node3D
{
    private const double MissLifetime = 3;
    private const int SupportedJointType = 0;
    private double _age;
    private Binding[] _bindings = [];
    private ulong _boundRig;
    private ulong _boundVersion;
    private Action? _hit;
    private CharacterLiquidState _owner = null!;
    private OriginalLiquidEmitter.LiquidEmitterDefinition _parameters = null!;
    private Particle[] _particles = [];
    private CharacterPhysics _physics = null!;
    private CharacterRig _rig = null!;
    private State _state = null!;
    private ulong _stream;
    private Node3D _target = null!;
    private Vector3 _velocity;

    internal Transform3D TargetWorld => _target.GlobalTransform;
    internal bool Synchronized { get; set; }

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
        var effect = new CharacterLiquidEffect
        {
            Name = "LiquidEffect",
            _state = savedState,
            _target = targetModel,
            ProcessPhysicsPriority = 1
        };

        effect._rig = CharacterModel.BuildLiquid(effect, savedState.Mesh, CharacterLighting.ForModel(targetModel)?.Binding);

        return effect;
    }

    public override void _EnterTree()
    {
        // These surfaces use the prop lighting shader outside the ordered character draws.
        OrderedCharacterMesh.InViewport(GetViewport()).LiquidEffects++;
    }

    public override unsafe void _Ready()
    {
        _physics = _target.GetNode<CharacterPhysics>("CharacterPhysics");
        BpsModel model = _state.Physics;

        if (model.Bodies.Length == 0)
            return;

        var bodies = new RigidBody[model.Bodies.Length];
        // The target submits all live streams together. Their buffers stay fixed for the stream lifetime.
        _particles = GC.AllocateArray<Particle>(bodies.Length, true);
        _bindings = GC.AllocateArray<Binding>(bodies.Length, true);
        var sources = new LaunchSource[bodies.Length];

        Emitter emitter = _state.Initialized
            ? new Emitter
            {
                World = _target.GlobalTransform,
                Restore = 1
            }
            : new Emitter
            {
                World = GlobalTransform,
                Velocity = _velocity,
                Minimum = _parameters.MinimumSpeed,
                Maximum = _parameters.MaximumSpeed,
                Gravity = _parameters.Gravity,
                Yaw = _parameters.YawSpread,
                Pitch = _parameters.PitchSpread,
                Tail = _parameters.Tail,
                Attract = _parameters.AttractStart ? 1 : 0,
                Count = bodies.Length
            };

        for (var i = 0; i < bodies.Length; i++)
        {
            BpsBody definition = model.Bodies[i];
            int bone = _rig.Find(definition.Name);

            if (bone < 0)
                throw new InvalidDataException($"Missing liquid bone {definition.Name}.");

            ref readonly BodyState saved = ref _state.Bodies[i];

            var binding = new Binding
            {
                Bone = definition.Writeback ? bone : -1,
                CopyTranslation = definition.CopyTranslation ? 1 : 0,
                Attachment = saved.Attachment
            };

            bodies[i] = RigidBody.FromDefinition(definition);
            sources[i] = new LaunchSource(definition.Local, saved.Pose, bone, definition.ScaleShape ? 1 : 0, definition.MotionState == BpsMotionState.Kinematic ? 1 : 0);
            _bindings[i] = binding;
            _particles[i] = new Particle(default, saved.Velocity, saved.Gravity, saved.AttachedBone is null ? 0 : 1, -1, default);
        }

        var links = new JointLink[model.Joints.Length];
        var count = 0;

        foreach (BpsJoint joint in model.Joints)
        {
            if (joint.Type == SupportedJointType)
                links[count++] = JointLink.Create(joint, joint.BodyAIndex, joint.BodyBIndex);
        }

        BindAttachments(_physics.TargetSkeleton);

        fixed (RigidBody* shapes = bodies)
        {
            fixed (LaunchSource* input = sources)
            {
                fixed (Particle* particles = _particles)
                {
                    fixed (Binding* bindings = _bindings)
                    {
                        var batch = new LaunchBatch(_rig.Skeleton.Handle, (nint)shapes, (nint)input, (nint)particles, (nint)bindings, bodies.Length);
                        _stream = _physics.Launch(batch, emitter, links.AsSpan(0, count));
                    }
                }
            }
        }

        _physics.RegisterLiquid(this);
    }

    public override void _ExitTree()
    {
        OrderedCharacterMesh.InViewport(GetViewport()).LiquidEffects--;

        if (_stream != 0)
        {
            _physics.RemoveLiquid(_stream, this);
            _stream = 0;
            Synchronized = false;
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

        if (!Synchronized)
            _physics.Synchronize(this, delta);

        var firstHit = false;

        for (var i = 0; i < _particles.Length; i++)
        {
            ref readonly Particle particle = ref _particles[i];
            ref BodyState saved = ref _state.Bodies[i];

            if (saved.AttachedBone is null && particle.Contact >= 0)
            {
                string bone = _physics.ContactBone(particle.Contact);
                saved.AttachedBone = bone;
                saved.Attachment = _bindings[i].Attachment;

                if (!_state.Stored)
                {
                    _owner.RecordHit(_owner.ClassifyHit(bone, particle.ContactPoint));
                    _state.Stored = true;
                    firstHit = true;
                }
            }

            saved.Pose = _bindings[i].Local;
            saved.Velocity = particle.Velocity;
            saved.Gravity = particle.Gravity;
        }

        _state.Initialized = true;

        if (firstHit)
        {
            _owner.Add(_state);
            _hit?.Invoke();
        }
    }

    internal bool CanSynchronize(double delta) => !Synchronized && _state.Active && (_state.Stored || _age + delta < MissLifetime) && CanProcess();

    internal unsafe StreamFrame PrepareFrame(CharacterSkeleton skeleton)
    {
        if (_boundRig != skeleton.Handle || _boundVersion != skeleton.GetVersion())
            BindAttachments(skeleton);

        Synchronized = true;

        fixed (Particle* particles = _particles)
        {
            fixed (Binding* bindings = _bindings)
            {
                return new StreamFrame(_stream, (nint)particles, _particles.Length, (nint)bindings, _rig.Skeleton.Handle, GlobalTransform);
            }
        }
    }

    private void BindAttachments(CharacterSkeleton skeleton)
    {
        _boundRig = skeleton.Handle;
        _boundVersion = skeleton.GetVersion();

        for (var i = 0; i < _bindings.Length; i++)
            _bindings[i].Target = _state.Bodies[i].AttachedBone is { } name ? skeleton.FindBone(name) : -1;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Emitter
    {
        internal Transform3D World;
        internal Vector3 Velocity;
        internal float Minimum, Maximum, Gravity, Yaw, Pitch;
        internal LiquidTailMode Tail;
        internal int Attract, Restore, Count;
    }

    internal readonly record struct LaunchSource(Transform3D Local, Transform3D Saved, int Bone, int ScaleShape, int Kinematic);
    internal readonly record struct LaunchBatch(ulong Rig, nint Bodies, nint Sources, nint Particles, nint Bindings, int Count);

    internal readonly record struct Shot(Transform3D Transform, Vector3 Velocity, OriginalLiquidEmitter.LiquidEmitterDefinition Emitter, Action Hit);

    internal record struct BodyState(Transform3D Pose, Vector3 Velocity, float Gravity, string? AttachedBone, Transform3D Attachment);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Binding
    {
        internal int Bone;
        internal int CopyTranslation;
        internal int Target;
        internal Transform3D Inverse;
        internal Vector3 Scale;
        internal Transform3D Attachment;
        internal Transform3D Local;
    }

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