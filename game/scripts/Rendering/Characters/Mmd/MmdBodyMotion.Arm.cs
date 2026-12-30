using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Rendering.Characters.Mmd;

internal sealed partial class MmdBodyMotion
{
    private unsafe ArmChain BindArm(Side side, ChannelReader read, MmdTrackLookup lookup, PivotMotion? collarSpine)
    {
        Channel shoulderParent = read(side.Japanese + "肩P", side.Japanese + "肩Ｐ");
        Channel shoulder = read(side.Japanese + "肩");
        Channel shoulderChild = read(side.Japanese + "肩C", side.Japanese + "肩Ｃ");
        Channel upperArm = read(side.Japanese + "腕");
        Channel upperTwist = read(side.Japanese + "腕捩", side.Japanese + "腕捻");
        Channel elbow = read(side.Japanese + "ひじ", side.Japanese + "肘");
        Channel wristTwist = read(side.Japanese + "手捩", side.Japanese + "手捻");

        var joints = new ArmJoints
        {
            Arm = Bone($"Arm{side.Native}_01"),
            Forearm = Bone($"Ude{side.Native}_01"),
            ElbowSkin = OptionalBone($"Hiji{side.Native}_01"),
            Hand = Bone($"Hand{side.Native}_01"),
            Collar = Bone($"Arm{side.Native}_00"),
            ShoulderSkin = OptionalBone($"Kata{side.Native}_01"),
            UpperArmSkin = OptionalBone($"Arm{side.Native}_02"),
            ForearmSkin = OptionalBone($"Ude{side.Native}_02"),
            WristSkin = OptionalBone($"Tekubi{side.Native}_01"),
            Thumb = Finger("Oya"),
            Index = Finger("Hito"),
            Middle = Finger("Naka"),
            Ring = Finger("Kusuri"),
            Little = Finger("Ko")
        };

        var fit = new NativeMmd.ArmFit();

        if (NativeMmd.Runtime->Arm(_rig.Handle, &joints, side.LateralSign, ref fit) == 0)
            throw new InvalidOperationException("Missing MMD rig joint.");

        _bindings.Add(new Binding(joints.Collar, new Calibration(Quaternion.Identity, Quaternion.Identity), [
            shoulderParent,
            shoulder
        ], collarSpine));

        Bind(joints.ShoulderSkin.Optional, shoulderParent, shoulder);
        Bind(joints.Arm, new Calibration(Quaternion.Identity, fit.Upper), new Influence(shoulderParent, -1f), shoulderChild, upperArm, upperTwist);
        var calibratedUpper = new Calibration(fit.Upper, fit.Upper);
        var calibratedForearm = new Calibration(fit.Forearm, fit.Forearm);
        var calibratedElbow = new Calibration(fit.Upper, fit.Forearm);

        if (joints.UpperArmSkin.Optional is { } upperArmSkin)
            Bind(upperArmSkin, calibratedUpper, new Influence(upperTwist, -0.5f), read(side.Japanese + "腕捩2", side.Japanese + "腕捻2"));

        Bind(joints.Forearm, calibratedElbow, elbow);
        Bind(joints.ElbowSkin.Optional, new Calibration(fit.Upper, fit.Skin), new Influence(elbow, 0.5f));

        if (joints.ForearmSkin.Optional is { } forearmSkin)
            Bind(forearmSkin, calibratedForearm, new Influence(wristTwist, 0.5f), read(side.Japanese + "手捩2", side.Japanese + "手捻2"));

        if (joints.WristSkin.Optional is { } wristSkin)
            Bind(wristSkin, calibratedForearm, new Influence(wristTwist, 0.5f), read(side.Japanese + "手捩3", side.Japanese + "手捻3"));

        Bind(joints.Hand, new Calibration(fit.Forearm, fit.Hand), wristTwist, read(side.Japanese + "手首"));
        // mmd_tools_helper names the root-level two-link wrist target after the last link, the elbow.
        var armTarget = $"elbow_IK_{side.Native}";
        Channel target = read(armTarget);
        var chain = new ArmChain(joints.Collar, joints.Arm, joints.Forearm, joints.Hand, joints.ElbowSkin);

        if (target != Channel.Neutral)
        {
            VmdMotion.IkTrack? enabled = lookup.Ik(armTarget);

            if (enabled is not null)
                _switches.Add(enabled);

            chain = chain with
            {
                TargetOrigin = fit.Target,
                Target = target.Index,
                Switches = enabled?.Switches ?? default
            };
        }

        BindFinger("親指", joints.Thumb, 0);
        BindFinger("人指", joints.Index, 1, true);
        BindFinger("中指", joints.Middle, 1);
        BindFinger("薬指", joints.Ring, 1);
        BindFinger("小指", joints.Little, 1);

        return chain;

        FingerJoints Finger(string native) => new()
        {
            First = OptionalBone($"{native}{side.Native}_01"),
            Second = OptionalBone($"{native}{side.Native}_02"),
            Third = OptionalBone($"{native}{side.Native}_03"),
            Correction = default
        };

        void BindFinger(string finger, in FingerJoints segments, int firstSegment, bool splayWithCurl = false)
        {
            const string fullWidthDigits = "０１２３";
            string name = side.Japanese + finger;
            Joint? first = segments.First.Optional;
            Joint? second = segments.Second.Optional;
            Joint? third = segments.Third.Optional;
            Channel firstMotion = ReadSegment(first, firstSegment);
            Channel secondMotion = ReadSegment(second, firstSegment + 1);
            Channel thirdMotion = ReadSegment(third, firstSegment + 2);
            Quaternion correction = fit.Hand;

            if (firstSegment != 0 && first is not null && second is not null && third is not null && (firstMotion.HasMotion(false) || secondMotion.HasMotion(false) || thirdMotion.HasMotion(false)))
                correction = segments.Correction;

            var calibratedKnuckle = new Calibration(fit.Hand, correction);

            // The longer AA2 index needs room to pass the opposite palm as it curls.
            if (splayWithCurl && secondMotion != Channel.Neutral)
                Bind(first, calibratedKnuckle, new Influence(secondMotion, 1f, fit.Spread), firstMotion);
            else
                Bind(first, calibratedKnuckle, firstMotion);

            var calibratedFinger = new Calibration(correction, correction);
            Bind(second, calibratedFinger, secondMotion);
            Bind(third, calibratedFinger, thirdMotion);

            Channel ReadSegment(Joint? joint, int digit) => joint is null ? Channel.Neutral : read(name + fullWidthDigits[digit], name + digit);
        }
    }

    private struct ArmJoints
    {
        internal Joint Arm, Forearm, ElbowSkin, Hand, Collar, ShoulderSkin, UpperArmSkin, ForearmSkin, WristSkin;
        internal FingerJoints Thumb, Index, Middle, Ring, Little;
    }

    private struct FingerJoints
    {
        internal Joint First, Second, Third;
        internal Quaternion Correction;
    }

    private readonly record struct ArmChain(Joint Collar, Joint Arm, Joint Elbow, Joint Wrist, Joint ElbowSkin)
    {
        internal Vector3 TargetOrigin { get; init; }
        internal int Target { get; init; }
        internal VmdMotion.TrackView Switches { get; init; }
    }
}