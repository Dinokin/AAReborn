using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal static unsafe class NativeSequence
{
    internal static readonly Api* Runtime = (Api*)NativeAnimation.Sequence;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    internal struct Api
    {
        internal delegate* unmanaged[Cdecl]<in Surface, int> Deform;
        internal delegate* unmanaged[Cdecl]<in Clip, void> Sample;
        internal delegate* unmanaged[Cdecl]<in Layer, void> Blend;
        internal delegate* unmanaged[Cdecl]<in Face, void> Expressions;
        internal delegate* unmanaged[Cdecl]<Placement*, int, void> Place;
        internal delegate* unmanaged[Cdecl]<in Features, in Features, float, ref Features, void> BlendFace;
    }

    internal readonly record struct VectorRange(Vector3 First, Vector3 Last, float Weight);

    internal struct Placement
    {
        internal ulong Node;
        internal VectorRange Position;
        internal VectorRange Rotation;
        internal VectorRange Scale;
        internal VectorRange Shear;
        internal int Rotating;
    }

    internal static void Place(Placement[] placements)
    {
        fixed (Placement* first = placements)
        {
            Runtime->Place(first, placements.Length);
        }
    }

    internal readonly record struct Features(float LeftEye, float RightEye, float Mouth, float Tongue, float Blush, float Lines, Vector2 Gaze);

    internal static Features BlendFace(in Features first, in Features last, float weight)
    {
        Features result = default;
        Runtime->BlendFace(first, last, weight, ref result);

        return result;
    }

    internal readonly record struct Bind(int Bone, Transform3D Inverse);

    internal struct Surface
    {
        internal ulong Skeleton;
        internal Transform3D Transform;
        internal Transform3D* Previous;
        internal Bind* Binds;
        internal Transform3D* Bones;
        internal Vector3* Vertices;
        internal int* Joints;
        internal float* Weights;
        internal int* Indices;
        internal Vector3* Posed;
        internal Vector3* Triangles;
        internal int BoneCount;
        internal int VertexCount;
        internal int IndexCount;
        internal int Stride;
    }

    internal enum Interpolation { Linear = 0, Step = 1, Cubic = 2 }
    internal readonly record struct Curve(int Time, int Sample, int Count, Interpolation Mode);

    internal struct Target
    {
        internal ulong Spatial;
        internal Transform3D Rest;
        internal Basis Travel;
        internal Vector3 Origin;
        internal Quaternion Orientation;
        internal Quaternion Inverse;
        internal Quaternion Axes;
        internal Vector3 Size;
        internal Vector3 ScaleRatio;
        internal Curve Position;
        internal Curve Rotation;
        internal Curve Scale;
        internal int Index;
    }

    internal struct Clip
    {
        internal float* Times;
        internal Vector4* Samples;
        internal Target* Targets;
        internal ulong Rig;
        internal int Count;
        internal float Seconds;
        internal int Restore;
    }

    internal struct Face
    {
        internal float* Times;
        internal Vector4* Samples;
        internal Curve* Curves;
        internal Vector4* Output;
        internal int Count;
        internal float Seconds;
        internal int Gaze;
    }

    internal readonly record struct JointRange(int Index, Transform3D From, Transform3D To);

    internal struct Layer
    {
        internal JointRange* Ranges;
        internal Transform3D* Basis;
        internal CharacterSkeleton.JointPose* Output;
        internal int Count;
        internal float Weight;
        internal float Influence;
        internal int AddFrom;
        internal int AddTo;
    }
}
