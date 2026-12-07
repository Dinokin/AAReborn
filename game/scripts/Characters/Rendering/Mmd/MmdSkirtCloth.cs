using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdSkirtCloth : Node
{
    private const float ReturnRate = 28f;
    private const float Drag = 0.8f;
    private const float SupportBlendSeconds = 0.35f;

    private readonly record struct Guide(int Spring, Quaternion Rest, float Depth);
    private sealed record Anchor(int Source, int Spring, Vector3 Outward, float LeftWeight, Guide[] Guides);
    private readonly record struct Thigh(int Hip, int Knee, Vector3 Axis);
    private readonly record struct Joint(int Source, int Spring, Quaternion Reference, Quaternion Authored);
    private readonly record struct Chain(int Root, int Tip);
    private readonly record struct Contact(int Source, Transform3D Offset, SpringBoneCollision3D Collider);

    // Godot spring bones require an unscaled skeleton. Keep card proportions in the fitted joint positions.
    private readonly Skeleton3D _springs = new() { ModifierCallbackModeProcess = Skeleton3D.ModifierCallbackModeProcessEnum.Manual };
    private readonly SpringBoneSimulator3D _simulator = new() { MutableBoneAxes = false };
    private readonly List<Anchor> _anchors = [];
    private readonly List<Joint> _joints = [];
    private readonly List<Chain> _chains = [];
    private readonly List<Contact> _contacts = [];
    private readonly Dictionary<int, float> _tipRadii = [];
    private Skeleton3D _rig = null!;
    private readonly RayCast3D _supportRay = new() { Enabled = false, TopLevel = true, ExcludeParent = false };
    private readonly List<SpringBoneCollisionPlane3D> _supports = [];
    private float[] _initialPenetration = [];
    private float _supportElapsed;
    internal uint StageCollisionMask { get; set; }
    private int _waist;
    private Thigh _left, _right;
    private Quaternion _waistRest;

    internal static MmdSkirtCloth? Create(CharacterRig rig, List<MeshInstance3D> meshes, BpsModel skirt, BpsModel body)
    {
        var moving = new Dictionary<int, BpsBody>();
        foreach (var link in skirt.Bodies)
            if (link.Writeback && link.Mass > 0 && link.MotionState != BpsMotionState.Kinematic && rig.Find(link.Name) is >= 0 and var bone)
                moving.TryAdd(bone, link);

        var skeleton = rig.Skeleton;
        var paths = new List<List<int>>();
        foreach (int root in moving.Keys)
        {
            int parent = skeleton.GetBoneParent(root);
            if (parent < 0 || moving.ContainsKey(parent))
                continue;

            List<int> path = [root];
            for (int joint = root; ;)
            {
                var children = skeleton.GetBoneChildren(joint);
                int next = -1;
                foreach (int child in children)
                {
                    if (!moving.ContainsKey(child))
                        continue;
                    if (next >= 0)
                        return null;
                    next = child;
                }
                if (next < 0)
                {
                    if (children.Length == 1)
                        path.Add(children[0]);
                    break;
                }
                path.Add(next);
                joint = next;
            }
            if (path.Count < 2)
                return null;
            paths.Add(path);
        }
        if (paths.Count == 0)
            return null;

        var cloth = new MmdSkirtCloth { Name = "MmdSkirtCloth", _rig = skeleton };
        cloth.AddChild(cloth._springs);
        cloth._springs.AddChild(cloth._simulator);
        cloth._waist = skeleton.GetBoneParent(skeleton.GetBoneParent(paths[0][0]));
        if (cloth._waist < 0 || !cloth.BindThighs(rig))
        {
            cloth.Free();
            return null;
        }
        foreach (var path in paths)
            cloth.AddChain(path, moving);
        cloth._simulator.SettingCount = paths.Count;
        cloth.AddLegContacts(rig, body, moving);
        cloth.BindFabric(meshes);
        if (cloth._cloth.Count == 0)
        {
            cloth.Free();
            return null;
        }

        return cloth;
    }

    private bool BindThighs(CharacterRig rig)
    {
        int left = rig.Find("a01_J_UplegL_010");
        int right = rig.Find("a01_J_UplegR_010");
        int leftKnee = rig.Find("a01_J_LegL_01");
        int rightKnee = rig.Find("a01_J_LegR_01");
        if (left < 0 || right < 0 || leftKnee < 0 || rightKnee < 0)
            return false;
        var hip = _rig.GetBoneGlobalPose(left).Origin;
        if (hip.IsEqualApprox(_rig.GetBoneGlobalPose(right).Origin) || hip.IsEqualApprox(_rig.GetBoneGlobalPose(leftKnee).Origin) || _rig.GetBoneGlobalPose(right).Origin.IsEqualApprox(_rig.GetBoneGlobalPose(rightKnee).Origin))
            return false;

        _waistRest = _rig.GetBoneGlobalPose(_waist).Basis.Orthonormalized().GetRotationQuaternion();
        var basis = new Basis(_waistRest.Inverse());
        _left = new(left, leftKnee, ThighAxis(left, leftKnee, basis));
        _right = new(right, rightKnee, ThighAxis(right, rightKnee, basis));
        return true;
    }

    private Vector3 ThighAxis(int hip, int knee, Basis waistInverse)
    {
        return (waistInverse * (_rig.GetBoneGlobalPose(knee).Origin - _rig.GetBoneGlobalPose(hip).Origin)).Normalized();
    }

    private void AddChain(List<int> path, Dictionary<int, BpsBody> moving)
    {
        int anchor = _rig.GetBoneParent(path[0]);
        int parent = _springs.GetBoneCount();
        var previous = _rig.GetBoneGlobalPose(anchor).Orthonormalized();
        var right = _rig.GetBoneGlobalPose(_right.Hip).Origin;
        var across = _rig.GetBoneGlobalPose(_left.Hip).Origin - right;
        float leftWeight = Mathf.Clamp((_rig.GetBoneGlobalPose(path[0]).Origin - right).Dot(across) / across.LengthSquared(), 0f, 1f);
        var center = _rig.GetBoneGlobalPose(_waist).Origin;
        var outward = _rig.GetBoneGlobalPose(path[0]).Origin - center;
        outward.Y = 0f;
        var guides = new Guide[path.Count - 1];
        _anchors.Add(new(anchor, parent, outward.Normalized(), leftWeight, guides));
        float depth = 0f;
        // Branches can share a physical attachment, so each spring gets its own anchor.
        _springs.AddBone($"Anchor{path[0]}");
        _springs.SetBoneRest(parent, previous);
        _springs.SetBonePose(parent, previous);
        int root = parent + 1;
        foreach (int source in path)
        {
            var fitted = _rig.GetBoneGlobalPose(source).Orthonormalized();
            var local = previous.AffineInverse() * fitted;
            int joint = _springs.GetBoneCount();
            _springs.AddBone(_rig.GetBoneName(source));
            _springs.SetBoneParent(joint, parent);
            _springs.SetBoneRest(joint, local);
            _springs.SetBonePose(joint, local);
            if (moving.TryGetValue(source, out var shape))
            {
                var scale = shape.ScaleShape ? _rig.GetBoneGlobalPose(source).Basis.AxisLengths() : Vector3.One;
                _tipRadii.Add(joint, shape.Radius * Mathf.Max(scale.X, scale.Z));
            }
            if (source != path[^1])
            {
                _joints.Add(new(source, joint, local.Basis.GetRotationQuaternion().Inverse(), _rig.GetBonePoseRotation(source)));
                if (joint > root)
                    depth += local.Origin.Length();
                guides[joint - root] = new(joint, fitted.Basis.GetRotationQuaternion(), depth);
            }
            previous = fitted;
            parent = joint;
        }
        _chains.Add(new(root, parent));
    }

    private void AddLegContacts(CharacterRig rig, BpsModel body, Dictionary<int, BpsBody> moving)
    {
        int left = rig.Find("a01_J_UplegL_010");
        int right = rig.Find("a01_J_UplegR_010");
        foreach (var shape in body.Bodies)
        {
            int source = rig.Find(shape.Name);
            if (source < 0 || shape.Radius <= 0f || (shape.Mass > 0 && shape.MotionState != BpsMotionState.Kinematic))
                continue;
            int ancestor = source;
            while (ancestor >= 0 && ancestor != left && ancestor != right)
                ancestor = _rig.GetBoneParent(ancestor);
            if (ancestor < 0 || !moving.Values.Any(link => (link.CollidesWith & shape.Group) != 0 && (shape.CollidesWith & link.Group) != 0))
                continue;

            var bone = _rig.GetBoneGlobalPose(source);
            var scale = shape.ScaleShape ? bone.Basis.AxisLengths() : Vector3.One;
            float radius = shape.Radius * (shape.Shape == BpsShape.Sphere ? scale[(int)scale.MaxAxisIndex()] : Mathf.Max(scale.X, scale.Z));
            float halfAxis = shape.Shape == BpsShape.Capsule ? Mathf.Abs(shape.Size.Y) * scale.Y * 0.5f : 0f;
            var pose = bone.Orthonormalized() * shape.Local.Orthonormalized();
            // Bones can sit inside the visible cloth. Preserve the clearance of the authored standing pose.
            var inverse = pose.AffineInverse();
            foreach (var chain in _chains)
                for (int tip = chain.Root + 1; tip <= chain.Tip; tip++)
                {
                    var point = inverse * _springs.GetBoneGlobalRest(tip).Origin;
                    point.Y -= Mathf.Clamp(point.Y, -halfAxis, halfAxis);
                    radius = Mathf.Min(radius, point.Length());
                }
            SpringBoneCollision3D? collider = shape.Shape switch
            {
                BpsShape.Capsule => new SpringBoneCollisionCapsule3D { Radius = radius, Height = 2f * (halfAxis + radius) },
                BpsShape.Sphere => new SpringBoneCollisionSphere3D { Radius = radius },
                _ => null
            };
            if (collider is null)
                continue;
            _simulator.AddChild(collider);
            collider.Transform = pose;
            _contacts.Add(new(source, shape.Local.Orthonormalized(), collider));
            foreach (var chain in _chains)
                for (int tip = chain.Root + 1; tip <= chain.Tip; tip++)
                {
                    var point = inverse * _springs.GetBoneGlobalRest(tip).Origin;
                    point.Y -= Mathf.Clamp(point.Y, -halfAxis, halfAxis);
                    if (_tipRadii.TryGetValue(tip, out float clothRadius))
                        _tipRadii[tip] = Mathf.Clamp(point.Length() - radius, 0f, clothRadius);
                }
        }
    }

    public override void _Ready()
    {
        AddChild(_supportRay);
        _initialPenetration = new float[_chains.Count];
        for (int index = 0; index < _chains.Count; index++)
        {
            var chain = _chains[index];
            _simulator.SetRootBone(index, chain.Root);
            _simulator.SetEndBone(index, chain.Tip);
            _simulator.SetIndividualConfig(index, true);
            for (int tip = chain.Root + 1; tip <= chain.Tip; tip++)
            {
                int joint = tip - chain.Root - 1;
                _simulator.SetJointDrag(index, joint, Drag);
                _simulator.SetJointGravity(index, joint, 0f);
                _simulator.SetJointStiffness(index, joint, ReturnRate * _springs.GetBoneRest(tip).Origin.Length());
                _simulator.SetJointRadius(index, joint, _tipRadii.GetValueOrDefault(tip));
            }
        }
        for (int index = 0; index < _chains.Count; index++)
        {
            var support = new SpringBoneCollisionPlane3D();
            _simulator.AddChild(support);
            _supports.Add(support);
            _simulator.SetEnableAllChildCollisions(index, false);
            _simulator.SetCollisionCount(index, _contacts.Count);
            for (int contact = 0; contact < _contacts.Count; contact++)
                _simulator.SetCollisionPath(index, contact, _simulator.GetPathTo(_contacts[contact].Collider));
        }
        _simulator.ModificationProcessed += ApplyRotations;
        SetPhysicsProcess(false);
    }

    internal void SetRunning(bool running)
    {
        SetPhysicsProcess(running);
    }

    internal void ResetPose()
    {
        _supportElapsed = 0f;
        for (int index = 0; index < _supports.Count; index++)
            if (_simulator.GetCollisionCount(index) > _contacts.Count)
                _simulator.SetCollisionCount(index, _contacts.Count);
        _contactStep = 0f;
        UpdateAttachments();
        ApplyRotations();
        _simulator.Reset();
        _springs.Advance(0);
    }

    internal void FinishPlayback()
    {
        _PhysicsProcess(GetPhysicsProcessDeltaTime());
    }

    public override void _PhysicsProcess(double delta)
    {
        _contactStep = (float)delta;
        UpdateAttachments();
        if (StageCollisionMask != 0)
        {
            SampleStageContacts();
            if (_supportElapsed < SupportBlendSeconds)
                _supportElapsed = Mathf.Min(SupportBlendSeconds, _supportElapsed + (float)delta);
        }
        _springs.Advance(delta);
    }

    private void UpdateAttachments()
    {
        var waist = _rig.GetBoneGlobalPose(_waist).Orthonormalized();
        var inverse = waist.Basis.Transposed();
        var left = new Quaternion(_left.Axis, ThighAxis(_left.Hip, _left.Knee, inverse));
        var right = new Quaternion(_right.Axis, ThighAxis(_right.Hip, _right.Knee, inverse));
        var leftKnee = _rig.GetBoneGlobalPose(_left.Knee).Origin;
        var rightKnee = _rig.GetBoneGlobalPose(_right.Knee).Origin;
        foreach (var anchor in _anchors)
        {
            var pose = _rig.GetBoneGlobalPose(anchor.Source).Orthonormalized();
            var support = rightKnee.Lerp(leftKnee, anchor.LeftWeight);
            float reach = pose.Origin.DistanceTo(support);
            pose.Origin -= waist.Origin;
            _springs.SetBonePose(anchor.Spring, pose);
            // A leg can already be outside the skirt on a seek. Carry the uncut garment around the thighs before resolving local contact.
            var swing = _waistRest * right.Slerp(left, anchor.LeftWeight) * _waistRest.Inverse();
            var anchorRest = _springs.GetBoneRest(anchor.Spring).Basis.GetRotationQuaternion();
            var previous = pose.Basis.GetRotationQuaternion();
            var carried = previous * anchorRest.Inverse();
            var hanging = new Quaternion(carried * Vector3.Up, Vector3.Up) * carried;
            var lifted = carried * swing;
            var direction = hanging.Inverse() * (lifted * Vector3.Down);
            float lift = Mathf.Clamp(1f + direction.Y, 0f, 1f);
            direction.Y = 0f;
            float supported = Mathf.SmoothStep(-0.5f, 0.75f, anchor.Outward.Dot(direction.Normalized()));
            foreach (var guide in anchor.Guides)
            {
                float pastKnee = Mathf.SmoothStep(reach * 0.45f, Mathf.Max(0.001f, reach), guide.Depth);
                var desired = hanging.Slerp(lifted, lift * supported * (1f - pastKnee)) * guide.Rest;
                _springs.SetBonePoseRotation(guide.Spring, (previous.Inverse() * desired).Normalized());
                previous = desired;
            }
        }
        foreach (var contact in _contacts)
        {
            var pose = _rig.GetBoneGlobalPose(contact.Source).Orthonormalized() * contact.Offset;
            pose.Origin -= waist.Origin;
            contact.Collider.Transform = pose;
        }
        if (_legFaces.Length != 0)
            PoseLegSurface();
    }

    private void SampleStageContacts()
    {
        var world = _rig.GlobalTransform;
        var inverse = world.AffineInverse();
        var waist = _rig.GetBoneGlobalPose(_waist).Origin;
        var waistWorld = world * waist;
        float margin = world.Basis.Y.Length() * _rowHeight;
        _supportRay.CollisionMask = StageCollisionMask;
        float initialWeight = _supportElapsed < SupportBlendSeconds ? 1f - Mathf.SmoothStep(0f, SupportBlendSeconds, _supportElapsed) : 0f;
        for (int index = 0; index < _chains.Count; index++)
        {
            var chain = _chains[index];
            var localTip = _springs.GetBoneGlobalPose(chain.Tip).Origin;
            var tip = world * (waist + localTip);
            float startHeight = Mathf.Max(waistWorld.Y, tip.Y) + margin;
            _supportRay.GlobalPosition = new(tip.X, startHeight, tip.Z);
            _supportRay.TargetPosition = Vector3.Down * (startHeight - tip.Y + margin);
            _supportRay.ForceRaycastUpdate();
            bool connected = _simulator.GetCollisionCount(index) > _contacts.Count;
            if (!_supportRay.IsColliding())
            {
                if (initialWeight > 0f)
                    _initialPenetration[index] = 0f;
                if (connected)
                    _simulator.SetCollisionCount(index, _contacts.Count);
                continue;
            }
            var normal = (world.Basis.Transposed() * _supportRay.GetCollisionNormal()).Normalized();
            var support = _supports[index];
            var point = inverse * _supportRay.GetCollisionPoint() - waist;
            // A seek can start with cloth inside the deck. Introduce that penetration smoothly to avoid a large first-tick impulse.
            if (initialWeight > 0f)
            {
                if (_supportElapsed == 0f)
                    _initialPenetration[index] = Mathf.Max(0f, normal.Dot(point - localTip));
                point -= normal * (_initialPenetration[index] * initialWeight);
            }
            support.Transform = new(new Basis(new Quaternion(Vector3.Up, normal)), point);
            if (!connected)
            {
                _simulator.SetCollisionCount(index, _contacts.Count + 1);
                _simulator.SetCollisionPath(index, _contacts.Count, _simulator.GetPathTo(support));
            }
        }
    }

    private void ApplyRotations()
    {
        foreach (var joint in _joints)
            _rig.SetBonePoseRotation(joint.Source, (joint.Authored * joint.Reference * _springs.GetBonePoseRotation(joint.Spring)).Normalized());
        UpdateSurfaceContact(false);
    }
}
