using System.Buffers;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Poser;

internal sealed record PoserFaceSample
{
    internal MmdFaceMotion.Blend? Blend { get; init; }
    internal Encounter? Position { get; init; }
    internal required Joint[] Joints { get; init; }

    internal static Joint[] CaptureJoints(CharacterModel.MotionRig rig)
    {
        int faceCount = rig.Face.GetBoneCount();
        int tongueCount = rig.Tongue?.Rig.GetBoneCount() ?? 0;
        Transform3D[] transforms = ArrayPool<Transform3D>.Shared.Rent(Math.Max(faceCount, tongueCount) * 2);
        List<Joint> offsets = [];

        try
        {
            Capture(rig.Face, faceCount, false);

            if (rig.Tongue is { } tongue)
                Capture(tongue.Rig, tongueCount, true);

            return [.. offsets];
        }
        finally
        {
            ArrayPool<Transform3D>.Shared.Return(transforms);
        }

        void Capture(CharacterSkeleton skeleton, int count, bool tongue)
        {
            Span<Transform3D> rests = transforms.AsSpan(0, count);
            Span<Transform3D> poses = transforms.AsSpan(count, count);
            skeleton.CopyRests(0, rests);
            skeleton.CopyPoses(poses);

            for (var bone = 0; bone < count; bone++)
            {
                ref readonly Transform3D rest = ref rests[bone];

                if (poses[bone] == rest)
                    continue;

                string name = skeleton.GetBoneName(bone);
                Region? region = tongue ? Region.Tongue : Channel(name);

                if (region.HasValue && !Mathf.IsZeroApprox(rest.Basis.Determinant()))
                    offsets.Add(new Joint(region.Value, name, rest.AffineInverse() * poses[bone]));
            }
        }
    }

    private static Region? Channel(string name)
    {
        if (name == CharacterAppearanceMotion.BrowBone)
            return Region.Brow;

        if (MmdFaceMotion.GazeSide(name).HasValue)
            return Region.Gaze;

        return CharacterConversationFace.ExpressionKind(name) switch
        {
            CharacterConversationFace.ExpressionBoneKind.Mouth => Region.Mouth,
            CharacterConversationFace.ExpressionBoneKind.Eye => Region.Pupil,
            CharacterConversationFace.ExpressionBoneKind.Highlight => Region.Shimmer,
            null => null,
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
    }

    internal void ApplyJoints(CharacterModel.MotionRig rig, bool reset = false)
    {
        const int stackLimit = 64;
        Span<CharacterSkeleton.JointPose> poses = Joints.Length <= stackLimit ? stackalloc CharacterSkeleton.JointPose[Joints.Length] : new CharacterSkeleton.JointPose[Joints.Length];
        var faceCount = 0;
        int tongueStart = poses.Length;

        foreach (ref readonly Joint joint in Joints.AsSpan())
        {
            bool tongue = joint.Region == Region.Tongue;
            CharacterSkeleton? skeleton = tongue ? rig.Tongue?.Rig : rig.Face;

            if (skeleton?.FindBone(joint.Name) is >= 0 and var index)
                poses[tongue ? --tongueStart : faceCount++] = new CharacterSkeleton.JointPose(index, reset ? Transform3D.Identity : joint.Offset);
        }

        rig.Face.ApplyOffsets(poses[..faceCount]);
        rig.Tongue?.Rig.ApplyOffsets(poses[tongueStart..]);
    }

    internal PoserFaceSample Edit(PhotoFaceSettings before, PhotoFaceSettings after)
    {
        if (before == after)
            return this;

        CharacterFaceExpression previous = before.Expression;
        CharacterFaceExpression next = after.Expression;
        bool mouth = previous.Mouth != next.Mouth || before.Mouth != after.Mouth;
        bool eyes = previous.Eyes != next.Eyes;
        bool brow = previous.Brow != next.Brow;
        bool leftGaze = previous.PhotoGaze.Left != next.PhotoGaze.Left;
        bool rightGaze = previous.PhotoGaze.Right != next.PhotoGaze.Right;
        bool shimmer = CharacterFaceEffects.HighlightShimmer(previous.TearMode) != CharacterFaceEffects.HighlightShimmer(next.TearMode);
        bool split = eyes || before.LeftEye != after.LeftEye || before.RightEye != after.RightEye;
        Encounter? position = Position;

        if (position is { } sample)
            position = sample with
            {
                Eyes = eyes ? next.Eyes : sample.Eyes,
                Brow = brow ? next.Brow : sample.Brow,
                SplitEyes = split || sample.SplitEyes,
                Mouth = mouth ? next.Mouth : sample.Mouth,
                MouthLimit = mouth ? next.MouthOpenness : sample.MouthLimit,
                MouthMinimum = mouth ? next.MouthMinimum : sample.MouthMinimum,
                MouthSample = mouth ? after.Mouth : sample.MouthSample,
                Timed = !mouth && sample.Timed
            };

        return this with
        {
            Blend = Blend?.Edit(before, after),
            Position = position,
            Joints = mouth || eyes || brow || leftGaze || rightGaze || shimmer ? Array.FindAll(Joints, Retain) : Joints
        };

        bool Retain(Joint joint)
        {
            return joint.Region switch
            {
                Region.Gaze => MmdFaceMotion.GazeSide(joint.Name) switch
                {
                    CharacterFaceAnimation.Side.Left => !leftGaze,
                    CharacterFaceAnimation.Side.Right => !rightGaze,
                    _ => !leftGaze && !rightGaze
                },
                Region.Pupil => !eyes,
                Region.Shimmer => !shimmer,
                Region.Brow => !brow,
                Region.Mouth or Region.Tongue => !mouth,
                _ => throw new ArgumentOutOfRangeException(nameof(joint))
            };
        }
    }

    internal readonly record struct Encounter
    {
        internal required int Eyes { get; init; }
        internal required int Brow { get; init; }
        internal required int Mouth { get; init; }
        internal required float EyeLimit { get; init; }
        internal required float Blink { get; init; }
        internal required float MouthLimit { get; init; }
        internal required float MouthMinimum { get; init; }
        internal required float MouthSample { get; init; }
        internal required bool Timed { get; init; }
        internal bool SplitEyes { get; init; }
    }

    internal enum Region : byte
    {
        Gaze = 1,
        Pupil = 2,
        Shimmer = 3,
        Brow = 4,
        Mouth = 5,
        Tongue = 6
    }

    internal readonly record struct Joint(Region Region, string Name, Transform3D Offset);
}