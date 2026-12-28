using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal sealed partial class EncounterMotion
{
    private const int PrimaryRoleFlag = 1;
    private const int SecondaryRoleFlag = 2;
    private const string Neck = "a01_J_Neck_03";

    private readonly Role _initiator;
    private readonly Role _recipient;
    private Role _feminineRole;
    private Role _primary;
    private EncounterStyle? _style;

    private EncounterMotion(Role primary, Role secondary, bool initiatorPrimary)
    {
        _primary = primary;
        _feminineRole = secondary;
        _initiator = initiatorPrimary ? primary : secondary;
        _recipient = initiatorPrimary ? secondary : primary;
        IntroMotionSlot = primary.Slot;
    }

    internal Node3D Initiator => _initiator.Model;

    // 0x483310 selects role 0 even when both participants use female models.
    private Role BodyRole => _feminineRole == _initiator ? _recipient : _initiator;

    internal Node3D Recipient => _recipient.Model;

    internal bool PrimaryActionBoundary => _primary.ActionBoundary;
    internal bool PrimarySoundBoundary => _primary.SoundBoundary;

    internal bool PrimarySlapBoundary => _primary.SlapBoundary;

    // 481F80 checks both authored endpoints after the shared clock samples both actors.
    internal bool EndingMotionFinished => _initiator.ReachedClipEnd && _recipient.ReachedClipEnd;

    internal bool HasRecoveryVariations => _primary.HasRecoveryVariations;

    internal void AnimateFace(bool initiator, CharacterFaceExpression expression, float eyes, float mouth, double delta)
    {
        Role role = initiator ? _initiator : _recipient;
        role.AnimateFace(expression, eyes, mouth, delta);
    }

    internal void ShowMouthLiquid(bool initiator)
    {
        Role role = initiator ? _initiator : _recipient;
        role.ShowMouthLiquid();
    }

    internal void RememberOralFinishes(bool initiatorHasMouthLiquid, bool recipientHasMouthLiquid)
    {
        _initiator.RestoreMouthLiquidOnReload = initiatorHasMouthLiquid;
        _recipient.RestoreMouthLiquidOnReload = recipientHasMouthLiquid;
    }

    private Role Opposite(Role role) => role == _initiator ? _recipient : _initiator;

    internal CharacterModel.EncounterOutfit ParticipantOutfit(bool initiator) => (initiator ? _initiator : _recipient).Outfit;

    internal bool ParticipantVisible(bool initiator) => (initiator ? _initiator : _recipient).DisplayVisible;

    internal CharacterModel.PreparedEncounterModels? TakeDialogueModels(bool initiator)
    {
        Role role = initiator ? _initiator : _recipient;

        if (role == BodyRole && _bodyRoleDisplayMode == BodyRoleDisplayMode.Translucent)
            role.ApplyDisplay(true, null);

        return role.DialogueModels;
    }

    internal CharacterModel.ConversationLiquid ParticipantLiquid(bool initiator)
    {
        Role role = initiator ? _initiator : _recipient;

        return new CharacterModel.ConversationLiquid(role.Member.Liquid.Skin.Snapshot(), CharacterModel.HasVisibleMouthLiquid(role.Model.GetNode<Node3D>("CharacterModel")));
    }

    private void SetPairMotion(RoleMotion primary, RoleMotion secondary, PositionPlayback playback = default)
    {
        Prepared preparedPrimary = primary.Role.Prepare(primary.Motion, primary.Outfit, animation: primary.Animation);
        Prepared preparedSecondary;

        try
        {
            preparedSecondary = secondary.Role.Prepare(secondary.Motion, secondary.Outfit, animation: secondary.Animation);
        }
        catch
        {
            preparedPrimary.Discard();

            throw;
        }

        // Move the stage after both models are ready and before either one's BPS bodies are registered.
        playback.PlaceActors?.Invoke();
        PhysicsReset reset = playback.PlaceActors is not null ? PhysicsReset.ClearSkirt : PhysicsReset.Rebuild;
        primary.Role.Commit(preparedPrimary, playback.FadeSeconds, reset);
        secondary.Role.Commit(preparedSecondary, playback.FadeSeconds, reset);
        primary.Role.ResetLoopSequence(primary.Motion.Sequence);
        secondary.Role.ResetLoopSequence(secondary.Motion.Sequence);
        _primary = primary.Role;
        Sample(0);
    }

    internal Vector3? FocusPoint(CameraFocusPoint point, bool initiatorFirst)
    {
        Role role = initiatorFirst ? _initiator : _recipient;

        if (role.Member.Gender != 1)
            role = role == _initiator ? _recipient : _initiator;

        Span<Vector3?> position = stackalloc Vector3?[1];
        ReadFocusPoints(role, [point], position);

        return position[0];
    }

    internal void ParticipantFocusPoints(bool initiator, ReadOnlySpan<CameraFocusPoint> points, Span<Vector3?> positions)
    {
        Role role = initiator ? _initiator : _recipient;

        if (role.DisplayVisible)
            ReadFocusPoints(role, points, positions);
        else
            positions.Clear();
    }

    private static void ReadFocusPoints(Role role, ReadOnlySpan<CameraFocusPoint> points, Span<Vector3?> positions)
    {
        positions.Clear();

        if (OriginalBodyFrames.FocusFrames(role.Member.Gender) is not { } frames)
            return;

        Span<CharacterSkeleton.JointPose> joints = stackalloc CharacterSkeleton.JointPose[points.Length];
        Span<int> slots = stackalloc int[points.Length];
        int remaining = points.Length;

        foreach (Node node in role.Model.FindChildren("*", "Node3D", true, false))
        {
            if (node is not CharacterSkeleton rig)
                continue;

            var count = 0;

            for (var slot = 0; slot < points.Length; slot++)
            {
                if (positions[slot].HasValue || rig.FindBone(frames[(int)points[slot]]) is not (>= 0 and var bone))
                    continue;

                slots[count] = slot;
                joints[count++] = new CharacterSkeleton.JointPose(bone, default);
            }

            if (count == 0)
                continue;

            Transform3D world = rig.GlobalTransform;
            rig.ReadGlobals(joints[..count]);

            for (var index = 0; index < count; index++)
            {
                int slot = slots[index];
                positions[slot] = world * (joints[index].Local * FocusOffset(points[slot]));
            }

            remaining -= count;

            if (remaining == 0)
                break;
        }

        static Vector3 FocusOffset(CameraFocusPoint point)
        {
            return point switch
            {
                CameraFocusPoint.Head => Vector3.Up,
                CameraFocusPoint.Chest => new Vector3(0, .5f, .5f),
                CameraFocusPoint.Pelvis => new Vector3(0, -.5f, 0),
                _ => throw new ArgumentOutOfRangeException(nameof(point))
            };
        }
    }

    internal void Advance(ref EncounterClock clock, double delta, EncounterPhase phase, Vector2 durations)
    {
        bool matched = phase == EncounterPhase.Recovery || _style is { Category: >= (int)EncounterStyleCategory.CaressClimax };
        Role first = matched ? _primary : _initiator;
        bool advanceFirst = first.ActiveLoop is not null;
        bool advanceSecond = !matched && _recipient.ActiveLoop is not null;

        var tick = new EncounterTick
        {
            Durations = durations,
            First = advanceFirst ? first.Tick : advanceSecond ? _recipient.Tick : default,
            Second = advanceFirst && advanceSecond ? _recipient.Tick : default,
            Count = (advanceFirst ? 1 : 0) + (advanceSecond ? 1 : 0)
        };

        clock.Advance(delta, phase, ref tick);

        if (advanceFirst)
            first.Clock = tick.First.Clock;

        if (advanceSecond)
            _recipient.Clock = advanceFirst ? tick.Second.Clock : tick.First.Clock;
    }

    internal void Sample(double elapsed, bool advanceClock = true)
    {
        if (_style is { Category: >= (int)EncounterStyleCategory.CaressClimax })
        {
            _primary.SampleCurrent(elapsed, advanceClock);
            Role secondary = _primary == _initiator ? _recipient : _initiator;
            secondary.SampleMatching(_primary);

            return;
        }

        _initiator.SampleCurrent(elapsed, advanceClock);
        _recipient.SampleCurrent(elapsed, advanceClock);
    }

    internal void SampleLoop(double elapsed, float variation, float axis)
    {
        if (_style is { Category: >= (int)EncounterStyleCategory.CaressClimax })
        {
            _primary.SampleLoop(elapsed, variation, axis);
            Role secondary = _primary == _initiator ? _recipient : _initiator;
            secondary.SampleMatching(_primary);

            return;
        }

        _initiator.SampleLoop(elapsed, variation, axis);
        _recipient.SampleLoop(elapsed, variation, axis);
    }

    internal float RecoveryVariationDuration(bool useSecondVariation) => _primary.VariationDuration(useSecondVariation);

    internal void SampleRecovery(double elapsed, double variationElapsed, bool useSecondVariation, float variationWeight)
    {
        float frame = _primary.VariationFrame(variationElapsed, useSecondVariation);
        _primary.SampleLoop(elapsed, variationWeight, useSecondVariation ? 0 : 1, frame);
        Role secondary = _primary == _initiator ? _recipient : _initiator;
        secondary.SampleMatching(_primary);
    }

    private sealed class LoopSequence(string archive, Motion initial, int voiceSlot)
    {
        internal int VoiceSlot { get; } = voiceSlot;
        internal Motion Initial { get; } = initial;
        internal Dictionary<int, MotionSet> Clips { get; } = [];

        internal MotionSet? RestartAt(string requestedArchive, string member, int slot)
        {
            if (requestedArchive != archive || Initial.Member != member || !Clips.TryGetValue(slot, out MotionSet? clip))
                return null;

            if (slot == Initial.Slot)
                return clip;

            // The starting slot sets the fitting pose and the sound boundary for the restarted sequence.
            var restarted = new LoopSequence(archive, clip.Main, VoiceSlot);

            while (!restarted.Clips.ContainsKey(clip.Main.Slot))
            {
                restarted.Clips.Add(clip.Main.Slot, clip with
                {
                    Sequence = restarted
                });

                if (clip.Main.Cycles == 0 || clip.Main.NextSlot is not { } next)
                    break;

                clip = Clips[next];
            }

            return restarted.Clips[slot];
        }
    }

    private readonly record struct RoleMotion(Role Role, MotionSet Motion, CharacterModel.EncounterOutfit Outfit, BodyAnimation Animation = default);

    private sealed record MotionSet(Motion Main, Motion? FirstVariation = null, Motion? SecondVariation = null, LoopSequence? Sequence = null);
}