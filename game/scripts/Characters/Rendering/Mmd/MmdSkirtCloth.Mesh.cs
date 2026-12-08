using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdSkirtCloth
{
    private const int Directions = 96;
    private const int LegSlices = 64;
    private const int MaximumSlices = LegSlices * 4;
    private const float MaximumContactThighFraction = 0.25f;
    private const float AttachmentBlendSlices = 6f;
    private const float MinimumContactDisplacement = 0.001f;
    private const float RefinementMarginSlices = 0.6f;
    private const int ContactPasses = 3;
    private const int ClearanceSteps = 6;
    private const int ClearanceBisections = 3;
    private const float ContactSettleTime = 0.1f;
    private const float MovingLegThighLengthsPerSecond = 1.2f;
    private static readonly Vector2[] Rays = MakeRays();

    private sealed class Palette(Skin skin)
    {
        internal readonly int[] Bones = new int[skin.GetBindCount()];
        internal readonly Transform3D[] Offsets = new Transform3D[skin.GetBindCount()];
        internal readonly Transform3D[] Poses = new Transform3D[skin.GetBindCount()];
    }

    private sealed record Surface(Palette Palette, Vector3[] Original, int[] Bones, float[] Weights, int[] Triangles)
    {
        internal readonly int Stride = Bones.Length / Original.Length;
        internal readonly Vector3[] Posed = new Vector3[Original.Length];
        internal int[] LegVertices { get; init; } = [];
    }

    private sealed record Fabric(ArrayMesh Mesh, int Index, Surface Surface, float[] Mobility)
    {
        internal OrderedCharacterMesh? Ordered { get; init; }
        internal readonly Vector3[] Corrected = (Vector3[])Surface.Original.Clone();
        internal readonly float[] RestOverlap = new float[Surface.Original.Length + Surface.Triangles.Length / 3];
        internal readonly float[] Displacement = new float[Surface.Original.Length];
        internal readonly Vector3[] BindOutward = new Vector3[Surface.Original.Length];
        internal readonly Vector3[] Direction = new Vector3[Surface.Original.Length];
        internal readonly Vector3[] Offset = new Vector3[Surface.Original.Length];
        internal readonly float[] Clearance = new float[Surface.Original.Length];
        internal readonly SlidingContact[] Contacts = new SlidingContact[Surface.Triangles.Length / 3];
        internal int[] ContactNodes = [];
        internal bool Changed;
    }

    private readonly List<Palette> _legPalettes = [];
    private readonly List<Palette> _fabricPalettes = [];
    private readonly List<Surface> _legs = [];
    private readonly List<Fabric> _cloth = [];
    private float[] _depth = [];
    private int[] _angularSource = [], _depthSource = [];
    private LegFace[] _legFaces = [];
    private int[] _facesAtRays = [];
    private float[] _rawDepth = [];
    private readonly float[] _outerRadiusSquared = new float[MaximumSlices + 3];
    private float _rowHeight, _sliceHeight, _bottom;
    private Vector3 _contactCenter;
    private Basis _contactBasis;
    private Basis _waistToContact, _previousWaistToContact;
    private float _contactStep;
    private float _restingLegWeight;
    private int _rows;

    private static Vector2[] MakeRays()
    {
        var rays = new Vector2[Directions];
        for (int i = 0; i < rays.Length; i++)
            rays[i] = Vector2.FromAngle(i * Mathf.Tau / Directions);

        return rays;
    }

    private void BindFabric(List<MeshInstance3D> garments)
    {
        _rowHeight = _rig.GetBoneGlobalPose(_left.Hip).Origin.DistanceTo(_rig.GetBoneGlobalPose(_left.Knee).Origin) / LegSlices;
        float top = float.NegativeInfinity;
        foreach (var chain in _chains)
            top = Mathf.Max(top, _springs.GetBoneGlobalRest(chain.Root).Origin.Y);
        var moving = new HashSet<int>();
        foreach (var joint in _joints)
            moving.Add(joint.Source);
        var garmentSet = new HashSet<MeshInstance3D>(garments);
        var palettes = new Dictionary<Skin, Palette>();
        foreach (var node in _rig.GetParent().FindChildren("*", "MeshInstance3D", true, false))
        {
            var mesh = (MeshInstance3D)node;
            if (!mesh.Visible || mesh.Skin is not { } skin || mesh.Mesh is not ArrayMesh source || mesh.GetNodeOrNull<Skeleton3D>(mesh.Skeleton) != _rig)
                continue;
            bool garment = garmentSet.Contains(mesh);
            var active = new bool[skin.GetBindCount()];
            bool hasActive = false;
            for (int i = 0; i < active.Length; i++)
            {
                int bone = skin.GetBindBone(i);
                while (bone >= 0 && !(garment ? moving.Contains(bone) : bone == _left.Hip || bone == _right.Hip))
                    bone = _rig.GetBoneParent(bone);
                active[i] = bone >= 0;
                hasActive |= active[i];
            }
            if (!hasActive)
                continue;
            if (!palettes.TryGetValue(skin, out var palette))
            {
                palette = new(skin);
                for (int i = 0; i < active.Length; i++)
                {
                    palette.Bones[i] = skin.GetBindBone(i);
                    palette.Offsets[i] = skin.GetBindPose(i);
                    palette.Poses[i] = _rig.GetBoneGlobalPose(palette.Bones[i]) * palette.Offsets[i];
                }
                palettes.Add(skin, palette);
            }
            ArrayMesh? copy = null;
            for (int surface = 0; surface < source.GetSurfaceCount(); surface++)
            {
                if (source.SurfaceGetPrimitiveType(surface) != Mesh.PrimitiveType.Triangles)
                    continue;
                using var arrays = source.SurfaceGetArrays(surface);
                var original = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
                var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
                var triangles = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                if (original.Length == 0 || bones.Length == 0 || triangles.Length == 0)
                    continue;
                var mobility = new float[original.Length];
                int stride = bones.Length / original.Length;
                for (int i = 0; i < original.Length; i++)
                    for (int w = i * stride, end = w + stride; w < end; w++)
                        if (active[bones[w]])
                            mobility[i] += weights[w];
                if (!mobility.Any(static w => w > 0f))
                    continue;
                if (garment)
                {
                    copy ??= (ArrayMesh)source.Duplicate();
                    _cloth.Add(new(copy, surface, new(palette, original, bones, weights, triangles), mobility) { Ordered = mesh as OrderedCharacterMesh });
                }
                else
                {
                    var leg = new Surface(palette, original, bones, weights, triangles);
                    PoseVertices(leg);
                    var lowerBody = new List<int>(triangles.Length);
                    for (int t = 0; t < triangles.Length; t += 3)
                    {
                        int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                        // The continuous hip surface crosses the seam between pelvis and thigh weights.
                        if (Mathf.Min(mobility[a], Mathf.Min(mobility[b], mobility[c])) <= 0f && Mathf.Min(leg.Posed[a].Y, Mathf.Min(leg.Posed[b].Y, leg.Posed[c].Y)) > top)
                            continue;
                        lowerBody.Add(a);
                        lowerBody.Add(b);
                        lowerBody.Add(c);
                    }
                    if (lowerBody.Count > 0)
                    {
                        var vertices = lowerBody.Distinct().ToArray();
                        Array.Sort(vertices);
                        _legs.Add(leg with { Triangles = lowerBody.ToArray(), LegVertices = vertices });
                    }
                }
            }
            if (copy is not null)
            {
                if (!_fabricPalettes.Contains(palette))
                    _fabricPalettes.Add(palette);
                mesh.Mesh = copy;
                if (copy.GetSurfaceCount() > 1 && mesh is OrderedCharacterMesh ordered)
                    ordered.DeformedOutlineDepth = _rowHeight * LegSlices * MaximumContactThighFraction;
            }
            else if (!garment && !_legPalettes.Contains(palette))
                _legPalettes.Add(palette);
        }
        if (_legs.Count == 0 || _cloth.Count == 0)
            return;
        _legFaces = new LegFace[1 + _legs.Sum(static leg => leg.Triangles.Length / 3)];
        int face = 1;
        foreach (var leg in _legs)
            for (int i = 0; i < leg.Triangles.Length; i += 3)
                _legFaces[face++] = new(leg, i);
        PoseLegSurface();
        UpdateSurfaceContact(true);
        float kneeHeight = (_rig.GetBoneGlobalPose(_left.Knee).Origin.Y + _rig.GetBoneGlobalPose(_right.Knee).Origin.Y) * 0.5f - _contactCenter.Y;
        _fabricPanel = new(_cloth.ToArray(), _rowHeight, kneeHeight, _contactBasis.Y);
    }

    private void PoseLegSurface()
    {
        var leftHip = _rig.GetBoneGlobalPose(_left.Hip).Origin;
        var rightHip = _rig.GetBoneGlobalPose(_right.Hip).Origin;
        _contactCenter = (leftHip + rightHip) * 0.5f;
        var leftAxis = (_rig.GetBoneGlobalPose(_left.Knee).Origin - leftHip).Normalized();
        var rightAxis = (_rig.GetBoneGlobalPose(_right.Knee).Origin - rightHip).Normalized();
        var legAxis = (leftAxis + rightAxis).Normalized();
        var waist = _rig.GetBoneGlobalPose(_waist).Basis.Orthonormalized();
        var waistDown = waist * (_waistRest.Inverse() * Vector3.Down);
        var contactAxis = (waistDown + legAxis).Normalized();
        _contactBasis = new Basis(new Quaternion(contactAxis.IsZeroApprox() ? waistDown : contactAxis, Vector3.Down));
        _waistToContact = _contactBasis * waist;
        PosePalettes(_legPalettes);

        BuildLegSurface();
    }

    private void PosePalettes(List<Palette> palettes)
    {
        foreach (var palette in palettes)
            for (int i = 0; i < palette.Poses.Length; i++)
            {
                var pose = _rig.GetBoneGlobalPose(palette.Bones[i]) * palette.Offsets[i];
                palette.Poses[i] = new(_contactBasis * pose.Basis, _contactBasis * (pose.Origin - _contactCenter));
            }
    }

    private void UpdateSurfaceContact(bool binding)
    {
        if (_legFaces.Length == 0)
            return;
        PosePalettes(_fabricPalettes);
        float pinHeight = float.NegativeInfinity;
        if (binding)
        {
            foreach (var chain in _chains)
                pinHeight = Mathf.Max(pinHeight, _springs.GetBoneGlobalRest(chain.Root).Origin.Y - _contactCenter.Y);
        }
        foreach (var garment in _cloth)
        {
            var surface = garment.Surface;
            PoseVertices(surface);
            if (binding)
            {
                // A continuous skirt panel may be skinned to the pelvis all the way down to the thighs.
                // Keep its sewn edge fixed and let contact move the fabric below that edge.
                var upright = _contactBasis.Transposed();
                for (int i = 0; i < garment.Mobility.Length; i++)
                {
                    var point = surface.Posed[i];
                    float below = pinHeight - (upright * point).Y;
                    garment.Mobility[i] = Mathf.Max(Mathf.Min(1f, garment.Mobility[i] * 2f), Mathf.SmoothStep(0f, _rowHeight * AttachmentBlendSlices, below));
                    var basis = SkinBasis(surface, i);
                    if (!Mathf.IsZeroApprox(basis.Determinant()))
                        garment.BindOutward[i] = basis.Inverse() * new Vector3(point.X, 0f, point.Z).Normalized();
                }
            }
            for (int i = 0; i < surface.Posed.Length; i++)
                garment.Displacement[i] = SampleContact(surface.Posed[i], garment.RestOverlap, i, binding);
            bool sliding = !binding && _contactStep > 0f;
            if (!sliding && !binding)
                Array.Clear(garment.Contacts);
            int sample = surface.Posed.Length;
            for (int t = 0; t < surface.Triangles.Length; t += 3)
            {
                int a = surface.Triangles[t], b = surface.Triangles[t + 1], c = surface.Triangles[t + 2];
                var hit = Slice(surface.Posed[a], surface.Posed[b], surface.Posed[c], 0);
                float overlap = hit.Overlap;
                if (sliding && (hit.Overlap > garment.RestOverlap[sample] || garment.Contacts[t / 3].Face != 0))
                    overlap = SlideContact(garment, t, hit, garment.RestOverlap[sample]);
                float face = ContactGap(overlap, garment.RestOverlap, sample++, binding);
                garment.Displacement[a] = Mathf.Max(garment.Displacement[a], face);
                garment.Displacement[b] = Mathf.Max(garment.Displacement[b], face);
                garment.Displacement[c] = Mathf.Max(garment.Displacement[c], face);
            }
            if (binding)
                continue;
            ApplyFabricContact(garment);
        }
        if (!binding)
        {
            float retention = _contactStep > 0f ? Mathf.Exp(-_contactStep / ContactSettleTime) : 0f;
            var transport = _waistToContact * _previousWaistToContact.Transposed();
            _fabricPanel!.Resolve(this, transport, retention);
            _previousWaistToContact = _waistToContact;
            foreach (var garment in _cloth)
                UploadFabric(garment);
        }
    }

    private void ApplyFabricContact(Fabric garment)
    {
        var surface = garment.Surface;
        bool refine = false;
        Array.Clear(garment.Direction);
        for (int i = 0; i < surface.Posed.Length; i++)
        {
            float displacement = garment.Displacement[i];
            refine |= displacement > MinimumContactDisplacement;
            float gap = displacement * garment.Mobility[i];
            if (gap <= 0f)
            {
                garment.Offset[i] = Vector3.Zero;
                continue;
            }
            var point = surface.Posed[i];
            var radial = new Vector3(point.X, 0f, point.Z).Normalized();
            garment.Offset[i] = radial * gap;
            surface.Posed[i] += garment.Offset[i];
        }
        if (refine)
            RefineFabricContact(garment);
    }

    private static void UploadFabric(Fabric garment)
    {
        var surface = garment.Surface;
        bool changed = false;
        for (int i = 0; i < garment.Corrected.Length; i++)
        {
            garment.Corrected[i] = surface.Original[i];
            if (garment.Offset[i].IsZeroApprox())
                continue;
            var basis = SkinBasis(surface, i);
            if (Mathf.IsZeroApprox(basis.Determinant()))
                continue;
            // Undo only the blended skin basis so the renderer can apply the original weights, materials and pose once.
            garment.Corrected[i] += basis.Inverse() * garment.Offset[i];
            changed = true;
        }
        if (changed || garment.Changed)
        {
            var vertices = MemoryMarshal.AsBytes(garment.Corrected.AsSpan());
            garment.Mesh.SurfaceUpdateVertexRegion(garment.Index, 0, vertices);
            garment.Ordered?.UpdateSurfaceDrawVertices(garment.Mesh, garment.Index, vertices);
        }
        garment.Changed = changed;
    }

    private void RefineFabricContact(Fabric garment)
    {
        var surface = garment.Surface;
        var posed = surface.Posed;
        for (int pass = 0; pass < ContactPasses; pass++)
        {
            for (int i = 0; i < posed.Length; i++)
                garment.Clearance[i] = garment.Displacement[i] >= MinimumContactDisplacement ? ClearanceAlong(posed[i], ContactDirection(garment, i), garment.RestOverlap[i]) : 0f;

            // A folded knee can pass through a large triangle even when all three corners clear it.
            for (int t = 0; t < surface.Triangles.Length; t += 3)
            {
                int a = surface.Triangles[t], b = surface.Triangles[t + 1], c = surface.Triangles[t + 2];
                if (Mathf.Max(garment.Displacement[a], Mathf.Max(garment.Displacement[b], garment.Displacement[c])) < MinimumContactDisplacement)
                    continue;
                float rest = garment.RestOverlap[posed.Length + t / 3];
                var direction = (ContactDirection(garment, a) + ContactDirection(garment, b) + ContactDirection(garment, c)).Normalized();
                float face = ClearanceAlong((posed[a] + posed[b] + posed[c]) / 3f, direction, rest);
                float ab = EdgeClearance(garment, a, b, rest);
                float bc = EdgeClearance(garment, b, c, rest);
                float ca = EdgeClearance(garment, c, a, rest);
                garment.Clearance[a] = Mathf.Max(garment.Clearance[a], Mathf.Max(face, Mathf.Max(ca, ab)));
                garment.Clearance[b] = Mathf.Max(garment.Clearance[b], Mathf.Max(face, Mathf.Max(ab, bc)));
                garment.Clearance[c] = Mathf.Max(garment.Clearance[c], Mathf.Max(face, Mathf.Max(bc, ca)));
            }
            bool moved = false;
            for (int i = 0; i < posed.Length; i++)
            {
                float distance = garment.Clearance[i] * garment.Mobility[i];
                if (distance <= 0f)
                    continue;
                var offset = garment.Direction[i] * distance;
                garment.Offset[i] += offset;
                posed[i] += offset;
                moved = true;
            }
            if (!moved)
                break;
        }
    }

    private static Vector3 ContactDirection(Fabric garment, int vertex)
    {
        ref var direction = ref garment.Direction[vertex];
        if (direction == Vector3.Zero)
        {
            var point = garment.Surface.Posed[vertex];
            var radial = new Vector3(point.X, 0f, point.Z).Normalized();
            var outward = (SkinBasis(garment.Surface, vertex) * garment.BindOutward[vertex]).Normalized();
            direction = (radial + outward).Normalized();
        }

        return direction;
    }

    private float EdgeClearance(Fabric garment, int a, int b, float rest)
    {
        var posed = garment.Surface.Posed;
        return ClearanceAlong((posed[a] + posed[b]) * 0.5f, (garment.Direction[a] + garment.Direction[b]).Normalized(), rest);
    }

    private float ClearanceAlong(Vector3 point, Vector3 direction, float rest)
    {
        if (!InsideLeg(point, rest))
            return 0f;
        float limit = _rowHeight * LegSlices * MaximumContactThighFraction;
        float lower = 0f;
        for (int step = 1; step <= ClearanceSteps; step++)
        {
            float upper = limit * step / ClearanceSteps;
            if (!InsideLeg(point + direction * upper, rest))
            {
                for (int i = 0; i < ClearanceBisections; i++)
                {
                    float middle = (lower + upper) * 0.5f;
                    if (InsideLeg(point + direction * middle, rest))
                        lower = middle;
                    else
                        upper = middle;
                }

                return upper;
            }
            lower = upper;
        }

        return limit;
    }

    private bool InsideLeg(Vector3 point, float rest)
    {
        var radial = new Vector2(point.X, point.Z);
        float skin = RadiusAt(radial, point.Y);
        if (skin <= 0f)
            return false;
        // An extended thigh spans wider angular cells as it moves away from the hips.
        float margin = Mathf.Max(_rowHeight * RefinementMarginSlices, skin * (Mathf.Tau / Directions));

        return skin - radial.Length() + margin > rest;
    }

    private static Basis SkinBasis(Surface surface, int vertex)
    {
        var basis = new Basis(Vector3.Zero, Vector3.Zero, Vector3.Zero);
        for (int w = vertex * surface.Stride, end = w + surface.Stride; w < end; w++)
        {
            float weight = surface.Weights[w];
            if (weight <= 0f)
                continue;
            var influence = surface.Palette.Poses[surface.Bones[w]].Basis;
            basis.X += influence.X * weight;
            basis.Y += influence.Y * weight;
            basis.Z += influence.Z * weight;
        }

        return basis;
    }

    private float SampleContact(Vector3 point, float[] rest, int sample, bool binding)
    {
        var radial = new Vector2(point.X, point.Z);
        float skin = RadiusAt(radial, point.Y);
        float overlap = skin > 0f ? Mathf.Max(0f, skin + _rowHeight - radial.Length()) : 0f;
        return ContactGap(overlap, rest, sample, binding);
    }

    private float ContactGap(float overlap, float[] rest, int sample, bool binding)
    {
        if (binding)
            rest[sample] = overlap;

        // A foot can leave the open hem during a kick. Do not stretch a strip to cover a remote limb at the same height.
        return Mathf.Clamp(overlap - rest[sample], 0f, _rowHeight * LegSlices * MaximumContactThighFraction);
    }

    private static void PoseVertices(Surface surface)
    {
        for (int i = 0; i < surface.Posed.Length; i++)
            surface.Posed[i] = PoseVertex(surface, i);
    }

    private static Vector3 PoseVertex(Surface surface, int vertex)
    {
        var point = Vector3.Zero;
        for (int w = vertex * surface.Stride, end = w + surface.Stride; w < end; w++)
            if (surface.Weights[w] > 0f)
                point += (surface.Palette.Poses[surface.Bones[w]] * surface.Original[vertex]) * surface.Weights[w];

        return point;
    }

    private void BuildLegSurface()
    {
        float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
        float movingStep = MovingLegThighLengthsPerSecond * (_rowHeight * LegSlices) * _contactStep;
        float movingStepSquared = movingStep * movingStep;
        float legStepSquared = 0f;
        foreach (var leg in _legs)
        {
            foreach (int index in leg.LegVertices)
            {
                var point = PoseVertex(leg, index);
                if (legStepSquared < movingStepSquared)
                    legStepSquared = Mathf.Max(legStepSquared, leg.Posed[index].DistanceSquaredTo(point));
                leg.Posed[index] = point;
                bottom = Mathf.Min(bottom, point.Y);
                top = Mathf.Max(top, point.Y);
            }
        }
        _restingLegWeight = movingStep > 0f ? 1f - Mathf.SmoothStep(0f, movingStep, Mathf.Sqrt(legStepSquared)) : 0f;
        _sliceHeight = Mathf.Max(_rowHeight, (top - bottom) / MaximumSlices);
        _bottom = Mathf.Floor(bottom / _sliceHeight) * _sliceHeight;
        _rows = Math.Min(MaximumSlices + 2, Mathf.CeilToInt((top - _bottom) / _sliceHeight) + 1);
        int cells = _rows * Directions;
        if (_depth.Length < cells)
        {
            _depth = new float[cells + Directions];
            _angularSource = new int[_depth.Length];
            _depthSource = new int[_depth.Length];
            _rawDepth = new float[_depth.Length];
            _facesAtRays = new int[_depth.Length];
        }
        else
        {
            Array.Clear(_rawDepth, 0, cells);
        }

        int face = 1;
        foreach (var leg in _legs)
            for (int t = 0; t < leg.Triangles.Length; t += 3)
                Slice(leg.Posed[leg.Triangles[t]], leg.Posed[leg.Triangles[t + 1]], leg.Posed[leg.Triangles[t + 2]], face++);

        // A ray grazing a knee can miss it while its neighbour hits the far side. Cover the intervening cell before interpolating.
        for (int start = 0; start < cells; start += Directions)
        {
            int last = start + Directions - 1;
            _angularSource[start] = OutermostCell(last, start, start + 1);
            for (int i = start + 1; i < last; i++)
                _angularSource[i] = OutermostCell(i - 1, i, i + 1);
            _angularSource[last] = OutermostCell(last - 1, last, start);
        }
        float adjacent = 0f;
        for (int row = _rows - 1; row >= 0; row--)
        {
            int lower = row == 0 ? 0 : -Directions;
            int upper = row == _rows - 1 ? 0 : Directions;
            float maximum = 0f;
            for (int i = row * Directions, end = i + Directions; i < end; i++)
            {
                int source = OutermostCell(_angularSource[i + lower], _angularSource[i], _angularSource[i + upper]);
                _depthSource[i] = source;
                _depth[i] = _rawDepth[source];
                maximum = Mathf.Max(maximum, _depth[i]);
            }
            float outer = Mathf.Max(maximum, adjacent) + _rowHeight;
            _outerRadiusSquared[row] = outer * outer;
            adjacent = maximum;
        }
    }

    private int OutermostCell(int a, int b, int c)
    {
        int first = _rawDepth[a] >= _rawDepth[b] ? a : b;
        return _rawDepth[first] >= _rawDepth[c] ? first : c;
    }

    private SliceHit Slice(Vector3 low, Vector3 middle, Vector3 high, int legFace)
    {
        if (low.Y > middle.Y)
            (low, middle) = (middle, low);
        if (middle.Y > high.Y)
            (middle, high) = (high, middle);
        if (low.Y > middle.Y)
            (low, middle) = (middle, low);
        if (high.Y <= low.Y)
            return default;
        SliceHit hit = default;
        int first = Mathf.Max(0, Mathf.CeilToInt((low.Y - _bottom) / _sliceHeight));
        int last = Mathf.Min(_rows - 1, Mathf.FloorToInt((high.Y - _bottom) / _sliceHeight));
        if (first > last)
            return default;
        float nearestSquared = -1f;
        if (legFace == 0)
        {
            var minimum = low.Min(middle).Min(high);
            var maximum = low.Max(middle).Max(high);
            float x = Mathf.Clamp(0f, minimum.X, maximum.X);
            float z = Mathf.Clamp(0f, minimum.Z, maximum.Z);
            nearestSquared = x * x + z * z;
        }
        var slope = (high - low) / (high.Y - low.Y);
        for (int row = first; row <= last; row++)
        {
            if (legFace == 0 && nearestSquared > _outerRadiusSquared[row])
                continue;
            float y = _bottom + row * _sliceHeight;
            var start = low + (y - low.Y) * slope;
            var a = y < middle.Y ? low : middle;
            var b = y < middle.Y ? middle : high;
            if (b.Y <= a.Y)
                continue;
            var end = a.Lerp(b, (y - a.Y) / (b.Y - a.Y));
            var arc = FillArc(row * Directions, new(start.X, start.Z), new(end.X, end.Z), legFace);
            if (arc.Overlap > hit.Overlap)
                hit = arc;
        }

        return hit;
    }

    private SliceHit FillArc(int row, Vector2 a, Vector2 b, int legFace)
    {
        float cross = a.Cross(b);
        if (cross < 0f)
        {
            (a, b) = (b, a);
            cross = -cross;
        }
        if (cross == 0f)
            return default;
        SliceHit hit = default;
        float scale = Directions / Mathf.Tau;
        float angleA = a.Angle(), angleB = b.Angle();
        int first = Mathf.CeilToInt(angleA * scale);
        int last = Mathf.FloorToInt(angleB * scale);
        if (angleB < angleA)
            last += Directions;
        var segment = b - a;
        for (int i = first; i <= last; i++)
        {
            int ray = (i + Directions) % Directions;
            float divisor = Rays[ray].Cross(segment);
            if (divisor <= Mathf.Epsilon)
                continue;
            float radius = cross / divisor;
            int cell = row + ray;
            if (legFace != 0)
            {
                if (radius > _rawDepth[cell])
                {
                    _rawDepth[cell] = radius;
                    _facesAtRays[cell] = legFace;
                }
            }
            else if (_depth[cell] > 0f)
            {
                float overlap = _depth[cell] + _rowHeight - radius;
                if (overlap > hit.Overlap)
                    hit = new(overlap, cell);
            }
        }

        return hit;
    }

    private float RadiusAt(Vector2 radial, float y)
    {
        float height = (y - _bottom) / _sliceHeight;
        int row = Mathf.FloorToInt(height);
        if (row < 0 || row >= _rows - 1 || radial.LengthSquared() > _outerRadiusSquared[row])
            return 0f;
        float azimuth = radial.Angle() * (Directions / Mathf.Tau);
        int column = Mathf.FloorToInt(azimuth);
        float weight = azimuth - column;
        int first = (column + Directions) % Directions;
        int second = (first + 1) % Directions;
        int offset = row * Directions;
        float bottom = Mathf.Lerp(_depth[offset + first], _depth[offset + second], weight);
        offset += Directions;
        float top = Mathf.Lerp(_depth[offset + first], _depth[offset + second], weight);

        return Mathf.Lerp(bottom, top, height - row);
    }
}
