using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;

namespace AAReborn.Formats.Reborn.Poser;

internal static partial class PoserSceneFormat
{
    private const int HasRightGaze = int.MinValue;
    private const int HasFaceSample = 1 << 30;

    // The unused bits below HasFaceSample identify the nonzero facial offsets that follow the sample.
    private const int HiddenHighlights = 1 << 13;
    private const int FaceAdjustmentShift = 14;
    private const int FaceAdjustmentMask = ushort.MaxValue << FaceAdjustmentShift;

    internal static byte[] EncodePoseFace(PoserPose pose)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        WritePose(writer, new PoserPose
        {
            Face = pose.Face,
            FaceSample = pose.FaceSample,
            Adjustments = pose.Adjustments
        });

        return stream.ToArray();
    }

    internal static PoserPose DecodePoseFace(byte[] encoded)
    {
        using var reader = new BinaryReader(new MemoryStream(encoded, false));

        return ReadPose(reader);
    }

    private static void WritePose(BinaryWriter writer, PoserPose pose)
    {
        writer.Write(pose.Clip);
        writer.Write(pose.Frame);
        PhotoFaceSettings face = pose.Face;
        writer.Write(face.Expression.Eyes);
        writer.Write(face.Expression.Brow);
        writer.Write(face.Expression.Mouth);
        writer.Write(face.Expression.PhotoGazeDegrees.X);
        writer.Write(face.Expression.PhotoGazeDegrees.Y);
        PoserFaceAdjustments adjustments = pose.Adjustments;
        ReadOnlySpan<float> offsets = PoserFaceAdjustments.AsSpan(adjustments);
        int jointsAndFlags = CheckCount(pose.Joints.Count, MaximumJoints);

        if (face.Expression.PhotoGaze.Right != face.Expression.PhotoGazeDegrees)
            jointsAndFlags |= HasRightGaze;

        if (!face.Expression.EyeHighlights)
            jointsAndFlags |= HiddenHighlights;

        if (pose.FaceSample is not null)
            jointsAndFlags |= HasFaceSample;

        for (var index = 0; index < offsets.Length; index++)
        {
            if (offsets[index] != 0)
                jointsAndFlags |= 1 << (FaceAdjustmentShift + index);
        }

        writer.Write(jointsAndFlags);

        if ((jointsAndFlags & HasRightGaze) != 0)
        {
            writer.Write(face.Expression.PhotoGaze.Right.X);
            writer.Write(face.Expression.PhotoGaze.Right.Y);
        }

        if (face.LeftEye is not (>= 0 and <= PhotoFaceSettings.MaximumEyeOpening) || face.RightEye is not (>= 0 and <= PhotoFaceSettings.MaximumEyeOpening))
            throw new InvalidDataException("Invalid eye openness.");

        writer.Write(face.LeftEye);
        writer.Write(face.RightEye);
        writer.Write(face.Mouth);
        writer.Write(face.Tongue);
        writer.Write(face.Expression.Blush);
        writer.Write(face.Expression.BlushLines);
        writer.Write(face.Expression.TearMode);
        writer.Write(face.Expression.PhotoTongueSample ?? -1);
        writer.Write(pose.PhysicsPaused);

        if (pose.FaceSample is { } sample)
            WriteFaceSample(writer, sample);

        if ((jointsAndFlags & FaceAdjustmentMask) != 0)
            foreach (float offset in offsets)
            {
                if (offset != 0)
                    writer.Write(CheckFaceAdjustment(offset));
            }

        foreach ((string joint, Transform3D transform) in pose.Joints)
        {
            if (!transform.IsFinite())
                throw new InvalidDataException("Invalid Poser joint transform.");

            writer.Write(joint);
            WriteTransform(writer, transform);
        }
    }

    private static PoserPose ReadPose(BinaryReader reader)
    {
        var pose = new PoserPose
        {
            Clip = reader.ReadInt32(),
            Frame = reader.ReadSingle()
        };

        CharacterFaceExpression expression = pose.Face.Expression with
        {
            Eyes = reader.ReadInt32(),
            Brow = reader.ReadInt32(),
            Mouth = reader.ReadInt32(),
            PhotoGazeDegrees = new Vector2(reader.ReadSingle(), reader.ReadSingle())
        };

        if ((uint)expression.Eyes >= PhotoFaceSettings.EyeExpressionCount || (uint)expression.Brow >= PhotoFaceSettings.BrowExpressionCount || (uint)expression.Mouth >= PhotoFaceSettings.MouthExpressionCount || !expression.PhotoGazeDegrees.IsFinite())
            throw new InvalidDataException("Invalid Poser face expression.");

        int jointsAndFlags = reader.ReadInt32();
        int jointCount = CheckCount(jointsAndFlags & ~(HasRightGaze | HasFaceSample | HiddenHighlights | FaceAdjustmentMask), MaximumJoints);

        if ((jointsAndFlags & HasRightGaze) != 0)
        {
            var rightGaze = new Vector2(reader.ReadSingle(), reader.ReadSingle());

            if (!rightGaze.IsFinite())
                throw new InvalidDataException("Invalid Poser right eye gaze.");

            expression = expression with
            {
                PhotoRightGazeDegrees = rightGaze
            };
        }

        float left = ReadAmount(reader, PhotoFaceSettings.MaximumEyeOpening);
        float right = ReadAmount(reader, PhotoFaceSettings.MaximumEyeOpening);
        float mouth = ReadAmount(reader, 18);
        float tongue = ReadAmount(reader, 9);

        expression = expression with
        {
            Blush = ReadAmount(reader, 1),
            BlushLines = ReadAmount(reader, 1),
            EyeHighlights = (jointsAndFlags & HiddenHighlights) == 0,
            TearMode = reader.ReadInt32()
        };

        float sample = reader.ReadSingle();

        if (expression.TearMode is < 0 or > 3 || !(sample == -1 || sample is >= 0 and <= 9))
            throw new InvalidDataException("Invalid Poser face effect.");

        pose = pose with
        {
            Face = new PhotoFaceSettings(expression with
            {
                PhotoTongueSample = sample < 0 ? null : sample
            }, left, right, mouth, tongue),
            PhysicsPaused = reader.ReadBoolean(),
            FaceSample = (jointsAndFlags & HasFaceSample) != 0 ? ReadFaceSample(reader) : null,
            Adjustments = ReadFaceAdjustments(reader, (jointsAndFlags & FaceAdjustmentMask) >> FaceAdjustmentShift)
        };

        if (jointCount == 0)
            return pose;

        var joints = new Dictionary<string, Transform3D>(jointCount, StringComparer.Ordinal);

        for (var index = 0; index < jointCount; index++)
        {
            string joint = reader.ReadString();
            Transform3D transform = ReadTransform(reader);

            if (!transform.IsFinite() || !joints.TryAdd(joint, transform))
                throw new InvalidDataException("Invalid or duplicate Poser joint transform.");
        }

        return pose with
        {
            Joints = joints
        };
    }

    private static PoserFaceAdjustments ReadFaceAdjustments(BinaryReader reader, int mask)
    {
        if (mask == 0)
            return default;

        PoserFaceAdjustments.Offsets offsets = default;

        for (var index = 0; index < PoserFaceAdjustments.Count; index++)
        {
            if ((mask & (1 << index)) != 0)
                offsets[index] = CheckFaceAdjustment(reader.ReadSingle());
        }

        return new PoserFaceAdjustments(offsets);
    }

    private static float CheckFaceAdjustment(float offset) => offset is >= -1 and <= 1 ? offset : throw new InvalidDataException("Invalid Poser facial adjustment.");
}