using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Rendering.Poser;

internal static class PoserObjectPhysics
{
    // AA2 body groups occupy the low 16 bits in the Poser world.
    internal const uint ObjectLayer = 1u << 16;

    internal static StaticBody3D? Create(Node3D pivot, Node3D visual, Deformation? deformation)
    {
        Transform3D placement = pivot.GlobalTransform.Orthonormalized();

        if (placement.Basis.Determinant() < 0f)
            placement.Basis.X = -placement.Basis.X;

        Transform3D inverse = placement.AffineInverse();
        var triangles = new List<Vector3>();
        Collect(visual);

        if (triangles.Count == 0 && deformation is null)
            return null;

        var body = new StaticBody3D { Name = "FixedProp", CollisionLayer = ObjectLayer, CollisionMask = ObjectLayer };
        var shape = new ConcavePolygonShape3D { BackfaceCollision = true };

        if (deformation is null)
        {
            shape.Data = triangles.ToArray();
        }
        else if (!deformation.Initialize(shape, pivot, inverse))
        {
            body.Free();
            shape.Dispose();

            return null;
        }

        body.AddChild(new CollisionShape3D { Shape = shape });
        pivot.AddChild(body);
        body.GlobalTransform = placement;

        return body;

        void Collect(Node3D node)
        {
            if (!node.Visible)
                return;

            if (deformation is not null && node is MeshInstance3D { Mesh: { } geometry } moving)
            {
                deformation.Add(moving, geometry);
            }
            else if (node is MeshInstance3D { Mesh: { } mesh } instance)
            {
                Transform3D relative = inverse * node.GlobalTransform;
                using ArrayMesh? posed = instance.GetSkinReference()?.GetSkeleton().IsValid == true ? instance.BakeMeshFromCurrentSkeletonPose() : null;
                Vector3[] faces = (posed is not null && posed.GetSurfaceCount() != 0 ? posed : mesh).GetFaces();

                for (var index = 0; index < faces.Length; index++)
                    faces[index] = relative * faces[index];

                triangles.AddRange(faces);
            }

            for (var index = 0; index < node.GetChildCount(); index++)
            {
                if (node.GetChild(index) is Node3D child)
                    Collect(child);
            }
        }
    }

    internal sealed class Deformation
    {
        private readonly List<Surface> _surfaces = [];
        private Vector3[] _triangles = [];
        private ConcavePolygonShape3D _shape = null!;
        private int _count;
        private Node3D _pivot = null!;
        private Transform3D _meshSpace;

        internal void Add(MeshInstance3D instance, Mesh mesh)
        {
            Skeleton3D? skeleton = instance.GetNodeOrNull<Skeleton3D>(instance.Skeleton);
            Skin? skin = skeleton is null ? null : instance.GetSkinReference()?.GetSkin();

            for (int index = 0; index < mesh.GetSurfaceCount(); index++)
            {
                if (mesh is ArrayMesh geometry && geometry.SurfaceGetPrimitiveType(index) != Mesh.PrimitiveType.Triangles)
                    continue;

                using Godot.Collections.Array arrays = mesh.SurfaceGetArrays(index);
                var surface = new Surface(instance, arrays, skeleton, skin);
                _count = checked(_count + surface.Count);
                _surfaces.Add(surface);
            }
        }

        internal bool Initialize(ConcavePolygonShape3D shape, Node3D pivot, Transform3D inverse)
        {
            if (_count == 0)
                return false;

            _shape = shape;
            _pivot = pivot;
            _meshSpace = inverse * pivot.GlobalTransform;
            _triangles = new Vector3[_count];
            Update();

            return true;
        }

        internal void Update()
        {
            bool changed = false;

            Transform3D local = _meshSpace * _pivot.GlobalTransform.AffineInverse();
            int offset = 0;

            foreach (Surface surface in _surfaces)
            {
                changed |= surface.Write(local, _triangles, offset);
                offset += surface.Count;
            }

            if (changed)
                _shape.Data = _triangles;
        }

        private sealed class Surface
        {
            private readonly MeshInstance3D _instance;
            private readonly Vector3[] _vertices;
            private readonly int[] _indices;
            private readonly Skeleton3D? _skeleton;
            private readonly NativeSequence.Bind[] _binds = [];
            private readonly Transform3D[] _bones = [];
            private readonly int[] _joints = [];
            private readonly float[] _weights = [];
            private readonly Vector3[] _posed;
            private Transform3D _previous;
            internal int Count => _indices.Length == 0 ? _vertices.Length : _indices.Length;

            internal Surface(MeshInstance3D instance, Godot.Collections.Array arrays, Skeleton3D? skeleton, Skin? skin)
            {
                _instance = instance;
                _vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                _indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                if (_indices.Length % 3 != 0 || (_indices.Length == 0 && _vertices.Length % 3 != 0))
                    throw new InvalidDataException("Invalid collision triangle count.");

                foreach (int index in _indices)
                    if ((uint)index >= (uint)_vertices.Length)
                        throw new InvalidDataException("Invalid collision vertex index.");

                _posed = _indices.Length == 0 ? [] : new Vector3[_vertices.Length];

                if (skin is null || skeleton is null || arrays[(int)Mesh.ArrayType.Bones].VariantType == Variant.Type.Nil)
                    return;

                _joints = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
                _weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
                if (_joints.Length != _weights.Length || _vertices.Length == 0 || _weights.Length % _vertices.Length != 0)
                    throw new InvalidDataException("Invalid collision skin weights.");

                _skeleton = skeleton;
                _binds = new NativeSequence.Bind[skin.GetBindCount()];
                _bones = new Transform3D[_binds.Length];

                for (int i = 0; i < _binds.Length; i++)
                {
                    using StringName name = skin.GetBindName(i);
                    int bone = name.IsEmpty ? skin.GetBindBone(i) : skeleton.FindBone(name);
                    _binds[i] = new NativeSequence.Bind(bone, skin.GetBindPose(i));
                }
            }

            internal unsafe bool Write(Transform3D local, Vector3[] triangles, int offset)
            {
                fixed (Transform3D* previous = &_previous, bones = _bones)
                fixed (NativeSequence.Bind* binds = _binds)
                fixed (Vector3* vertices = _vertices, posed = _posed, output = triangles)
                fixed (int* joints = _joints, indices = _indices)
                fixed (float* weights = _weights)
                {
                    var surface = new NativeSequence.Surface
                    {
                        Skeleton = _skeleton?.GetInstanceId() ?? 0,
                        Transform = local * _instance.GlobalTransform,
                        Previous = previous,
                        Binds = binds,
                        Bones = bones,
                        Vertices = vertices,
                        Joints = joints,
                        Weights = weights,
                        Indices = indices,
                        Posed = posed,
                        Triangles = output + offset,
                        BoneCount = _bones.Length,
                        VertexCount = _vertices.Length,
                        IndexCount = _indices.Length,
                        Stride = _vertices.Length == 0 ? 0 : _weights.Length / _vertices.Length
                    };

                    return NativeSequence.Runtime->Deform(surface) != 0;
                }
            }
        }
    }
}
