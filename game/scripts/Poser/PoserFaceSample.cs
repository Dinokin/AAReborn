using System.Buffers;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Mmd;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;
using CharacterFaceAnimation = AAReborn.Rendering.Characters.Shared.Face.CharacterFaceAnimation;

namespace AAReborn.Poser;

internal sealed record PoserFaceSample
{
    internal MmdFaceMotion.Blend? Blend { get; init; }
    internal Encounter? Position { get; init; }
    internal required Joint[] Joints { get; init; }

    internal static Joint[] CaptureJoints(CharacterModel.MotionRig rig, bool animatedGaze)
    {
        int faceCount = rig.Face.GetBoneCount();
        int tongueCount = rig.Tongue?.Rig.GetBoneCount() ?? 0;
        CharacterSkeleton.JointPose[] joints = ArrayPool<CharacterSkeleton.JointPose>.Shared.Rent(Math.Max(faceCount, tongueCount));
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
            ArrayPool<CharacterSkeleton.JointPose>.Shared.Return(joints);
        }

        void Capture(CharacterSkeleton skeleton, int count, bool tongue)
        {
            int changed = skeleton.CaptureOffsets(joints.AsSpan(0, count));

            foreach (ref readonly CharacterSkeleton.JointPose joint in joints.AsSpan(0, changed))
            {
                string name = skeleton.GetBoneName(joint.Index);
                Region? region = tongue ? Region.Tongue : Channel(name);

                // Scene tracking is transient. Only motion can contribute new gaze offsets to a paused pose.
                if (region.HasValue && (region != Region.Gaze || animatedGaze))
                    offsets.Add(new Joint(region.Value, name, joint.Local));
            }
        }
    }

    private static Region? Channel(string name)
    {
        if (name == CharacterAppearanceMotion.BrowBone)
            return Region.Brow;

        if (CharacterFaceJoints.GazeSide(name).HasValue)
            return Region.Gaze;

        return CharacterFaceJoints.ExpressionKind(name) switch
        {
            CharacterFaceJoints.ExpressionBoneKind.Mouth => Region.Mouth,
            CharacterFaceJoints.ExpressionBoneKind.Eye => Region.Pupil,
            CharacterFaceJoints.ExpressionBoneKind.Highlight => Region.Shimmer,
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
                Region.Gaze => CharacterFaceJoints.GazeSide(joint.Name) switch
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