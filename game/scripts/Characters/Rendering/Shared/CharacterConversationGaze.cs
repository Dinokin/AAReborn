using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using Godot;
using static AAReborn.Formats.Original.CharacterGazeFormat;

namespace AAReborn.Characters.Rendering.Shared;

// Recovered from AA2Play.exe dee8451a1c7dab60703c0be9b0e01a82053f5e98dbcaf09f704cd440923d4517.
// Evidence: prototype/research/characters/gaze-semantics.md and matching full-static exports.
// This helper owns no scene processing: apply neck before propagating body/head, then eyes.
internal sealed unsafe class CharacterConversationGaze
{
    private const float ClosedEyeThreshold = 2;
    private const byte ClosedEyeSlot = 1;
    private const int CardEyeTrackingSlot = 1;
    private const float CardEyeTrackingGain = 2;
    private const byte FirstAuthoredTarget = 3;
    private const byte LastAuthoredTarget = 12;
    internal const float NarrowEyeScale = 0.800000011920929f;
    private const int OtherEyeFrame = 19;
    private const int OtherPelvisFrame = 26;
    private readonly NativeFace.Controller[] _eyeState = new NativeFace.Controller[2];
    private readonly Descriptor _eyes;
    private readonly Descriptor _neck;
    private NativeFace.Limits? _cardEyeParameters;
    private NativeFace.Clock _eyeClock;
    private NativeFace.Limits _eyeLimits;
    private int _eyesChanged;
    private int _neckChanged;
    private NativeFace.Clock _neckClock;
    private NativeFace.Limits _neckLimits;
    private NativeFace.Controller _neckState;
    private NativeFace.Limits _previousEyes;
    private NativeFace.Limits _previousNeck;
    private int _slot;

    internal CharacterConversationGaze(Descriptor eyes, Descriptor neck)
    {
        if (eyes.Targets.Length != 2 || neck.Targets.Length != 1)
            throw new ArgumentException("Eye and neck gaze descriptors have different target counts.");

        _eyes = eyes;
        _neck = neck;
        _eyeLimits = ParametersAt(eyes, _slot);
        _neckLimits = ParametersAt(neck, _slot);
    }

    internal string RightEyeName => _eyes.Targets[0];

    internal string LeftEyeName => _eyes.Targets[1];

    internal string NeckName => _neck.Targets[0];

    internal OriginalGazeRouting.Row SelectSelection(OriginalGazeRouting table, int selection, float eyeOpenness)
    {
        OriginalGazeRouting.Row route = table.At(selection, true);

        if (route.OverrideWhenClosed && eyeOpenness < ClosedEyeThreshold)
            route = route with
            {
                Slot = ClosedEyeSlot
            };

        SelectSlot(route.Slot);

        return route;
    }

    internal static LookTargets ReadLookTargets(byte[]? targetDatBytes)
    {
        if (targetDatBytes is not null)
            return CharacterGazeFormat.ReadLookTargets(targetDatBytes);

        // Native 0x5074E0 supplies offsets when the DAT is missing.
        Vector3[] positions = [new(0, 0, -2.5f), new(0, 0, 7), new(0, 1, 0), new(-1, 1, 0), new(-1, 0, 0), new(-1, -1, 0), new(0, -1, 0), new(1, -1, 0), new(1, 0, 0), new(1, 1, 0)];

        return new LookTargets(new Transform3D(Basis.Identity, new Vector3(0, -.3f, 3)), Array.ConvertAll(positions, targetOffset => new Transform3D(Basis.Identity, targetOffset)));
    }

    // 0x50C780/0x50C940: target 0 uses supplied camera; 1/2 use another character's cached frame.
    private static Vector3? ResolveTarget(byte targetSourceId, Func<int, Vector3?> otherCharacterFrame)
    {
        return targetSourceId switch
        {
            (byte)TargetSource.Camera => null,
            (byte)TargetSource.OtherEyes => otherCharacterFrame(OtherEyeFrame), // AS00_N_megane
            (byte)TargetSource.OtherPelvis => otherCharacterFrame(OtherPelvisFrame), // a01_J_Kokan_010
            _ => null
        };
    }

