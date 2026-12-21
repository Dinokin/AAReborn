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
    internal static Vector3 ResolveTarget(byte targetSourceId, Vector3 camera, in TargetAnchor anchor, Func<int, Vector3?> otherCharacterFrame)
    {
        return targetSourceId switch
        {
            (byte)TargetSource.Camera => camera,
            (byte)TargetSource.OtherEyes => otherCharacterFrame(OtherEyeFrame) ?? camera, // AS00_N_megane
            (byte)TargetSource.OtherPelvis => otherCharacterFrame(OtherPelvisFrame) ?? camera, // a01_J_Kokan_010
            >= FirstAuthoredTarget and <= LastAuthoredTarget => anchor.Resolve(targetSourceId - FirstAuthoredTarget),
            _ => camera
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

    internal Transform3D UpdateNeck(Transform3D global, Transform3D parent, Vector3 target, double delta)
    {
        Transform3D* poses = stackalloc Transform3D[]
        {
            global, parent
        };

        var input = new NativeFace.GazeInput(delta, _neckLimits, _previousNeck, target, 0, 0, _neckChanged);

        fixed (NativeFace.Controller* state = &_neckState)
        {
            NativeFace.Runtime->Neck(ref _neckClock, state, input, poses);
        }

        _neckChanged = 0;

        return poses[0];
    }

    internal EyePoses UpdateEyes(in EyeFrames frames, Vector3 target, double delta, float openness)
    {
        Transform3D* poses = stackalloc Transform3D[]
        {
            frames.Right, frames.Left, frames.RightParent, frames.LeftParent
        };

        var input = new NativeFace.GazeInput(delta, _cardEyeParameters ?? _eyeLimits, _previousEyes, target, _eyes.Convergence, openness, _eyesChanged);

        fixed (NativeFace.Controller* state = _eyeState)
        {
            NativeFace.Runtime->Eyes(ref _eyeClock, state, input, poses);
        }

        _eyesChanged = 0;

        return new EyePoses(poses[0], poses[1]);
    }

    internal readonly record struct TargetAnchor(LookTargets Targets, Transform3D Parent, Vector3 Center)
    {
        internal Vector3 Resolve(int index)
        {
            Transform3D anchor = Parent;
            NativeFace.Runtime->Target(ref anchor, Targets.Base, Targets.Offsets[index], Center);

            return anchor.Origin;
        }
    }

    internal readonly record struct EyeFrames(Transform3D Right, Transform3D RightParent, Transform3D Left, Transform3D LeftParent);

    private enum TargetSource : byte
    {
        Camera = 0,
        OtherEyes = 1,
        OtherPelvis = 2
    }

    internal readonly record struct EyePoses(Transform3D Right, Transform3D Left);
}

internal sealed unsafe class EyeHighlightShimmer
{
    private const uint InitialClock = 25;

    private NativeFace.Shimmer _state = new()
    {
        Clock = InitialClock
    };

    internal void Restart()
    {
        _state.Clock = InitialClock;
    }

    internal float Update(double delta) => NativeFace.Runtime->UpdateShimmer(ref _state, delta);
}