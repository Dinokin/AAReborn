using AAReborn.Characters;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering.Characters.Shared;

namespace AAReborn.Rendering.Characters.LowDetail;

internal sealed record CampusAvatarCheckpoint(CampusMotionCheckpoint Body, CampusAvatar.Gait Gait, CampusGesture? Gesture, float Rate)
{
    internal CampusEyeExpression Eyes { get; init; }
    internal CampusHairCheckpoint[] Hair { get; init; } = [];
}

public partial class CampusAvatar
{
    private readonly List<CampusHairPhysics> _hairPhysics = [];
    private float _animationRate = 1;
    private CampusMotion.FrameRequest _bodyMotion;
    private Gait _gait;
    private CampusGesture? _gesture;
    private CampusHairPhysics.Hair[] _hairBindings = [];
    private CampusMotion.Head _headBinding;
    private CampusMotion _motion = null!;
    private int? _motionActivity;
    private int? _motionPartner;
    private double _motionTimeRemainder;

    internal int BodyAnimationSlot => _motion.CurrentSlot;
    internal bool SamplesOriginal => UsesOriginal && ActorVisible;
    internal ref readonly CampusMotion.FrameRequest BodyMotion => ref _bodyMotion;

    internal float StandingPhaseDegrees
    {
        get => _motion.StandingPhaseDegrees;
        set => _motion.StandingPhaseDegrees = value;
    }

    internal void ApplyMotion(CampusActorMotion motion, bool selectGesture = false)
    {
        SetAnimationRate(motion.Rate);

        if (motion.Walking && motion.Running)
            SetRunning(true);
        else
            SetWalking(motion.Walking);

        if (motion.Gesture is { } gesture)
        {
            if (selectGesture || _gesture != gesture)
                PlayGesture(gesture);
        }
        else
        {
            ClearGesture();
        }

        SetEyeExpression(motion.EyeExpression);

        if (_motionActivity != motion.Action)
        {
            SetMeta("activity", motion.Action);
            _motionActivity = motion.Action;
        }

        if (_motionPartner != motion.Partner)
        {
            SetMeta("partner_seat", motion.Partner);
            _motionPartner = motion.Partner;
        }
    }

    private void PrepareHairBindings()
    {
        if (_hairPhysics.Count == 0)
            return;

        _hairBindings = GC.AllocateArray<CampusHairPhysics.Hair>(_hairPhysics.Count, true);

        for (var index = 0; index < _hairBindings.Length; index++)
            _hairBindings[index] = _hairPhysics[index].Binding();
    }

    private void BindHair()
    {
        if (ActorVisible && _hairBindings.Length != 0)
            InitializeHair();

        _bodyMotion = _motion.Request(_animationRate, _headBinding, _hairBindings);
    }

    private void InitializeHair()
    {
        foreach (CampusHairPhysics physics in _hairPhysics)
            physics.Initialize();
    }

    private void ResumeOriginal(CharacterSkeleton rig)
    {
        // The clock advanced without the rig. Place the head before seeding hair at its new world position.
        CampusMotion.SamplePoses([_motion.Request(_animationRate, _headBinding, [])]);
        rig.PublishPose();
    }

    internal void KeepStandingPhase(CampusAvatar previous)
    {
        _motion.KeepStandingPhase(previous._motion);
    }

    internal CampusAvatarCheckpoint CaptureCheckpoint()
    {
        return new CampusAvatarCheckpoint(_motion.CaptureCheckpoint(), _gait, _gesture, _animationRate)
        {
            Eyes = _eyeExpression,
            Hair = _bodyMotion.HairCount == 0 || !ActorVisible ? [] : _hairPhysics.Select(physics => physics.CaptureCheckpoint()).ToArray()
        };
    }

