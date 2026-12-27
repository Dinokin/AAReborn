using System.Runtime.InteropServices;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal static unsafe class NativeRig
{
    private static readonly Api* Runtime = (Api*)NativeApi.Rig;

    internal static Transform3D Compose(in Transform3D parent, in Transform3D local, bool relative = false)
    {
        Transform3D delta;
        Runtime->Compose(parent, local, relative ? 1 : 0, &delta);

        return delta;
    }

    internal static void RotatePhoto(Dictionary<string, Transform3D> joints, string bone, string? mirror, Vector3 radians)
    {
        Transform3D local = joints.GetValueOrDefault(bone, Transform3D.Identity);
        Transform3D other = mirror is null ? default : joints.GetValueOrDefault(mirror, Transform3D.Identity);
        Runtime->RotatePhoto(&local, mirror is null ? null : &other, radians);
        joints[bone] = local;

        if (mirror is not null)
            joints[mirror] = other;
    }

    internal static long Joint(in CharacterSkeleton.Request request) => Runtime->Joint(request);

    internal static void PlaceHead(ReadOnlySpan<HeadPiece> pieces, in Transform3D pose, bool reset, HeadOrigin? origin = null)
    {
        HeadOrigin source = origin.GetValueOrDefault();

        fixed (HeadPiece* first = pieces)
        {
            var placement = new HeadPlacement((nint)first, pieces.Length, reset ? 1 : 0);
            Runtime->PlaceHead(placement, pose, origin.HasValue ? &source : null);
        }
    }

    internal static void MoveHead(in HeadBinding binding, HeadPiece[] pieces, bool reset)
    {
        fixed (HeadPiece* first = pieces)
        {
            Runtime->MoveHead(binding, first, pieces.Length, reset ? 1 : 0);
        }
    }

    internal static bool AdjustPhoto(CharacterSkeleton rig, Span<PhotoJoint> joints, PhotoPhase phase, NativeAnimation.LocalSlot[]? locals = null)
    {
        fixed (PhotoJoint* start = joints)
        {
            fixed (NativeAnimation.LocalSlot* slots = locals)
            {
                var update = new PhotoUpdate(rig.Handle, (nint)start, (nint)slots, joints.Length, phase);

                return Runtime->Photo(update) != 0;
            }
        }
    }

    internal static void SubmitIndexed(CharacterSkeleton rig, IndexedBone[] bindings, ReadOnlySpan<Transform3D> samples)
    {
        if (bindings.Length == 0)
            return;

        fixed (IndexedBone* bones = bindings)
        {
            fixed (Transform3D* poses = samples)
            {
                Runtime->SubmitIndexed(rig.Handle, bones, poses, bindings.Length);
            }
        }
    }

    internal static bool Submit(ref Submission submission, in NativeAnimation.PoseFrames pose, NativeAnimation.Waist waist, ref Transform3D authored)
    {
        fixed (NativeAnimation.Frame* frames = pose.Frames)
        {
            fixed (NativeAnimation.LocalSlot* locals = pose.Locals)
            {
                fixed (Submission* input = &submission)
                {
                    var mapping = new NativeAnimation.Mapping((nint)frames, (nint)locals, pose.Frames.Length, submission.First, waist);

                    return Runtime->Submit(input, mapping, ref authored) != 0;
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct HeadOrigin(Transform3D Reference, ulong Rig = 0, int Bone = -1, int Inverted = 0);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct HeadPlacement(nint Pieces, int Count, int Reset);

    internal readonly record struct BoundHead(HeadBinding Binding, HeadPiece[] Pieces);

    internal enum HeadPieceKind
    {
        Rig = 0,
        Rigid = 1,
        Glasses = 2
    }

    internal readonly record struct HeadPiece(ulong Instance, HeadPieceKind Kind, Transform3D Rest = default);
    internal readonly record struct HeadBinding(ulong Body, Transform3D InverseNeck, int Neck);

    internal enum PhotoPhase
    {
        Adjust = 0,
        Apply = 1,
        Restore = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PhotoJoint
    {
        internal int Bone;
        internal int Slot;
        internal Transform3D Offset;
        private Transform3D _basis;
        private Transform3D _applied;
        internal int Extra;
    }

    private readonly record struct PhotoUpdate(ulong Rig, nint Joints, nint Locals, int Count, PhotoPhase Phase);

    internal readonly record struct IndexedBone(int Bone, int Track);

    internal struct Bone
    {
        internal int Index;
        internal int Frame;
        internal int ParentFrame;
        internal int ParentBone;
    }

    internal struct Submission
    {
        internal ulong Skeleton;
        internal Bone* Bones;
        internal IndexedBone* Skirt;
        internal Transform3D* Samples;
        internal PhotoJoint* Photo;
        internal HeadPiece* Pieces;
        internal Transform3D NeckInverse, HeadAdjustment;
        internal int Count, SkirtCount, PhotoCount, PieceCount;
        internal int First, Neck, NeckBone, Reset;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal delegate* unmanaged[Cdecl]<Submission*, in NativeAnimation.Mapping, ref Transform3D, int> Submit;
        internal delegate* unmanaged[Cdecl]<in HeadPlacement, in Transform3D, HeadOrigin*, void> PlaceHead;
        internal delegate* unmanaged[Cdecl]<in CharacterSkeleton.Request, long> Joint;
        internal delegate* unmanaged[Cdecl]<ulong, IndexedBone*, Transform3D*, int, void> SubmitIndexed;
        internal delegate* unmanaged[Cdecl]<in HeadBinding, HeadPiece*, int, int, void> MoveHead;
        internal delegate* unmanaged[Cdecl]<in PhotoUpdate, int> Photo;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Transform3D, in Transform3D, int, Transform3D*, void> Compose;
        internal delegate* unmanaged[Cdecl]<Transform3D*, Transform3D*, in Vector3, void> RotatePhoto;
    }
}