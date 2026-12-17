using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;
using Array = Godot.Collections.Array;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed class MmdHairTorsoContact
{
    private const float ContactRate = 14f;
    private const float ClearanceRatio = 0.21f;
    private const float SampleSpacingRatio = 0.25f;
    private const float BendLengthRatio = 1.6f;
    private const float MaximumShiftRatio = 1.0f;
    private const float MinimumResponseWeight = 0.25f;
    private const int WeightCount = 4;
    private readonly CharacterSkeleton _body;
    private readonly Capsule[] _capsules;
    private readonly Fit _fit;
    private readonly PosedCapsule[] _posed;

    private ulong _posedFrame = ulong.MaxValue;

    private MmdHairTorsoContact(CharacterSkeleton body, Capsule[] capsules, Fit fit)
    {
        _body = body;
        _capsules = capsules;
        _posed = new PosedCapsule[capsules.Length];
        _fit = fit;
    }

    internal static MmdHairTorsoContact? Create(CharacterRig body, BpsModel carrier)
    {
        int neck = body.Find("a01_J_Neck_03");
        int shoulder = body.Find("a01_J_ArmL_01");

        if (neck < 0 || shoulder < 0)
            return null;

        CharacterSkeleton rig = body.Skeleton;
        Vector3 collar = rig.GetBoneGlobalRest(neck).Origin;
        float neckToShoulder = Mathf.Abs(rig.GetBoneGlobalRest(shoulder).Origin.X - collar.X);

        if (neckToShoulder <= Mathf.Epsilon)
            return null;

        var capsules = new List<Capsule>();

        foreach (BpsBody shape in carrier.Bodies)
        {
            if (!shape.Name.Contains("_Spin", StringComparison.Ordinal) && !shape.Name.Contains("_Kosi", StringComparison.Ordinal) && !shape.Name.Contains("_Mune", StringComparison.Ordinal))
                continue;

            int bone = body.Find(shape.Name);

            if (bone < 0 || (shape.Mass > 0 && shape.MotionState != BpsMotionState.Kinematic))
                continue;

            Transform3D rest = rig.GetBoneGlobalRest(bone);

            if (!rest.IsFinite() || Mathf.IsZeroApprox(rest.Basis.Determinant()))
                continue;

            Transform3D rigid = rest.Orthonormalized() * shape.Local.Orthonormalized();
            Vector3 scale = shape.ScaleShape ? rest.Basis.AxisLengths() : Vector3.One;
            float radius = shape.Radius * Mathf.Max(scale.X, scale.Z);
            var halfLength = 0f;

            switch (shape.Shape)
            {
                case BpsShape.Sphere:
                    radius = shape.Radius * Mathf.Max(scale.X, Mathf.Max(scale.Y, scale.Z));

                    break;
                case BpsShape.Capsule:
                    halfLength = Mathf.Abs(shape.Size.Y) * scale.Y * 0.5f;

                    break;
                case BpsShape.Box:
                    Vector3 size = shape.Size.Abs() * scale;
                    radius = Mathf.Min(size.X, size.Z);
                    halfLength = Mathf.Max(0f, size.Y - radius);

                    break;
                default:
                    continue;
            }

            Transform3D inverse = rest.AffineInverse();
            Vector3 axis = rigid.Basis.Y * halfLength;
            capsules.Add(new Capsule(bone, inverse * (rigid.Origin - axis), inverse * (rigid.Origin + axis), radius + neckToShoulder * ClearanceRatio));
        }

        if (capsules.Count == 0)
            return null;

        return new MmdHairTorsoContact(rig, capsules.ToArray(), new Fit(collar.Y, neckToShoulder));
    }

    internal Action<float, bool>? Bind(CharacterSkeleton rig, List<MeshInstance3D> meshes)
    {
        var locks = new List<HairLock>(meshes.Count);

        foreach (MeshInstance3D mesh in meshes)
        {
            if (mesh.Skin is { } skin && mesh.Mesh is ArrayMesh source && BindLock(mesh, rig, skin, source) is { } hair)
                locks.Add(hair);
        }

        return locks.Count == 0 ? null : Apply;

        void Apply(float delta, bool snap)
        {
            ulong frame = Engine.GetPhysicsFrames();

            if (_posedFrame != frame || snap)
            {
                PoseCapsules();
                _posedFrame = frame;
            }

            float response = snap ? 1f : 1f - Mathf.Exp(-ContactRate * delta);

            foreach (HairLock hair in locks)
                UpdateLock(hair, response);
        }
    }

    private HairLock? BindLock(MeshInstance3D instance, CharacterSkeleton rig, Skin skin, ArrayMesh source)
    {
        var bones = new int[skin.GetBindCount()];
        var binds = new Transform3D[bones.Length];
        var rest = new Transform3D[bones.Length];

        for (var i = 0; i < bones.Length; i++)
        {
            bones[i] = skin.GetBindBone(i);
            binds[i] = skin.GetBindPose(i);
            rest[i] = rig.GetBoneGlobalRest(bones[i]) * binds[i];
        }

        var samples = new List<Sample>();
        var occupied = new HashSet<Vector3I>();
        var surfaces = new List<Array>(source.GetSurfaceCount());
        float cell = _fit.NeckToShoulder * SampleSpacingRatio;

        try
        {
            for (var surface = 0; surface < source.GetSurfaceCount(); surface++)
            {
                Array arrays = source.SurfaceGetArrays(surface);
                surfaces.Add(arrays);
                Vector3[] vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                int[] influences = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
                float[] weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();

                if (influences.Length != vertices.Length * WeightCount)
                    return null;

                var slots = new int[influences.Length * 2];
                var split = new float[weights.Length * 2];

                for (var v = 0; v < vertices.Length; v++)
                {
                    int first = v * WeightCount;
                    Vector3 point = Vector3.Zero;

                    for (int w = first; w < first + WeightCount; w++)
                    {
                        if (weights[w] > 0f)
                            point += weights[w] * (rest[influences[w]] * vertices[v]);
                    }

                    float mobility = Mathf.SmoothStep(0f, _fit.NeckToShoulder * BendLengthRatio, _fit.CollarHeight - point.Y);

                    // DEVIATION: original BPS moves only its authored joints; MMD also bends root-weighted lengths so they can clear the body.
                    // Splitting each influence between a bone and its child preserves its original animation and scalp weight.
                    for (var offset = 0; offset < WeightCount; offset++)
                    {
                        int w = first + offset;
                        int originalSlot = 2 * first + offset;
                        slots[originalSlot] = influences[w];
                        slots[originalSlot + WeightCount] = influences[w] + bones.Length;
                        split[originalSlot] = weights[w] * (1f - mobility);
                        split[originalSlot + WeightCount] = weights[w] * mobility;
                    }

                    if (mobility > 0f && occupied.Add((Vector3I)(point / cell).Floor()))
                        samples.Add(new Sample(At(first), At(first + 1), At(first + 2), At(first + 3)) { Mobility = mobility });

                    Influence At(int w)
                    {
                        int slot = influences[w];

                        return new Influence(slot, binds[slot] * vertices[v], weights[w]);
                    }
                }

                arrays[(int)Mesh.ArrayType.Bones] = slots;
                arrays[(int)Mesh.ArrayType.Weights] = split;
            }

            if (samples.Count == 0)
                return null;

            var corrected = new ArrayMesh { BlendShapeMode = source.BlendShapeMode };

            for (var i = 0; i < source.GetBlendShapeCount(); i++)
                corrected.AddBlendShape(source.GetBlendShapeName(i));

            for (var i = 0; i < surfaces.Count; i++)
            {
                corrected.AddSurfaceFromArrays(source.SurfaceGetPrimitiveType(i), surfaces[i], source.SurfaceGetBlendShapeArrays(i), flags: Mesh.ArrayFormat.FlagUse8BoneWeights);
                corrected.SurfaceSetMaterial(i, source.SurfaceGetMaterial(i));
            }

            var contactBones = new int[bones.Length];
            var contactSkin = (Skin)skin.Duplicate();

            for (var i = 0; i < bones.Length; i++)
            {
                int bone = rig.GetBoneCount();
                rig.AddBone($"MmdHairTorsoContact{bone}");
                rig.SetBoneParent(bone, bones[i]);
                rig.SetBoneRest(bone, Transform3D.Identity);
                rig.SetBonePose(bone, Transform3D.Identity);
                contactBones[i] = bone;
                contactSkin.AddBind(bone, binds[i]);
            }

            instance.Mesh = corrected;
            CharacterSurface.Rebind(instance, contactSkin);

            return new HairLock(rig, bones, contactBones, samples.ToArray());
        }
        finally
        {
            foreach (Array arrays in surfaces)
                arrays.Dispose();
        }
    }

    private void PoseCapsules()
    {
        for (var i = 0; i < _capsules.Length; i++)
        {
            Capsule capsule = _capsules[i];
            ref PosedCapsule posed = ref _posed[i];
            Transform3D transform = _body.GetBoneGlobalPose(capsule.Bone);
            posed.Start = transform * capsule.Start;
            Vector3 end = transform * capsule.End;
            posed.Axis = end - posed.Start;
            float length = posed.Axis.LengthSquared();
            posed.InverseLengthSquared = length > 0f ? 1f / length : 0f;
            posed.Radius = capsule.Radius;
            posed.Bounds = new Aabb(posed.Start.Min(end), posed.Axis.Abs()).Grow(capsule.Radius);
        }
    }

    private void UpdateLock(HairLock hair, float response)
    {
        for (var i = 0; i < hair.Bones.Length; i++)
            hair.Poses[i] = hair.Rig.GetBoneGlobalPose(hair.Bones[i]);

        Vector3 next = hair.Shift.Lerp(ContactShift(hair), response);

        if (next.LengthSquared() < Mathf.Epsilon * Mathf.Epsilon)
            next = Vector3.Zero;

        if (next == Vector3.Zero && hair.Shift == Vector3.Zero && response < 1f)
            return;

        hair.Shift = next;

        for (var i = 0; i < hair.Bones.Length; i++)
        {
            Basis basis = hair.Poses[i].Basis;

            if (!Mathf.IsZeroApprox(basis.Determinant()))
                hair.Rig.SetBonePosePosition(hair.ContactBones[i], basis.Inverse() * next);
        }
    }

    private Vector3 ContactShift(HairLock hair)
    {
        Vector3 direction = Vector3.Zero;
        var largest = 0f;

        foreach (Sample sample in hair.Samples)
        {
            Vector3 start = sample.Position(hair.Poses);
            Vector3 push = Vector3.Zero;
            var deepestSquared = 0f;

            foreach (ref readonly PosedCapsule collider in _posed.AsSpan())
            {
                Vector3 offset = collider.Push(start);
                float squared = offset.LengthSquared();

                if (squared > deepestSquared)
                {
                    deepestSquared = squared;
                    push = offset;
                }
            }

            if (deepestSquared == 0f)
                continue;

            float depth = Mathf.Sqrt(deepestSquared);
            direction += push * depth;
            largest = Mathf.Max(largest, depth / Mathf.Max(MinimumResponseWeight, sample.Mobility));
        }

        return direction.Normalized() * Mathf.Min(largest, _fit.NeckToShoulder * MaximumShiftRatio);
    }

    private readonly record struct Capsule(int Bone, Vector3 Start, Vector3 End, float Radius);
    private readonly record struct Fit(float CollarHeight, float NeckToShoulder);
    private readonly record struct Influence(int Slot, Vector3 Local, float Weight);

    private readonly record struct Sample(Influence A, Influence B, Influence C, Influence D)
    {
        internal float Mobility { get; init; }

        internal Vector3 Position(Transform3D[] poses) => Position(A, poses) + Position(B, poses) + Position(C, poses) + Position(D, poses);

        private static Vector3 Position(Influence influence, Transform3D[] poses) => influence.Weight == 0f ? Vector3.Zero : poses[influence.Slot] * influence.Local * influence.Weight;
    }

    private sealed record HairLock(CharacterSkeleton Rig, int[] Bones, int[] ContactBones, Sample[] Samples)
    {
        internal readonly Transform3D[] Poses = new Transform3D[Bones.Length];
        internal Vector3 Shift;
    }

    private struct PosedCapsule
    {
        internal Vector3 Start, Axis;
        internal float InverseLengthSquared, Radius;
        internal Aabb Bounds;

        internal Vector3 Push(Vector3 point)
        {
            if (!Bounds.HasPoint(point))
                return Vector3.Zero;

            Vector3 relative = point - Start;
            Vector3 outward = relative - Axis * Mathf.Clamp(relative.Dot(Axis) * InverseLengthSquared, 0f, 1f);
            float distanceSquared = outward.LengthSquared();

            if (distanceSquared >= Radius * Radius || distanceSquared <= Mathf.Epsilon)
                return Vector3.Zero;

            return outward * (Radius / Mathf.Sqrt(distanceSquared) - 1f);
        }
    }
}