    internal void RestoreCheckpoint(CampusAvatarCheckpoint checkpoint)
    {
        _gait = checkpoint.Gait;
        _gesture = checkpoint.Gesture;
        SetAnimationRate(checkpoint.Rate);
        SetEyeExpression(checkpoint.Eyes);
        bool sample = SamplesOriginal;
        _motion.RestoreCheckpoint(checkpoint.Body, !sample);

        if (!sample)
            return;

        _head.GetParent<CharacterSkeleton>().PublishPose();

        if (_hairPhysics.Count != checkpoint.Hair.Length)
            return;

        for (var index = 0; index < _hairPhysics.Count; index++)
            _hairPhysics[index].RestoreCheckpoint(checkpoint.Hair[index]);
    }

    internal void SetWalking(bool walking)
    {
        Gait requestedGait = walking ? Gait.Walk : Gait.Idle;
        SetGait(requestedGait);
    }

    internal void SetRunning(bool running)
    {
        Gait requestedGait = running ? Gait.Run : Gait.Idle;
        SetGait(requestedGait);
    }

    internal bool HasGesture(CampusGesture gesture) => GestureDuration(gesture) > 0;

    internal void SetAnimationRate(float rate)
    {
        if (_animationRate == rate)
            return;

        _animationRate = rate;

        _bodyMotion = _bodyMotion with
        {
            Rate = rate
        };
    }

    internal double GestureDuration(CampusGesture gesture) => _motion.GestureDuration(gesture);

    internal static double ReadGestureDuration(RosterMember member, CampusGesture gesture)
    {
        if (member.ModelCard is not { } card)
            return 0;

        Span<byte> appearance = card.AsSpan(RosterCard.PreviewLength(card));
        bool male = member.ModelGender == 0;
        int motionVariant = male ? RosterCard.ReadCampusBodyVariantField(appearance, false) : appearance[OriginalCardFields.Figure];
        string motionName = MotionAssetName(male, motionVariant);
        var overrides = CardModelOverrides.FromMember(member);

        return CampusMotion.ReadGestureDuration(CharacterModel.ReadModelBytes(PlayPack, motionName, null, overrides), gesture);
    }

    private static string MotionAssetName(bool male, int bodyVariant) => male ? FormattableString.Invariant($"LS00_00_{bodyVariant:D2}_00.xa") : FormattableString.Invariant($"LA00_00_00_{bodyVariant:D2}.xa");

    internal void PlayGesture(CampusGesture gesture)
    {
        if (!HasGesture(gesture))
            return;

        _gesture = gesture;
        _gait = Gait.Idle;

        if (IsInsideTree())
            PlayMotion();
    }

    internal void ClearGesture()
    {
        SetEyeExpression(CampusEyeExpression.Neutral);

        if (_gesture is null)
            return;

        _gesture = null;

        if (IsInsideTree())
            PlayMotion();
    }

    private void SetGait(Gait gait)
    {
        if (_gait == gait)
            return;

        _gait = gait;
        SetEyeExpression(CampusEyeExpression.Neutral);

        if (gait != Gait.Idle)
            _gesture = null;

        if (IsInsideTree())
            PlayMotion();
    }

    private void PlayMotion(bool initial = false)
    {
        int slot = _gait switch
        {
            Gait.Run => _motion.Locomotion.Running,
            Gait.Walk => _motion.Locomotion.Walking,
            Gait.Idle when _gesture is { } gesture => (int)gesture,
            Gait.Idle => _motion.Locomotion.Standing,
            _ => throw new InvalidOperationException($"Unknown campus gait '{_gait}'.")
        };

        if (!_motion.Select(slot) && !initial)
            return;

        if (SamplesOriginal)
            CampusMotion.Submit([_motion.Request(_animationRate, _headBinding, [])], 0);
        else
            CampusMotion.AdvanceClocks([_motion.Request(_animationRate, UsesOriginal ? _headBinding : default, [])], 0);

        GC.KeepAlive(this);
    }

    internal enum Gait
    {
        Idle = 0,
        Walk = 1,
        Run = 2
    }
}