using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdSkirtCloth : Node
{
    private const float MetresPerUnit = 0.1f;
    private const float HalfThickness = 0.003f;
    private const float PanelMassKg = 0.06f;
    private const float HemAngularDamping = 4f;
    private const float FabricFriction = 0.15f;
    private const float InwardHemSwing = 0.5f;
    private const float OutwardHemSwing = 0.25f;
    private const float LooseHemDepth = 0.55f;
    private const float MaximumBandDepth = 0.95f;
    private const float MaximumOpening = 1.9f;
    private const int SweepBisections = 7;
    private const uint BodyLayer = 1;
    private const uint FabricLayer = 2;

    private sealed record Collider(int Bone, Transform3D Offset, Shape3D Shape)
    {
        internal Rid Body;
    }

    private sealed record Panel(int Bone, int Anchor, Transform3D Rest, Vector3 Radial)
    {
        internal Vector3 SurfaceCenter;
        internal Basis InverseAnchorRest;
        internal Basis PreviousHemBasis;
        internal Vector3 HingeAxis => Vector3.Down.Cross(Radial);
        internal Rid Body, Pin, Joint;
        internal Band[] Bands = [];
    }

    private sealed record Band(int Bone, int Parent, Transform3D Rest, Shape3D Shape, Vector3 Center)
    {
        internal readonly Vector3 Pivot = Rest.Origin * MetresPerUnit;
        internal readonly Vector3 Offset = Center - Rest.Origin * MetresPerUnit;
        internal readonly float SweepDistance = (Center - Rest.Origin * MetresPerUnit).Length() * 3f;
        internal readonly float ContactTolerance = Mathf.Atan2(HalfThickness, (Center - Rest.Origin * MetresPerUnit).Length());
        internal Rid Query;
        internal required Shape3D SeamShape;
        internal Rid SeamQuery;
        internal float BendLimit = Mathf.Pi;
        internal float LastOpening;
    }

    private readonly record struct Sweep(Basis Heading, Vector3 Axis, Vector3 Radial, Vector3 Origin);
    private enum PlaybackStep { Bind, Scrub, Seek, Play }

    private Skeleton3D _rig = null!;
    private int _waist, _leftKnee, _rightKnee;
    private float _contactReach;
    private Panel[] _panels = [];
    private Collider[] _colliders = [];
    private World3D? _world;
    private readonly PhysicsTestMotionParameters3D _cast = new() { Margin = HalfThickness, RecoveryAsCollision = true };

    internal static MmdSkirtCloth? Create(CharacterRig rig, List<MeshInstance3D> meshes, BpsModel skirt, BpsModel body)
    {
        var skeleton = rig.Skeleton;
        var moving = new HashSet<int>();
        foreach (var link in skirt.Bodies)
            if (link.Writeback && link.Mass > 0 && link.MotionState != BpsMotionState.Kinematic && rig.Find(link.Name) is >= 0 and var bone)
                moving.Add(bone);

        int waist = -1;
        var roots = new List<int>();
        var center = Vector3.Zero;
        foreach (int bone in moving)
        {
            int anchor = skeleton.GetBoneParent(bone);
            if (moving.Contains(anchor))
                continue;
            int parent = anchor >= 0 ? skeleton.GetBoneParent(anchor) : -1;
            if (parent < 0 || (waist >= 0 && parent != waist))
                return null;
            waist = parent;
            roots.Add(bone);
            center += skeleton.GetBoneGlobalRest(bone).Origin;
        }
        if (roots.Count < 3)
            return null;

        center /= roots.Count;
        var panels = new Panel[roots.Count];
        for (int index = 0; index < roots.Count; index++)
        {
            int bone = roots[index];
            var rest = skeleton.GetBoneGlobalRest(bone);
            var radial = rest.Origin - center;
            radial.Y = 0;
            if (radial.IsZeroApprox())
                return null;
            int anchor = skeleton.GetBoneParent(bone);
            panels[index] = new(bone, anchor, rest, radial.Normalized()) { InverseAnchorRest = skeleton.GetBoneGlobalRest(anchor).Basis.Inverse() };
        }
        if (!FitPanels(skeleton, meshes, moving, panels))
            return null;

        var colliders = new List<Collider>();
        float blendWidth = panels.Average(panel => ((panel.SurfaceCenter / MetresPerUnit - center) * new Vector3(1, 0, 1)).Length()) * MetresPerUnit * Mathf.Sin(Mathf.Pi / panels.Length);
        int leftHip = rig.Find("a01_J_UplegL_010");
        int rightHip = rig.Find("a01_J_UplegR_010");
        int leftKnee = rig.Find("a01_J_LegL_01");
        int rightKnee = rig.Find("a01_J_LegR_01");
        if (leftKnee < 0 || rightKnee < 0)
            return null;
        foreach (var definition in body.Bodies)
        {
            int bone = rig.Find(definition.Name);
            if (bone < 0 || (definition.Mass > 0 && definition.MotionState != BpsMotionState.Kinematic))
                continue;
            int limb = bone;
            while (limb >= 0 && limb != leftHip && limb != rightHip)
                limb = skeleton.GetBoneParent(limb);
            if (limb < 0)
                continue;
            if (!skirt.Bodies.Any(link => link.Writeback && link.Mass > 0 && (link.CollidesWith & definition.Group) != 0 && (definition.CollidesWith & link.Group) != 0))
                continue;

            var scale = definition.ScaleShape ? skeleton.GetBoneGlobalRest(bone).Basis.AxisLengths() : Vector3.One;
            var dimensions = definition.Size.Abs() * scale * MetresPerUnit;
            float radius = definition.Radius * MetresPerUnit * Mathf.Max(scale.X, scale.Z) + blendWidth;
            Shape3D? shape = definition.Shape switch
            {
                BpsShape.Capsule when definition.Radius > 0 => new CapsuleShape3D { Radius = radius, Height = dimensions.Y + 2f * radius },
                BpsShape.Sphere when definition.Radius > 0 => new SphereShape3D { Radius = definition.Radius * MetresPerUnit * scale[(int)scale.MaxAxisIndex()] + blendWidth },
                BpsShape.Box when dimensions.X > 0 && dimensions.Y > 0 && dimensions.Z > 0 => new BoxShape3D { Size = dimensions * 2f },
                _ => null
            };
            if (shape is not null)
                colliders.Add(new(bone, definition.Local, shape));
        }
        if (colliders.Count == 0)
            return null;

        float bendRadius = colliders.Select(static collider => collider.Shape is CapsuleShape3D capsule ? capsule.Radius : 0f).Max();
        if (bendRadius > 0f)
            foreach (var panel in panels)
                for (int i = 1; i < panel.Bands.Length; i++)
                    panel.Bands[i].BendLimit = 2f * Mathf.Asin(Mathf.Min(1f, panel.Bands[i].Pivot.DistanceTo(panel.Bands[i - 1].Pivot) / (2f * bendRadius)));
        MmdSkirtWeights.Apply(meshes, rig, skirt);
        return new() { Name = "MmdSkirtCloth", _rig = skeleton, _waist = waist, _leftKnee = leftKnee, _rightKnee = rightKnee, _contactReach = Mathf.Max(HalfThickness, bendRadius) * 2f / MetresPerUnit, _panels = panels, _colliders = colliders.ToArray() };
    }

    public override void _Ready()
    {
        _world = new World3D();
        foreach (var collider in _colliders)
            collider.Body = MakeBody(collider.Shape, PhysicsServer3D.BodyMode.Static, BodyLayer, FabricLayer);
        foreach (var panel in _panels)
        {
            foreach (var band in panel.Bands)
            {
                band.Query = MakeBody(band.Shape, PhysicsServer3D.BodyMode.Kinematic, 0, BodyLayer);
                band.SeamQuery = MakeBody(band.SeamShape, PhysicsServer3D.BodyMode.Kinematic, 0, BodyLayer);
            }
            panel.Pin = MakeBody(null, PhysicsServer3D.BodyMode.Kinematic, 0, 0);
            var hem = panel.Bands[^1];
            panel.Body = MakeBody(hem.Shape, PhysicsServer3D.BodyMode.Rigid, FabricLayer, BodyLayer);
            PhysicsServer3D.BodySetParam(panel.Body, PhysicsServer3D.BodyParameter.Mass, PanelMassKg);
            PhysicsServer3D.BodySetParam(panel.Body, PhysicsServer3D.BodyParameter.AngularDamp, HemAngularDamping);
            PhysicsServer3D.BodySetParam(panel.Body, PhysicsServer3D.BodyParameter.Friction, FabricFriction);
            var axes = new Basis(Vector3.Down, panel.Radial, panel.HingeAxis);
            panel.Joint = PhysicsServer3D.JointCreate();
            PhysicsServer3D.JointMakeHinge(panel.Joint, panel.Pin, new(axes, hem.Pivot), panel.Body, new(axes, -hem.Offset));
            PhysicsServer3D.HingeJointSetFlag(panel.Joint, PhysicsServer3D.HingeJointFlag.UseLimit, true);
            PhysicsServer3D.HingeJointSetParam(panel.Joint, PhysicsServer3D.HingeJointParam.LimitLower, -InwardHemSwing);
            PhysicsServer3D.HingeJointSetParam(panel.Joint, PhysicsServer3D.HingeJointParam.LimitUpper, OutwardHemSwing);
        }
        Advance(PlaybackStep.Bind);
        SetRunning(false);
    }

    private Rid MakeBody(Shape3D? shape, PhysicsServer3D.BodyMode mode, uint layer, uint mask)
    {
        var body = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(body, mode);
        PhysicsServer3D.BodySetCollisionLayer(body, layer);
        PhysicsServer3D.BodySetCollisionMask(body, mask);
        if (shape is not null)
            PhysicsServer3D.BodyAddShape(body, shape.GetRid());
        PhysicsServer3D.BodySetSpace(body, _world!.Space);

        return body;
    }

    internal void SetRunning(bool running)
    {
        if (_world is not null)
            PhysicsServer3D.SpaceSetActive(_world.Space, running);
        SetPhysicsProcess(running);
    }

    internal void ResetPose(bool resetSimulation)
    {
        if (_world is not null)
            Advance(resetSimulation ? PlaybackStep.Seek : PlaybackStep.Scrub);
    }

    internal void FinishPlayback()
    {
        if (_world is not null)
            Advance(PlaybackStep.Play);
    }

    public override void _PhysicsProcess(double delta)
    {
        Advance(PlaybackStep.Play);
    }

    private void Advance(PlaybackStep step)
    {
        var center = _rig.GetBoneGlobalPose(_waist).Origin;
        float kneeHeight = Mathf.Max(_rig.GetBoneGlobalPose(_leftKnee).Origin.Y, _rig.GetBoneGlobalPose(_rightKnee).Origin.Y);
        foreach (var collider in _colliders)
        {
            var pose = (_rig.GetBoneGlobalPose(collider.Bone).Orthonormalized() * collider.Offset).Orthonormalized();
            pose.Origin = (pose.Origin - center) * MetresPerUnit;
            PhysicsServer3D.BodySetState(collider.Body, PhysicsServer3D.BodyState.Transform, pose);
        }
        foreach (var panel in _panels)
        {
            var waist = _rig.GetBoneGlobalPose(panel.Anchor).Basis * panel.InverseAnchorRest;
            var forward = waist * panel.Radial;
            forward.Y = 0;
            float yaw = forward.IsZeroApprox() ? 0f : panel.Radial.SignedAngleTo(forward.Normalized(), Vector3.Up);
            var heading = new Basis(Vector3.Up, yaw);
            // A raised knee can touch the fabric all the way to the sewn edge.
            float seamContact = 1f - Mathf.SmoothStep(0f, _contactReach, _rig.GetBoneGlobalPose(panel.Bone).Origin.Y - kneeHeight);
            float previousOpening = 0f;
            foreach (var band in panel.Bands)
            {
                var pivot = (_rig.GetBoneGlobalPose(band.Bone).Origin - center) * MetresPerUnit;
                var sweep = new Sweep(heading, panel.HingeAxis, panel.Radial, pivot);
                if (step is PlaybackStep.Seek or PlaybackStep.Scrub)
                    band.LastOpening = 0f;
                float opening = 0f;
                if (step != PlaybackStep.Bind)
                {
                    opening = FindOpening(band, sweep, seamContact >= 1f ? band.SeamQuery : band.Query);
                    if (seamContact is > 0f and < 1f)
                        opening = Mathf.Lerp(opening, FindOpening(band, sweep, band.SeamQuery), seamContact);
                }
                // A rounded leg supports more than one link. Bound the downward bend by the arc between consecutive joints.
                opening = Mathf.Max(opening, previousOpening - band.BendLimit);
                previousOpening = opening;
                var basis = heading * new Basis(sweep.Axis, opening);
                if (ReferenceEquals(band, panel.Bands[^1]))
                    basis = SimulateHem(panel, new(basis, pivot - basis * band.Pivot), step);
                if (step != PlaybackStep.Bind)
                {
                    var parent = _rig.GetBoneGlobalPose(band.Parent);
                    var localRotation = parent.Basis.Inverse() * basis * band.Rest.Basis;
                    _rig.SetBonePoseRotation(band.Bone, localRotation.Orthonormalized().GetRotationQuaternion());
                }
            }
        }
    }

    private float FindOpening(Band band, Sweep sweep, Rid query)
    {
        if (!Blocked(band, sweep, query, 0f))
        {
            band.LastOpening = 0f;
            return 0f;
        }

        float low = 0f, high = MaximumOpening;
        if (band.LastOpening > 0f)
        {
            const float near = MaximumOpening / 16f;
            float previousLow = Mathf.Max(0f, band.LastOpening - near);
            float previousHigh = Mathf.Min(MaximumOpening, band.LastOpening + near);
            if (Blocked(band, sweep, query, previousLow))
                low = previousLow;
            if (!Blocked(band, sweep, query, previousHigh))
                high = previousHigh;
        }
        for (int iteration = 0; iteration < SweepBisections && high - low > MaximumOpening / (1 << SweepBisections); iteration++)
        {
            float angle = (low + high) * 0.5f;
            if (Blocked(band, sweep, query, angle))
                low = angle;
            else
                high = angle;
        }
        band.LastOpening = high;

        return Mathf.Min(MaximumOpening, high + band.ContactTolerance);
    }

    private bool Blocked(Band band, Sweep sweep, Rid query, float angle)
    {
        var basis = sweep.Heading * new Basis(sweep.Axis, angle);
        // Sweep from outside so a seek can recover even when the knee has already crossed the dress.
        var travel = basis * sweep.Radial * band.SweepDistance;
        _cast.From = new(basis, sweep.Origin + basis * band.Offset + travel);
        _cast.Motion = -travel;

        return PhysicsServer3D.BodyTestMotion(query, _cast);
    }

    private static Basis SimulateHem(Panel panel, Transform3D anchor, PlaybackStep step)
    {
        var hem = panel.Bands[^1];
        float swing = 0f;
        switch (step)
        {
            case PlaybackStep.Bind:
            case PlaybackStep.Seek:
                // Teleport both joint ends. A moving kinematic pin otherwise turns a timeline jump into a one-tick impact.
                PhysicsServer3D.BodySetMode(panel.Pin, PhysicsServer3D.BodyMode.Static);
                PhysicsServer3D.BodySetState(panel.Pin, PhysicsServer3D.BodyState.Transform, anchor);
                PhysicsServer3D.BodySetMode(panel.Pin, PhysicsServer3D.BodyMode.Kinematic);
                PhysicsServer3D.BodySetState(panel.Pin, PhysicsServer3D.BodyState.Transform, anchor);
                PhysicsServer3D.BodySetState(panel.Body, PhysicsServer3D.BodyState.Transform, new Transform3D(anchor.Basis, anchor * hem.Center));
                PhysicsServer3D.BodySetState(panel.Body, PhysicsServer3D.BodyState.LinearVelocity, Vector3.Zero);
                PhysicsServer3D.BodySetState(panel.Body, PhysicsServer3D.BodyState.AngularVelocity, Vector3.Zero);
                PhysicsServer3D.BodySetState(panel.Body, PhysicsServer3D.BodyState.Sleeping, false);
                break;
            case PlaybackStep.Play:
                PhysicsServer3D.BodySetState(panel.Pin, PhysicsServer3D.BodyState.Transform, anchor);
                var body = PhysicsServer3D.BodyGetState(panel.Body, PhysicsServer3D.BodyState.Transform).AsTransform3D();
                var local = panel.PreviousHemBasis.Transposed() * body.Basis;
                swing = Mathf.Clamp(Vector3.Down.SignedAngleTo(local * Vector3.Down, panel.HingeAxis), -InwardHemSwing, OutwardHemSwing);
                break;
            case PlaybackStep.Scrub:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(step));
        }
        panel.PreviousHemBasis = anchor.Basis;

        return anchor.Basis * new Basis(panel.HingeAxis, swing);
    }

    public override void _ExitTree()
    {
        foreach (var panel in _panels)
        {
            PhysicsServer3D.FreeRid(panel.Joint);
            foreach (var band in panel.Bands)
            {
                PhysicsServer3D.FreeRid(band.Query);
                PhysicsServer3D.FreeRid(band.SeamQuery);
            }
            PhysicsServer3D.FreeRid(panel.Pin);
            PhysicsServer3D.FreeRid(panel.Body);
        }
        foreach (var collider in _colliders)
            PhysicsServer3D.FreeRid(collider.Body);
        _world?.Dispose();
        _world = null;
    }
}