    private static NativeFace.Limits ParametersAt(Descriptor descriptor, int slot) => descriptor.Slots.TryGetValue(slot, out Parameters? parameters) ? new NativeFace.Limits(parameters) : default;

    internal void SelectSlot(int slot)
    {
        if (slot is < 0 or >= SlotCount || slot == _slot)
            return;

        _previousEyes = _eyeLimits;
        _previousNeck = _neckLimits;
        _eyeLimits = ParametersAt(_eyes, slot);
        _neckLimits = ParametersAt(_neck, slot);
        _slot = slot;
        _neckChanged = 1;
        _eyesChanged = 1;
    }

    internal void SelectCardEyes()
    {
        // AA2Edit 005242DF / 00525B86 select the eye-only slot without an entry fade.
        _slot = CardEyeTrackingSlot;
        _eyeLimits = ParametersAt(_eyes, _slot);
        _neckLimits = ParametersAt(_neck, _slot);

        _cardEyeParameters = _eyeLimits with
        {
            Gain = CardEyeTrackingGain
        };
    }

    internal void UpdateNeck(CharacterModel.ConversationPose pose, in NativeAnimation.View view, ref NativePlayback.ConversationState presentation, in NeckBinding binding)
    {
        Aim aim = binding.Aim;
        NativeAnimation.Neck neck = binding.Joint;
        Vector3? target = null;
        Transform3D basis, offset;

        if (UsesAnchor(aim.Source))
        {
            basis = aim.Targets.Base;
            offset = aim.Targets.Offsets[aim.Source - FirstAuthoredTarget];
            neck.Base = &basis;
            neck.Offset = &offset;
        }
        else
        {
            target = ResolveTarget(aim.Source, aim.OtherFrame);
            neck.Camera = target.HasValue ? 0 : 1;
        }

        var input = new NativeFace.GazeInput(view.Delta, _neckLimits, _previousNeck, target.GetValueOrDefault(), 0, 0, _neckChanged);

        fixed (NativeFace.Clock* clock = &_neckClock)
        {
            fixed (NativeFace.Controller* state = &_neckState)
            {
                neck.Clock = clock;
                neck.Controller = state;
                neck.Input = &input;

                if (pose.UpdateView(view, ref presentation, &neck))
                    _neckChanged = 0;
            }
        }
    }

    internal void UpdateEyes(NativeFace.EyeRig rig, in Aim aim, double delta, float openness)
    {
        Vector3? target = null;
        Transform3D basis, offset;

        if (UsesAnchor(aim.Source))
        {
            basis = aim.Targets.Base;
            offset = aim.Targets.Offsets[aim.Source - FirstAuthoredTarget];
            rig.Base = &basis;
            rig.Offset = &offset;
        }
        else
        {
            target = ResolveTarget(aim.Source, aim.OtherFrame);
            rig.Camera = target.HasValue ? 0 : 1;
        }

        var input = new NativeFace.GazeInput(delta, _cardEyeParameters ?? _eyeLimits, _previousEyes, target.GetValueOrDefault(), _eyes.Convergence, openness, _eyesChanged);

        fixed (NativeFace.Controller* state = _eyeState)
        {
            if (NativeFace.Runtime->Eyes(ref _eyeClock, state, ref input, rig) == 0)
                return;
        }

        _eyesChanged = 0;
    }

    internal static bool UsesAnchor(byte source) => source is >= FirstAuthoredTarget and <= LastAuthoredTarget;

    internal readonly record struct Aim(byte Source, LookTargets Targets, Func<int, Vector3?> OtherFrame);
    internal readonly record struct NeckBinding(NativeAnimation.Neck Joint, Aim Aim);

    private enum TargetSource : byte
    {
        Camera = 0,
        OtherEyes = 1,
        OtherPelvis = 2
    }
}

internal sealed unsafe class EyeHighlightShimmer
{
    private const uint InitialClock = 25;

    private NativeFace.Shimmer _state = new()
    {
        Clock = InitialClock
    };

    internal ref NativeFace.Shimmer State => ref _state;

    internal void Restart()
    {
        _state.Clock = InitialClock;
    }

    internal float Apply(double seconds, ulong rig, NativeFace.HighlightMode mode) => NativeFace.Runtime->UpdateShimmer(ref _state, seconds, rig, mode);
}