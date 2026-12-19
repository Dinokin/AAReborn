using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdBodyMotion
{
    private LegBinding BindLeg(Side side, Func<string, string?, Channel> read, MmdTrackLookup lookup)
    {
        Joint thigh = Bone($"Upleg{side.Native}_010");
        Joint shin = Bone($"Leg{side.Native}_01");
        Joint ankle = Ankle(_rig, side.Native);
        Joint? toe = OptionalBone($"Toes{side.Native}_01");
        Basis thighInverse = thigh.WorldRest.Inverse();
        Channel parent = read(side.Japanese + "足IK親", side.Japanese + "足ＩＫ親");
        Channel foot = read(side.Japanese + "足ＩＫ", side.Japanese + "足IK");
        Channel ankleFk = read(side.Japanese + "足首", null);

        var leg = new LegBinding
        {
            Thigh = thigh,
            Shin = shin,
            Ankle = ankle,
            Toe = toe ?? Joint.Missing,
            Kneecap = OptionalBone($"Hiza{side.Native}_01") ?? Joint.Missing,
            UpperHip = OptionalBone($"UplegDD{side.Native}_010") ?? Joint.Missing,
            OuterHip = OptionalBone($"UplegDD{side.Native}_020") ?? Joint.Missing,
            ThighParentRest = _rig.GetBoneGlobalRest(thigh.Parent).Basis,
            RestForward = thighInverse * Vector3.Back,
            RestLateral = thighInverse * Vector3.Right,
            IkParentOrigin = new Vector3(ankle.Origin.X, _root.Origin.Y, ankle.Origin.Z),
            IkParent = parent.Index,
            FootIk = foot.Index,
            AnkleFk = ankleFk.Index,
            ThighOffset = read(side.Japanese + "足D", null).Index,
            KneeOffset = read(side.Japanese + "ひざD", side.Japanese + "膝D").Index,
            AnkleOffset = read(side.Japanese + "足首D", null).Index,
            HasFootTarget = foot != Channel.Neutral || parent.HasMotion(true),
            HasFootOrientation = foot.HasMotion(false) || parent.HasMotion(false),
            FootSwitch = Switch("足")
        };

        Bind(thigh, new Influence(_waist, -1f), read("腰キャンセル" + side.Japanese, null), read(side.Japanese + "足", null));
        Bind(shin, read(side.Japanese + "ひざ", side.Japanese + "膝"));
        Bind(ankle, ankleFk);

        if (toe is { } toes)
        {
            leg.AnkleRestInverse = ankle.WorldRest.Inverse();
            leg.AnkleToToe = leg.AnkleRestInverse * (toes.Origin - ankle.Origin);
            leg.ToeIk = read(side.Japanese + "つま先ＩＫ", side.Japanese + "つま先IK").Index;
            leg.ToeSwitch = Switch("つま先");
            leg.ToeEnd = read(side.Japanese + "つま先", null).Index;
            Channel toeExtra = read(side.Japanese + "足先EX", null);
            // Standard rigs can key the visible toe directly. A separate EX track owns deformation when present.
            leg.ToeDeformation = toeExtra == Channel.Neutral ? leg.ToeEnd : toeExtra.Index;
        }

        return leg;

        VmdMotion.TrackView Switch(string joint)
        {
            VmdMotion.IkTrack? track = lookup.Ik(side.Japanese + joint + "ＩＫ", side.Japanese + joint + "IK");

            if (track is null)
                return default;

            _switches.Add(track);

            return track.Switches;
        }
    }

    private struct LegBinding
    {
        internal Joint Thigh, Shin, Ankle, Toe, Kneecap, UpperHip, OuterHip;
        internal Basis ThighParentRest, AnkleRestInverse;
        internal Vector3 RestForward, RestLateral, IkParentOrigin, AnkleToToe;
        internal int IkParent, FootIk, AnkleFk, ThighOffset, KneeOffset, AnkleOffset, ToeIk, ToeEnd, ToeDeformation;
        internal bool HasFootTarget, HasFootOrientation;
        internal VmdMotion.TrackView FootSwitch, ToeSwitch;
    }
}