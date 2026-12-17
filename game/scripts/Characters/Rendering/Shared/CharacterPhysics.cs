using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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
    private const float SphereInertiaFactor = 0.4f;
    private const float BoxInertiaDivisor = 12f;
    private const float StandardGravity = 9.8f;
    private const int AxisCount = 3;
    private const int NoBone = -1;
    private const int SupportedJointType = 0;
    private const int BpsCollisionLayerCount = 16;
    private static readonly StringName IndependentContactGroup = new("PoserCharacterPhysics");
    private const float BulletLimitErrorReduction = 0.2f;
    private const float BulletLinearSleepThreshold = 0.8f;
    private const float BulletAngularSleepThreshold = 1f;

    private const float LinearSpringStabilityScale = 0.20f;
    // Leave a margin below the isolated-axis limit of 2 with the damping step below.
    private const float AngularSpringStabilityScale = 1.60f;
    private const float MaximumPivotInertiaRatio = 128f;

    private readonly record struct SpringMotion(Vector3 Displacement, Vector3 Speed, float Step);
    private readonly record struct SpringInertia(Vector3 EffectiveMass, Vector3 VelocityRetention);
    private readonly record struct AngularDynamics(Basis InverseInertia, Basis CenterInertia, Vector3 WeightedPivotOffset, float VelocityRetention);
    private readonly record struct GravityReference(int RootBone, Vector3 BoneUpInRootSpace);
    private readonly record struct Carrier(CharacterRig Rig, BpsModel Model, bool IsSkirt);

    private sealed record Body(
        CharacterRig Rig,
        int Bone,
        BpsBody Definition,
        RigidBody3D RigidBody,
        Transform3D BoneRest,
        Transform3D RigidRest,
        int ParentBone,
        Vector3 ParentRestOrigin)
    {
        internal Rid PhysicsRid { get; } = RigidBody.GetRid();
        internal Vector3? FixedPivot
        {
            get; set;
        }
        internal double TotalAngularStiffness
        {
            get; set;
        }

        internal GravityReference? AnimatedGravity
        {
            get;
            set;
        }

        internal bool IsSkirt
        {
            get;
            init;
        }
    }
    private sealed record Joint(
        Rid Rid,
        Body BodyA,
        Body BodyB,
        BpsJoint Definition,
        Transform3D FrameA,
        Vector3 AngularRest,
        bool HasLinearSpring,
        float MaximumAngularStiffness);
    private readonly List<Carrier> _carriers = [];
    private readonly List<Body> _bodies = [];
    private readonly List<Joint> _joints = [];
    private readonly Dictionary<int, Transform3D> _skirtAnimationPoses = [];
    private readonly Dictionary<int, Basis> _skirtAnimationBases = [];
    private readonly List<RigidBody3D> _movedCreatorAnchors = [];
    private readonly List<Rid> _sleepingCreatorBodies = [];
    private Body[] _writeback = [];
    private Skeleton3D? _skirtRig;
    private int _synchronizedJoints;

    internal bool UseUpperCollisionLayers
    {
        get; set;
    }
    private bool _simulationPaused;
    internal void SetSimulationPaused(bool paused)
    {
        _simulationPaused = paused;
        SetPhysicsProcess(!paused && _bodies.Count > 0);
    }

    internal bool StaticPose { get; set; }
    internal bool IsolateContacts { get; init; }

    internal bool IsCreatorPreview
    {
        get; init;
    }

    internal bool? ConversationSkirtFrontWriteback
    {
        get; set;
    }

    private bool WritesBone(Skeleton3D rig, int bone)
    {
        foreach (var body in _writeback)
        {
            if (body.Bone == bone && body.Rig.Skeleton == rig)
                return true;
        }

        return false;
    }

    internal Transform3D GetAnimationBonePose(Skeleton3D rig, int bone)
    {
        return rig == _skirtRig && _skirtAnimationPoses.TryGetValue(bone, out var pose) ? pose : rig.GetBonePose(bone);
    }

    internal void SetAnimationBonePose(Skeleton3D rig, int bone, Transform3D pose, bool writePhysicsBone = false)
    {
        if (PrepareAnimationBone(rig, bone, pose, writePhysicsBone))
            rig.SetBonePose(bone, pose);
    }

    internal bool PrepareAnimationBone(Skeleton3D rig, int bone, in Transform3D pose, bool writePhysicsBone)
    {
        // Skirt gravity reads the animated pose while BPS owns the visible pose of these bones.
        if (rig == _skirtRig)
            RememberSkirtPose(bone, pose);

        return writePhysicsBone || !WritesBone(rig, bone);
    }

    internal void RememberSkirtPoses(Skeleton3D rig, ReadOnlySpan<NativeAnimation.Bone> bones)
    {
        if (rig != _skirtRig || _skirtAnimationPoses.Count == 0)
            return;

        foreach (ref readonly var bone in bones)
            RememberSkirtPose(bone.Index, bone.Pose);
    }

    private void RememberSkirtPose(int bone, in Transform3D pose)
    {
        ref var stored = ref CollectionsMarshal.GetValueRefOrNullRef(_skirtAnimationPoses, bone);
        if (!Unsafe.IsNullRef(ref stored))
            stored = pose;
    }

    private void CaptureSkirtAnimationPose()
    {
        if (_skirtRig is not { } rig)
            return;

        foreach (var body in _writeback)
        {
            if (body.Rig.Skeleton == rig)
                _skirtAnimationPoses[body.Bone] = rig.GetBonePose(body.Bone);
        }
    }

    private Basis SkirtAnimationBasis(Skeleton3D rig, int bone)
    {
        if (_skirtAnimationBases.TryGetValue(bone, out var basis))
            return basis;

        int parent = rig.GetBoneParent(bone);
        var local = GetAnimationBonePose(rig, bone).Basis;
        basis = parent >= 0 ? SkirtAnimationBasis(rig, parent) * local : local;
        _skirtAnimationBases.Add(bone, basis);

        return basis;
    }

    public void AddCarrier(CharacterRig rig, BpsModel? model, bool isSkirt = false)
    {
        if (model is not null)
            _carriers.Add(new(rig, model, isSkirt));
    }

    internal void RemoveCarrier(CharacterRig rig)
    {
        _carriers.RemoveAll(
            carrier => ReferenceEquals(carrier.Rig, rig));
    }

    internal void CollectSkirtJoints(Dictionary<string, int> joints)
    {
        foreach (var carrier in _carriers)
        {
            if (!carrier.IsSkirt)
                continue;

            foreach (var body in carrier.Model.Bodies)
            {
                if (!body.Writeback || body.Mass <= 0 || body.MotionState == BpsMotionState.Kinematic)
                    continue;

                int bone = carrier.Rig.Find(body.Name);
                if (bone >= 0)
                    joints[carrier.Rig.Skeleton.GetBoneName(bone)] = bone;
            }
        }
    }

    internal void AlignSkirtBodiesToPose()
    {
        foreach (var body in _bodies)
        {
            if (!body.IsSkirt)
                continue;

            var rigid = body.RigidBody;
            rigid.Transform = RigidTransform(body.Rig.Skeleton.GetBoneGlobalPose(body.Bone), body.Definition.Local);
            rigid.ForceUpdateTransform();
            if (!rigid.Freeze)
            {
                rigid.LinearVelocity = Vector3.Zero;
                rigid.AngularVelocity = Vector3.Zero;
            }
        }
    }

    internal void RebuildForPose(Action setPose, bool clearEncounterSkirt = false)
    {
        UpdateCharacterContactExceptions(exclude: false);
        // The old joints are anchored to the old pose. Recreate them with the new bodies
        // instead of teleporting the existing colliders and carrying their velocities across.
        ClearJoints();
        foreach (var body in _bodies)
        {
            RemoveChild(body.RigidBody);
            body.RigidBody.QueueFree();
        }
        _bodies.Clear();
        // An accessory rebuild can leave the current skirt animation in place.
        if (_skirtRig is { } rig)
        {
            foreach (var (bone, pose) in _skirtAnimationPoses)
                rig.SetBonePose(bone, pose);
        }

        setPose();
        BindBodies();
        if (clearEncounterSkirt)
            ReduceEncounterSkirtOverlap();
    }

    public override void _Ready()
    {
        if (IsolateContacts)
            AddToGroup(IndependentContactGroup);
        BindBodies();
    }

    private void UpdateCharacterContactExceptions(bool exclude)
    {
        if (!IsolateContacts || _bodies.Count == 0)
            return;

        var viewport = GetViewport();
        ulong instance = GetInstanceId();
        foreach (var node in GetTree().GetNodesInGroup(IndependentContactGroup))
        {
            if (node is not CharacterPhysics other || other == this || other._bodies.Count == 0 || other.GetViewport() != viewport)
                continue;

            // Godot accepts an exception on either body. Keep one owner so rebuilds remove the same entry.
            if (instance < other.GetInstanceId())
                SetCharacterContactExceptions(_bodies, other._bodies, exclude);
            else
                SetCharacterContactExceptions(other._bodies, _bodies, exclude);
        }
    }

    private static void SetCharacterContactExceptions(List<Body> owners, List<Body> targets, bool exclude)
    {
        foreach (var owner in owners)
        {
            foreach (var target in targets)
            {
                if (((owner.Definition.Group & target.Definition.CollidesWith) | (target.Definition.Group & owner.Definition.CollidesWith)) == 0)
                    continue;

                if (exclude)
                    PhysicsServer3D.BodyAddCollisionException(owner.PhysicsRid, target.PhysicsRid);
                else
                    PhysicsServer3D.BodyRemoveCollisionException(owner.PhysicsRid, target.PhysicsRid);
            }
        }
    }

    private void BindBodies()
    {
        if (StaticPose)
        {
            SetPhysicsProcess(false);
            return;
        }

        _liquidAttachmentBones.Clear();
        ForgetSkirtPose();
        foreach (var carrier in _carriers)
            BindCarrier(carrier);

        FinishBinding(0);
        UpdateCharacterContactExceptions(exclude: true);
    }

    internal void ForgetSkirtPose()
    {
        _skirtRig = null;
        _skirtAnimationPoses.Clear();
        _skirtAnimationBases.Clear();
    }

    internal void RebuildSkirtForPose(Action applyPose)
    {
        for (var index = _joints.Count - 1; index >= 0; index--)
        {
            var joint = _joints[index];
            if (!joint.BodyA.IsSkirt)
                continue;

            PhysicsServer3D.FreeRid(joint.Rid);
            _joints.RemoveAt(index);
            if (index < _synchronizedJoints)
                _synchronizedJoints--;
        }

        for (var index = _bodies.Count - 1; index >= 0; index--)
        {
            var body = _bodies[index];
            if (!body.IsSkirt)
                continue;

            if (_skirtAnimationPoses.TryGetValue(body.Bone, out var pose))
                body.Rig.Skeleton.SetBonePose(body.Bone, pose);

            RemoveChild(body.RigidBody);
            body.RigidBody.QueueFree();
            _bodies.RemoveAt(index);
        }

        ForgetSkirtPose();
        _writeback = Array.FindAll(_writeback, static body => !body.IsSkirt);
        applyPose();
        var firstNewBody = _bodies.Count;
        foreach (var carrier in _carriers)
            if (carrier.IsSkirt)
                BindCarrier(carrier);

        FinishBinding(firstNewBody);
    }

    private void BindCarrier(Carrier carrier)
    {
        var (rig, model, isSkirt) = carrier;
        var bodies = new Body?[model.Bodies.Length];
        for (int bodyIndex = 0; bodyIndex < bodies.Length; bodyIndex++)
        {
            int boneIndex = FindBodyBone(rig, model, bodyIndex);
            if (boneIndex >= 0)
            {
                var bodyDefinition = model.Bodies[bodyIndex];
                var body = CreateBody(rig, boneIndex, bodyDefinition, isSkirt);
                bodies[bodyIndex] = body;
                if (body is null)
                    continue;

                if (isSkirt && bodyDefinition.LocalGravity && !body.RigidBody.Freeze)
                    _skirtRig = rig.Skeleton;

                if (ReferenceEquals(model, _bodyCollisionAsset))
                    _liquidAttachmentBones.Add(body.RigidBody, bodyDefinition.Name);
            }
        }
        foreach (var joint in model.Joints)
        {
            if (joint.Type == SupportedJointType && bodies[joint.BodyAIndex] is { } bodyA && bodies[joint.BodyBIndex] is { } bodyB && !(bodyA.RigidBody.Freeze && bodyB.RigidBody.Freeze))
                CreateJoint(bodyA, bodyB, joint);
        }
    }

    private void FinishBinding(int firstNewBody)
    {
        // Bullet's BPS masks require permission from both bodies. Godot can collide on a one-way match.
        for (int bodyIndexA = 0; bodyIndexA < _bodies.Count; bodyIndexA++)
        {
            for (int bodyIndexB = Math.Max(firstNewBody, bodyIndexA + 1); bodyIndexB < _bodies.Count; bodyIndexB++)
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
            SetLiquidContactExceptions(source, ignore: true, firstNewBody);

        _writeback = _bodies.Where(HasBoneWriteback)
            .OrderBy(
                body => body.Bone)
            .ToArray();
        CaptureSkirtAnimationPose();
        SetMeta("dynamic_bodies", _writeback.Length);
        SetMeta("constraints", _joints.Count);
        SetPhysicsProcess(!_simulationPaused && _bodies.Count > 0);
    }

    private bool HasBoneWriteback(Body body)
    {
        if (body.RigidBody.Freeze)
            return false;

        // 0x472290 switches only the front skirt tags during conversation clips 36–38.
        if (body.IsSkirt && body.Definition.SkirtChain != BpsSkirtChain.Other && ConversationSkirtFrontWriteback is { } enabled)
            return enabled;

        return body.Definition.Writeback;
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
        UpdateCharacterContactExceptions(exclude: false);
        ClearJoints();
    }

    private void ClearJoints()
    {
        foreach (var joint in _joints)
        {
            PhysicsServer3D.FreeRid(joint.Rid);
        }

        _joints.Clear();
        _synchronizedJoints = 0;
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
        _skirtAnimationBases.Clear();
        _movedCreatorAnchors.Clear();
        float step = (float)delta;
        bool preserveSleep = IsCreatorPreview && CaptureCreatorSleep();
        foreach (var body in _bodies)
        {
            if (body.RigidBody.Freeze)
            {
                var bone = body.Rig.Skeleton.GetBoneGlobalPose(body.Bone);
                var boundTransform = RigidTransform(bone, body.Definition.Local);
                var previousTransform = body.RigidBody.Transform;
                if (previousTransform.IsEqualApprox(boundTransform))
                    continue;

                body.RigidBody.Transform = boundTransform;
                if (!IsCreatorPreview)
                    continue;

                _movedCreatorAnchors.Add(body.RigidBody);
                preserveSleep = preserveSleep && IsSlowAnchorMotion(previousTransform, boundTransform, step);
            }
            else if (body.Definition.LocalGravity && !body.RigidBody.Sleeping)
            {
                var skeleton = body.Rig.Skeleton;
                // AA2 rebuilds the animated frame matrices before it samples the bone Y axis for gravity (0x60CCE0, 0x62C5E0).
                var boneUp = body.IsSkirt
                    ? SkirtAnimationBasis(skeleton, body.Bone).Y
                    : body.AnimatedGravity is { } reference
                        ? skeleton.GetBoneGlobalPose(reference.RootBone).Basis * reference.BoneUpInRootSpace
                        : skeleton.GetBoneGlobalPose(body.Bone).Basis.Y;
                RigidBody3D rigidBody = body.RigidBody;
                Vector3 worldGravityForce = (GlobalBasis * boneUp).Normalized() * (body.Definition.Gravity * body.RigidBody.Mass);
                rigidBody.ApplyCentralForce(worldGravityForce);
            }
        }

        for (var index = 0; index < _joints.Count; index++)
            ApplySpring(_joints[index], step, index < _synchronizedJoints);

        // The new bodies receive their inertia tensors at the first physics synchronization.
        _synchronizedJoints = _joints.Count;

        foreach (var body in _writeback)
        {
            WriteBone(body);
        }

        foreach (var anchor in _movedCreatorAnchors)
            anchor.ForceUpdateTransform();

        // DEVIATION: original Bullet keeps activation state when a static BPS anchor moves; now Creator restores sleep after slow anchor updates. Reason: Godot wakes neighbors on static transform changes.
        if (preserveSleep && _movedCreatorAnchors.Count != 0)
            RestoreCreatorSleep();
    }

    private bool CaptureCreatorSleep()
    {
        _sleepingCreatorBodies.Clear();
        foreach (var body in _bodies)
        {
            if (body.RigidBody.Freeze)
                continue;

            var rid = body.RigidBody.GetRid();
            if (PhysicsServer3D.BodyGetState(rid, PhysicsServer3D.BodyState.Sleeping).AsBool())
                _sleepingCreatorBodies.Add(rid);
        }

        return _sleepingCreatorBodies.Count != 0;
    }

    private void RestoreCreatorSleep()
    {
        foreach (var rid in _sleepingCreatorBodies)
        {
            if (!PhysicsServer3D.BodyGetState(rid, PhysicsServer3D.BodyState.Sleeping).AsBool())
                PhysicsServer3D.BodySetState(rid, PhysicsServer3D.BodyState.Sleeping, true);
        }
    }

    private static bool IsSlowAnchorMotion(Transform3D previous, Transform3D current, float step)
    {
        float maximumTranslation = BulletLinearSleepThreshold * step;

        return previous.Origin.DistanceSquaredTo(current.Origin) < maximumTranslation * maximumTranslation &&
            previous.Basis.GetRotationQuaternion().AngleTo(current.Basis.GetRotationQuaternion()) < BulletAngularSleepThreshold * step;
    }

    private Body? CreateBody(CharacterRig rig, int bone, BpsBody bodyDefinition, bool isSkirt)
    {
        var pose = rig.Skeleton.GetBoneGlobalPose(bone);
        if (!pose.IsFinite() || Mathf.IsZeroApprox(pose.Basis.Determinant()))
        {
            return null;
        }

        var scale = bodyDefinition.ScaleShape ? pose.Basis.AxisLengths() : Vector3.One;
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
            LinearDamp = DampingRate(bodyDefinition.LinearDamping),
            AngularDamp = DampingRate(bodyDefinition.AngularDamping),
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
        if (!rigidBody.Freeze)
        {
            rigidBody.Inertia = ScaledBodyInertia(shape, rigidBody.Mass, bodyDefinition.AngularFactor);
            if (rig.DynamicContactSolverBias > 0f)
                shape.CustomSolverBias = rig.DynamicContactSolverBias;
        }

        var collisionShape = new CollisionShape3D
        {
            Shape = shape
        };
        rigidBody.AddChild(collisionShape);
        AddChild(rigidBody);
        int parentBoneIndex = rig.Skeleton.GetBoneParent(bone);
        var parentOrigin = parentBoneIndex >= 0 && bodyDefinition.Revision && bodyDefinition.CopyTranslation
            ? rig.Skeleton.GetBoneGlobalPose(parentBoneIndex).AffineInverse() * initial.Origin : Vector3.Zero;
        var boundBody = new Body(
            rig,
            bone,
            bodyDefinition,
            rigidBody,
            pose,
            initial,
            parentBoneIndex,
            parentOrigin)
        {
            IsSkirt = isSkirt
        };

        if (bodyDefinition.LocalGravity && rig.UseAnimatedGravity)
        {
            int rootBone = bone;
            while (rig.Skeleton.GetBoneParent(rootBone) >= 0)
                rootBone = rig.Skeleton.GetBoneParent(rootBone);

            var boneUpInRootSpace = rig.Skeleton.GetBoneRest(rootBone).Basis.Inverse() * rig.Skeleton.GetBoneGlobalRest(bone).Basis.Y;
            boundBody.AnimatedGravity = new(rootBone, boneUpInRootSpace);
        }

        _bodies.Add(boundBody);

        return boundBody;
    }

    private static Vector3 ScaledBodyInertia(Shape3D shape, float mass, Vector3 angularFactor)
    {
        var freeAxisFactor = new Vector3(
            angularFactor.X > 0 ? angularFactor.X : 1f,
            angularFactor.Y > 0 ? angularFactor.Y : 1f,
            angularFactor.Z > 0 ? angularFactor.Z : 1f);
        if (freeAxisFactor == Vector3.One)
            return Vector3.Zero;

        // DEVIATION: Bullet scales angular response per world axis; Godot uses scaled local inertia. Reason: apply the factor to both springs and contacts from the first step.
        if (shape is SphereShape3D sphere)
            return Vector3.One * (SphereInertiaFactor * mass * sphere.Radius * sphere.Radius) / freeAxisFactor;

        // GodotPhysics3D uses the capsule's bounding box to compute its automatic inertia.
        var size = shape switch
        {
            CapsuleShape3D capsule => new Vector3(2f * capsule.Radius, capsule.Height, 2f * capsule.Radius),
            BoxShape3D box => box.Size,
            _ => throw new ArgumentOutOfRangeException(nameof(shape))
        };
        var squaredSize = size * size;
        var perpendicularSquares = new Vector3(squaredSize.Y + squaredSize.Z, squaredSize.X + squaredSize.Z, squaredSize.X + squaredSize.Y);

        return perpendicularSquares * (mass / BoxInertiaDivisor) / freeAxisFactor;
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

        if (jointDefinition.LinearLower == Vector3.Zero && jointDefinition.LinearUpper == Vector3.Zero)
        {
            if (bodyA.RigidBody.Freeze)
                bodyB.FixedPivot ??= jointDefinition.Local.Origin;
            else if (bodyB.RigidBody.Freeze)
                bodyA.FixedPivot ??= frameA.Origin;
        }

        bool hasLinearSpring = false;
        float maximumAngularStiffness = 0f;
        for (int axisIndex = 0; axisIndex < AxisCount; axisIndex++)
        {
            if (jointDefinition.LinearLower[axisIndex] != jointDefinition.LinearUpper[axisIndex] && jointDefinition.LinearStiffness[axisIndex] > 0)
                hasLinearSpring = true;
            if (jointDefinition.AngularLower[axisIndex] != jointDefinition.AngularUpper[axisIndex])
                maximumAngularStiffness = Mathf.Max(maximumAngularStiffness, jointDefinition.AngularStiffness[axisIndex]);
        }
        bodyA.TotalAngularStiffness += maximumAngularStiffness;
        bodyB.TotalAngularStiffness += maximumAngularStiffness;

        var initialA = bodyA.RigidRest * frameA;
        var initialB = bodyB.RigidRest * jointDefinition.Local;
        var rest = (initialA.Basis.Inverse() * initialB.Basis).GetEuler(EulerOrder.Zyx);
        var joint = new Joint(
            PhysicsServer3D.JointCreate(),
            bodyA,
            bodyB,
            jointDefinition,
            frameA,
            rest,
            hasLinearSpring,
            maximumAngularStiffness);
        BindNativeJoint(joint);
        _joints.Add(joint);
    }

    internal void ReconnectNativeJoints()
    {
        // Godot removes each body's constraints when its disabled actor leaves the physics space.
        foreach (var joint in _joints)
            BindNativeJoint(joint);
    }

    private static void BindNativeJoint(Joint joint)
    {
        Rid rid = joint.Rid;
        var jointDefinition = joint.Definition;
        PhysicsServer3D.JointMakeGeneric6Dof(rid, joint.BodyA.PhysicsRid, joint.FrameA, joint.BodyB.PhysicsRid, jointDefinition.Local);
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
            bool enableLinearLimit = jointDefinition.LinearLower[axisIndex] <= jointDefinition.LinearUpper[axisIndex];
            PhysicsServer3D.Generic6DofJointSetFlag(
                rid,
                axis,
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
            bool enableAngularLimit = jointDefinition.AngularLower[axisIndex] <= jointDefinition.AngularUpper[axisIndex];
            PhysicsServer3D.Generic6DofJointSetFlag(
                rid,
                axis,
                SixDofJointAxisFlag.EnableAngularLimit,
                enableAngularLimit);
        }
    }

    private static void ApplySpring(Joint joint, float delta, bool inertiaSynchronized)
    {
        bool applyAngularSpring = inertiaSynchronized && joint.MaximumAngularStiffness > 0;
        if (!joint.HasLinearSpring && !applyAngularSpring)
            return;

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
        var frameB = bodyB.GlobalTransform * joint.Definition.Local;
        var inverse = frameA.Basis.Inverse();
        var offsetA = Vector3.Zero;
        var offsetB = Vector3.Zero;
        var force = Vector3.Zero;
        if (joint.HasLinearSpring)
        {
            offsetA = frameA.Origin - bodyA.GlobalPosition;
            offsetB = frameB.Origin - bodyB.GlobalPosition;
            var separation = inverse * (frameB.Origin - frameA.Origin);
            var velocityA = bodyA.LinearVelocity + bodyA.AngularVelocity.Cross(offsetA);
            var velocityB = bodyB.LinearVelocity + bodyB.AngularVelocity.Cross(offsetB);
            var velocity = inverse * (velocityB - velocityA);
            float mass = Reduced(bodyA.Freeze, bodyA.Mass, bodyB.Freeze, bodyB.Mass);
            force = frameA.Basis * SpringResponse(joint.Definition, new(separation, velocity, delta), new(Vector3.One * mass, Vector3.One), angular: false);
        }

        var torque = Vector3.Zero;
        AngularDynamics dynamicsA = default;
        AngularDynamics dynamicsB = default;
        if (applyAngularSpring)
        {
            var rotation = (inverse * frameB.Basis).GetEuler(EulerOrder.Zyx) - joint.AngularRest;
            var angularVelocity = inverse * (bodyB.AngularVelocity - bodyA.AngularVelocity);
            dynamicsA = GetAngularDynamics(joint.BodyA, delta);
            dynamicsB = GetAngularDynamics(joint.BodyB, delta);
            torque = frameA.Basis * SpringResponse(joint.Definition, new(rotation, angularVelocity, delta), AngularInertia(joint, frameA.Basis, dynamicsA, dynamicsB), angular: true);
        }

        if (!bodyA.Freeze)
        {
            if (!force.IsZeroApprox())
            {
                Vector3 reactionForce = -force;
                bodyA.ApplyForce(reactionForce, offsetA);
            }

            if (!torque.IsZeroApprox())
                ApplyAngularTorque(bodyA, -torque, dynamicsA);
        }
        if (!bodyB.Freeze)
        {
            if (!force.IsZeroApprox())
            {
                bodyB.ApplyForce(force, offsetB);
            }

            if (!torque.IsZeroApprox())
                ApplyAngularTorque(bodyB, torque, dynamicsB);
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

    private static void ApplyAngularTorque(RigidBody3D body, Vector3 torque, AngularDynamics dynamics)
    {
        if (dynamics.WeightedPivotOffset == Vector3.Zero)
        {
            body.ApplyTorque(torque);
            return;
        }

        // Together the force and torque preserve the spring's moment about the attachment.
        var angularAcceleration = dynamics.InverseInertia * torque;
        body.ApplyCentralForce(dynamics.WeightedPivotOffset.Cross(angularAcceleration));
        body.ApplyTorque(dynamics.CenterInertia * angularAcceleration);
    }

    private static AngularDynamics GetAngularDynamics(Body body, float step)
    {
        var rigidBody = body.RigidBody;
        if (rigidBody.Freeze)
            return default;

        var inverseCenter = rigidBody.GetInverseInertiaTensor();
        float angularRetention = Mathf.Max(0f, 1f - rigidBody.AngularDamp * step);
        if (body.FixedPivot is not { } pivot || pivot.IsZeroApprox() || rigidBody.AxisLockLinearX || rigidBody.AxisLockLinearY || rigidBody.AxisLockLinearZ)
            return new AngularDynamics(inverseCenter, default, Vector3.Zero, angularRetention);

        var lever = rigidBody.GlobalBasis * pivot;
        var crossX = lever.Cross(Vector3.Right);
        var crossY = lever.Cross(Vector3.Up);
        var crossZ = lever.Cross(Vector3.Back);
        float inertiaRatio = rigidBody.Mass * (crossX.Dot(inverseCenter * crossX) + crossY.Dot(inverseCenter * crossY) + crossZ.Dot(inverseCenter * crossZ));
        // Godot resolves the remainder when a long lever would make the projected response ill-conditioned.
        float pivotMass = rigidBody.Mass * Mathf.Min(1f, MaximumPivotInertiaRatio / inertiaRatio);
        var centerInertia = inverseCenter.Inverse();
        float radiusSquared = lever.LengthSquared();
        var pivotInertia = new Basis(
            centerInertia.X + (Vector3.Right * radiusSquared - lever * lever.X) * pivotMass,
            centerInertia.Y + (Vector3.Up * radiusSquared - lever * lever.Y) * pivotMass,
            centerInertia.Z + (Vector3.Back * radiusSquared - lever * lever.Z) * pivotMass);
        float linearRetention = Mathf.Max(0f, 1f - rigidBody.LinearDamp * step);

        return new AngularDynamics(pivotInertia.Inverse(), centerInertia, lever * pivotMass, Mathf.Min(angularRetention, linearRetention));
    }

    private static SpringInertia AngularInertia(Joint joint, Basis axes, AngularDynamics dynamicsA, AngularDynamics dynamicsB)
    {
        var definition = joint.Definition;
        for (int axisIndex = 0; axisIndex < AxisCount; axisIndex++)
        {
            if (definition.AngularLower[axisIndex] == definition.AngularUpper[axisIndex] || definition.AngularStiffness[axisIndex] <= 0)
                axes[axisIndex] = Vector3.Zero;
        }

        var axisProjection = axes.Transposed();
        var effectiveMass = Vector3.Zero;
        var retention = Vector3.One;
        for (int axisIndex = 0; axisIndex < AxisCount; axisIndex++)
        {
            var axis = axes[axisIndex];
            if (axis == Vector3.Zero)
                continue;

            var angularResponseA = axisProjection * (dynamicsA.InverseInertia * axis);
            var angularResponseB = axisProjection * (dynamicsB.InverseInertia * axis);
            // A body shares its inertia across connected springs and across their active axes.
            double inverseBudgetA = angularResponseA.Abs().Dot(Vector3.One) * joint.BodyA.TotalAngularStiffness;
            double inverseBudgetB = angularResponseB.Abs().Dot(Vector3.One) * joint.BodyB.TotalAngularStiffness;
            double inverseBudget = inverseBudgetA + inverseBudgetB;
            if (inverseBudget <= 0)
                continue;

            effectiveMass[axisIndex] = (float)(joint.MaximumAngularStiffness / inverseBudget);
            // The stable impulse bound scales with 1 + retention because Godot damps velocity before adding torque.
            double dampedInverseBudget = inverseBudgetA / (1d + dynamicsA.VelocityRetention) + inverseBudgetB / (1d + dynamicsB.VelocityRetention);
            retention[axisIndex] = (float)(inverseBudget / dampedInverseBudget - 1d);
        }

        return new SpringInertia(effectiveMass, retention);
    }

    private static Vector3 SpringResponse(BpsJoint joint, SpringMotion motion, SpringInertia inertia, bool angular)
    {
        var lower = angular ? joint.AngularLower : joint.LinearLower;
        var upper = angular ? joint.AngularUpper : joint.LinearUpper;
        var stiffness = angular ? joint.AngularStiffness : joint.LinearStiffness;
        var damping = angular ? joint.AngularDamping : joint.LinearDamping;
        // DEVIATION: AA2 applies springs in its constraint solver; Reborn applies forces and torques with a timestep-dependent stiffness bound. Reason: keep the Godot response stable without weakening ordinary angular springs.
        float stabilityScale = angular ? AngularSpringStabilityScale : LinearSpringStabilityScale;
        var response = Vector3.Zero;
        for (int axisIndex = 0; axisIndex < AxisCount; axisIndex++)
        {
            if (lower[axisIndex] == upper[axisIndex] || stiffness[axisIndex] <= 0)
                continue;

            float mass = inertia.EffectiveMass[axisIndex];
            float stiffnessLimit = mass * stabilityScale / (motion.Step * motion.Step);
            float rate = Mathf.Min(stiffness[axisIndex], stiffnessLimit);
            if (rate <= 0)
                continue;

            float dampingRatio = 2 * Mathf.Clamp(damping[axisIndex], 0, 1);
            float drag = angular
                ? (1f - Mathf.Exp(-dampingRatio * Mathf.Sqrt(rate / mass) * motion.Step)) * mass / motion.Step * inertia.VelocityRetention[axisIndex]
                : dampingRatio * Mathf.Sqrt(rate * mass);

            response[axisIndex] = -rate * motion.Displacement[axisIndex] - drag * motion.Speed[axisIndex];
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

        var parentPose = body.ParentBone >= 0 ? skeleton.GetBoneGlobalPose(body.ParentBone) : Transform3D.Identity;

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
                var parentLocalDisplacement = parentPose.AffineInverse() * rigid.Origin - body.ParentRestOrigin;
                rigid.Origin = parentPose * (body.ParentRestOrigin + Clamp(parentLocalDisplacement, body.Definition.PositionLower, body.Definition.PositionUpper));
            }
        }

        var pose = rigid * body.Definition.Local.AffineInverse();
        if (!IsConformal(parentPose.Basis))
        {
            // DEVIATION: original writes a scaled world matrix; now write local rotation and retain local scale. Reason: decomposing the sheared transform would accumulate scale down the chain.
            var localPose = parentPose.AffineInverse() * pose;
            skeleton.SetBonePoseRotation(body.Bone, localPose.Basis.GetRotationQuaternion());
            if (body.Definition.CopyTranslation)
                skeleton.SetBonePosePosition(body.Bone, localPose.Origin);

            return;
        }

        var scaleBasis = body.BoneRest.Basis;
        // Keep the slider's parent scale while physics supplies the bone's rotation.
        if (IsCreatorPreview)
            scaleBasis = parentPose.Basis * skeleton.GetBoneRest(body.Bone).Basis;

        var boneScale = scaleBasis.AxisLengths();
        pose.Basis *= Basis.FromScale(boneScale);
        if (!body.Definition.CopyTranslation)
        {
            pose.Origin = currentBonePose.Origin;
        }

        skeleton.SetBoneGlobalPose(body.Bone, pose);
    }

    private static bool IsConformal(Basis basis)
    {
        var x = basis.X;
        var y = basis.Y;
        var z = basis.Z;
        float xLengthSquared = x.LengthSquared();

        return Mathf.IsEqualApprox(xLengthSquared, y.LengthSquared()) && Mathf.IsEqualApprox(xLengthSquared, z.LengthSquared()) &&
            Mathf.IsZeroApprox(x.Dot(y)) && Mathf.IsZeroApprox(x.Dot(z)) && Mathf.IsZeroApprox(y.Dot(z));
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

}
