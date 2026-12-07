using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdBodyMotion
{
    private sealed class Leg
    {
        private const float MinimumReach = 0.00001f;
        private readonly MmdBodyMotion _body;
        private readonly Joint _thigh;
        private readonly Joint _shin;
        private readonly Joint _ankle;
        private readonly Joint? _toe;
        private readonly Joint? _kneecap;
        private readonly Joint? _upperHip;
        private readonly Joint? _outerHip;
        private readonly int _thighParent;
        private readonly Channel _ikParent;
        private readonly Channel _footIk;
        private readonly Channel _toeIk;
        private readonly VmdMotion.IkTrack? _footSwitch;
        private readonly VmdMotion.IkTrack? _toeSwitch;
        private readonly Vector3 _ikParentOrigin;
        private readonly Vector3 _restForward;
        private readonly Vector3 _restLateral;

        internal int SwitchCount => (_footSwitch is null ? 0 : 1) + (_toeSwitch is null ? 0 : 1);
        internal Vector3 HipPosition => _body._rig.GetBoneGlobalPose(_thigh.Index).Origin;
        internal int LastSwitchFrame => Math.Max(_footSwitch?.LastFrame ?? 0, _toeSwitch?.LastFrame ?? 0);

        internal Leg(MmdBodyMotion body, Side side, Func<string, string?, Channel> read, IReadOnlyDictionary<string, VmdMotion.IkTrack> switches)
        {
            _body = body;
            _thigh = body.Bone($"Upleg{side.Native}_010");
            _shin = body.Bone($"Leg{side.Native}_01");
            _ankle = Ankle(body._rig, side.Native);
            _toe = body.OptionalBone($"Toes{side.Native}_01");
            _kneecap = body.OptionalBone($"Hiza{side.Native}_01");
            _upperHip = body.OptionalBone($"UplegDD{side.Native}_010");
            _outerHip = body.OptionalBone($"UplegDD{side.Native}_020");
            _thighParent = body._rig.GetBoneParent(_thigh.Index);
            var thighInverse = _thigh.WorldRest.Inverse();
            _restForward = thighInverse * Vector3.Back;
            _restLateral = thighInverse * Vector3.Right;
            _ikParentOrigin = new(_ankle.Origin.X, body._root.Origin.Y, _ankle.Origin.Z);
            _ikParent = read(side.Japanese + "足IK親", side.Japanese + "足ＩＫ親");
            _footIk = read(side.Japanese + "足ＩＫ", side.Japanese + "足IK");
            _footSwitch = Switch("足");
            _toeIk = Channel.Neutral;
            body.Bind(_thigh, new Influence(body._waist, -1f), read(side.Japanese + "足", null));
            body.Bind(_shin, read(side.Japanese + "ひざ", side.Japanese + "膝"));
            body.Bind(_ankle, read(side.Japanese + "足首", null));
            if (_toe is not null)
            {
                _toeIk = read(side.Japanese + "つま先ＩＫ", side.Japanese + "つま先IK");
                _toeSwitch = Switch("つま先");
                body.Bind(_toe, read(side.Japanese + "足先EX", side.Japanese + "つま先"));
            }

            VmdMotion.IkTrack? Switch(string joint)
            {
                return switches.GetValueOrDefault(side.Japanese + joint + "ＩＫ") ?? switches.GetValueOrDefault(side.Japanese + joint + "IK");
            }
        }

        internal void Apply(float frame)
        {
            var footController = _body._parent.Pose.Around(_body._root.Origin) * _ikParent.Pose.Around(_ikParentOrigin) * _footIk.Pose.Around(_ankle.Origin);
            if (_footSwitch?.Sample(frame) != false)
                Solve(footController * _ankle.Origin);

            if (_toe is { } toe && _toeSwitch?.Sample(frame) != false)
                Aim(_ankle.Index, toe.Index, footController * (toe.Origin + _toeIk.Pose.Position));

            var rig = _body._rig;
            var thighRotation = _thigh.ReadRotationDelta(rig);
            if (_upperHip is { } upperHip)
                PoseHipHelper(upperHip, thighRotation);

            if (_outerHip is { } outerHip)
                PoseHipHelper(outerHip, Quaternion.Identity.Slerp(thighRotation, 0.5f));

            _kneecap?.Apply(rig, new(Vector3.Zero, Quaternion.Identity.Slerp(_shin.ReadRotationDelta(rig), 0.5f)));
        }

        private void PoseHipHelper(Joint helper, Quaternion rotation)
        {
            // These skin joints are siblings of the thigh and must orbit its pivot.
            Vector3 offset = helper.Origin - _thigh.Origin;
            helper.Apply(_body._rig, new(rotation * offset - offset, rotation));
        }

        private void Solve(Vector3 target)
        {
            var rig = _body._rig;
            var parent = rig.GetBoneGlobalPose(_thighParent);
            var inverse = parent.AffineInverse();
            var thigh = rig.GetBonePose(_thigh.Index);
            Vector3 knee = inverse * rig.GetBoneGlobalPose(_shin.Index).Origin;
            Vector3 ankle = inverse * rig.GetBoneGlobalPose(_ankle.Index).Origin;
            Vector3 reach = inverse * target - thigh.Origin;
            float distance = reach.Length();
            Vector3 direction = distance > MinimumReach ? reach / distance : (ankle - thigh.Origin).Normalized();
            float upperLength = thigh.Origin.DistanceTo(knee);
            float lowerLength = knee.DistanceTo(ankle);
            float bounded = Mathf.Clamp(distance, Mathf.Max(Mathf.Abs(upperLength - lowerLength), MinimumReach), upperLength + lowerLength);
            float along = (upperLength * upperLength - lowerLength * lowerLength + bounded * bounded) / (2f * bounded);
            float perpendicular = Mathf.Sqrt(Mathf.Max(upperLength * upperLength - along * along, 0f));
            Vector3 bend = direction.Cross(thigh.Basis * _restLateral);
            if (bend.LengthSquared() < MinimumReach)
            {
                Vector3 forward = thigh.Basis * _restForward;
                bend = forward - direction * forward.Dot(direction);
            }

            Vector3 desiredKnee = thigh.Origin + direction * along + bend.Normalized() * perpendicular;
            Aim(_thigh.Index, _shin.Index, parent * desiredKnee);
            Aim(_shin.Index, _ankle.Index, parent * (thigh.Origin + direction * bounded));
        }

        private void Aim(int joint, int end, Vector3 target)
        {
            var rig = _body._rig;
            var inverse = rig.GetBoneGlobalPose(rig.GetBoneParent(joint)).AffineInverse();
            var pivot = rig.GetBonePosePosition(joint);
            Vector3 current = inverse * rig.GetBoneGlobalPose(end).Origin - pivot;
            Vector3 desired = inverse * target - pivot;
            if (desired.LengthSquared() <= MinimumReach * MinimumReach)
                return;

            var correction = new Quaternion(current.Normalized(), desired.Normalized());
            rig.SetBonePoseRotation(joint, (correction * rig.GetBonePoseRotation(joint)).Normalized());
        }
    }
}
