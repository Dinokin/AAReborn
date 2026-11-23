using Godot;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using static AAReborn.Formats.Original.CharacterGazeFormat;

namespace AAReborn.Characters.Rendering.Shared;

// Recovered from AA2Play.exe dee8451a1c7dab60703c0be9b0e01a82053f5e98dbcaf09f704cd440923d4517.
// Evidence: prototype/research/characters/gaze-semantics.md and matching full-static exports.
// This helper owns no scene processing: apply neck before propagating body/head, then eyes.
internal sealed class CharacterConversationGaze
{
    private const float ClosedEyeThreshold = 2;
    private const byte ClosedEyeSlot = 1;
    private const int CardEyeTrackingSlot = 1;
    private const float CardEyeTrackingGain = 2;
    private const byte FirstAuthoredTarget = 3;
    private const byte LastAuthoredTarget = 12;
    private const float EyeSeparation = 0.25f;
    private const float DampedGainScale = 0.004999999888241291f;
    private const float BoundedScaleHalf = 0.5f;
    private const float BoundedMaximumDistance = 50;
    private const float BoundedDistanceReciprocal = 0.02f;
    private const double MinimumAxisSquared = 0.0010000000474974513;
    private const float NarrowEyeScale = 0.800000011920929f;
    private const int MillisecondsPerSecond = 1000;
    private const int MaximumOpenness = 9;
    private const int OtherEyeFrame = 19;
    private const int OtherPelvisFrame = 26;
    private const float NoAngleCap = -1;
    private const float UnboundedYaw = -1;

    private enum TargetSource : byte
    {
        Camera = 0,
        OtherEyes = 1,
        OtherPelvis = 2
    }

    internal readonly record struct EyePoses(Transform3D Right, Transform3D Left);
    private readonly record struct RegionResult(bool Inside, int Sign);
    private readonly record struct AxisResult(Basis Rotation, Vector3 Axis, float Angle);

    internal OriginalGazeRouting.Row SelectSelection(OriginalGazeRouting table, int selection, bool highDetail, float eyeOpenness)
    {
        var route = table.At(selection, highDetail);
        if (route.OverrideWhenClosed && eyeOpenness < ClosedEyeThreshold)
        {
            route = route with
            {
                Slot = ClosedEyeSlot
            };
        }

        SelectSlot(route.Slot);

        return route;
    }

    internal static LookTargets ReadLookTargets(byte[]? targetDatBytes)
    {
        if (targetDatBytes is not null)
            return CharacterGazeFormat.ReadLookTargets(targetDatBytes);

        // Native 0x5074E0 supplies offsets when the DAT is missing.
        Vector3[] positions = [new(0, 0, -2.5f), new(0, 0, 7), new(0, 1, 0), new(-1, 1, 0), new(-1, 0, 0),
            new(-1, -1, 0), new(0, -1, 0), new(1, -1, 0), new(1, 0, 0), new(1, 1, 0)];

        return new LookTargets(
            new Transform3D(Basis.Identity, new Vector3(0, -.3f, 3)),
            Array.ConvertAll(positions, targetOffset => new Transform3D(Basis.Identity, targetOffset)));
    }

    // 0x50C780/0x50C940: target 0 uses supplied camera; 1/2 use another character's cached frame.
    internal static Vector3 ResolveTarget(
        byte targetSourceId,
        Vector3 camera,
        LookTargets targets,
        Transform3D anchor,
        Func<int, Vector3?>? otherCharacterFrame = null)
    {
        return targetSourceId switch
        {
            (byte)TargetSource.Camera => camera,
            (byte)TargetSource.OtherEyes => otherCharacterFrame?.Invoke(OtherEyeFrame) ?? camera, // AS00_N_megane
            (byte)TargetSource.OtherPelvis => otherCharacterFrame?.Invoke(OtherPelvisFrame) ?? camera, // a01_J_Kokan_010
            >= FirstAuthoredTarget and <= LastAuthoredTarget => (anchor * targets.Base * targets.Offsets[targetSourceId - FirstAuthoredTarget]).Origin,
            _ => camera,
        };
    }

    private static readonly Parameters EmptyParameters = new();

    private readonly Descriptor _eyes;
    private readonly Descriptor _neck;
    private Parameters? _cardEyeParameters;
    private readonly Controller _neckState = new();
    private readonly Controller _right = new();
    private readonly Controller _left = new();
    private int _slot;
    private int _previousSlot;
    private bool _neckChanged;
    private bool _eyesChanged;
    private bool _eyesRegion;
    private bool _eyesAway;
    private readonly Clock _eyeClock = new();
    private bool _eyeTransition;
    private float _eyeDistance;
    private readonly MillisecondDelta _neckMilliseconds = new();
    private readonly MillisecondDelta _eyeMilliseconds = new();

    internal string RightEyeName
    {
        get
        {
            return _eyes.Targets[0];
        }
    }

    internal string LeftEyeName
    {
        get
        {
            return _eyes.Targets[1];
        }
    }

    internal string NeckName
    {
        get
        {
            return _neck.Targets[0];
        }
    }

    internal int Slot
    {
        get
        {
            return _slot;
        }
    }

    internal CharacterConversationGaze(Descriptor eyes, Descriptor neck)
    {
        if (eyes.Targets.Length != 2 || neck.Targets.Length != 1)
        {
            throw new ArgumentException("Eye and neck gaze descriptors have different target counts.");
        }

        _eyes = eyes;
        _neck = neck;
    }

    internal static Descriptor ReadEyes(byte[] eyeDescriptorBytes)
    {
        return CharacterGazeFormat.ReadEyes(eyeDescriptorBytes);
    }

    internal static Descriptor ReadNeck(byte[] neckDescriptorBytes)
    {
        return CharacterGazeFormat.ReadNeck(neckDescriptorBytes);
    }

    private static Parameters ParametersAt(Descriptor descriptor, int slot)
    {
        return descriptor.Slots.GetValueOrDefault(slot, EmptyParameters);
    }

    private static Parameters MirrorYaw(Parameters parameters)
    {
        return parameters with
        {
            YawNegative = -parameters.YawPositive,
            YawPositive = -parameters.YawNegative
        };
    }

    internal void SelectSlot(int slot)
    {
        if (slot is < 0 or >= SlotCount || slot == _slot)
        {
            return;
        }

        _previousSlot = _slot;
        _slot = slot;
        _neckChanged = _eyesChanged = true;
    }

    internal void SelectCardEyes()
    {
        // AA2Edit 005242DF / 00525B86 select the eye-only slot without an entry fade.
        _slot = CardEyeTrackingSlot;
        _cardEyeParameters = ParametersAt(_eyes, CardEyeTrackingSlot) with
        {
            Gain = CardEyeTrackingGain
        };
    }

    internal Transform3D UpdateNeck(
        Transform3D authoredLocal,
        Transform3D parentGlobal,
        Vector3 targetModel,
        double delta)
    {
        uint dt = _neckMilliseconds.Advance(delta);
        var neckParameters = ParametersAt(_neck, _slot);
        _neckState.Initialize(authoredLocal);
        if (_neckChanged)
        {
            _neckChanged = false;
            global::AAReborn.Characters.Rendering.Shared.CharacterConversationGaze.Controller neckController = _neckState;
            Parameters previousNeckParameters = ParametersAt(_neck, _previousSlot);
            neckController.Select(
                previousNeckParameters,
                neckParameters,
                authoredLocal,
                parentGlobal,
                targetModel,
                0);
        }
        var neckPose = _neckState.Update(
            neckParameters,
            authoredLocal,
            parentGlobal,
            targetModel,
            0,
            dt);
        // 0x5C9A30 restores the original local row lengths after orientation mutation.
        if (neckParameters.Algorithm != GazeAlgorithm.Unchanged || _neckState.Transition)
        {
            var unitBasis = UnitBasis(neckPose.Basis);
            var scale = Lengths(authoredLocal.Basis);
            neckPose.Basis = unitBasis * Basis.FromScale(scale);
        }

        neckPose.Origin = authoredLocal.Origin;

        return neckPose;
    }

    internal EyePoses UpdateEyes(
        Transform3D rightLocal,
        Transform3D rightParent,
        Transform3D leftLocal,
        Transform3D leftParent,
        Vector3 targetModel,
        double delta,
        float openness)
    {
        _right.Initialize(rightLocal);
        _left.Initialize(leftLocal);
        uint dt = _eyeMilliseconds.Advance(delta);
        var selectedEyeParameters = _cardEyeParameters ?? ParametersAt(_eyes, _slot);
        var lp = MirrorYaw(selectedEyeParameters);
        // 0x5CAE23..5CAFD5 transforms (.25,0,0,0) through the left parent.
        var separation = leftParent.Basis * new Vector3(EyeSeparation, 0, 0);
        var rightTarget = targetModel - separation;
        var leftTarget = targetModel + separation;
        var rightOrigin = (rightParent * rightLocal).Origin;
        var leftOrigin = (leftParent * leftLocal).Origin;
        _eyeDistance = rightOrigin.Lerp(leftOrigin, 0.5f).DistanceTo(rightTarget);
        float rc = -_eyes.Convergence, lc = _eyes.Convergence;
        if (_eyesChanged)
        {
            _eyesChanged = false;
            var previousEyeParameters = ParametersAt(_eyes, _previousSlot);
            global::AAReborn.Characters.Rendering.Shared.CharacterConversationGaze.Clock eyeTransitionClock = _eyeClock;
            uint slotTransitionMilliseconds = selectedEyeParameters.Algorithm == GazeAlgorithm.Damped ? 0 : previousEyeParameters.Duration;
            eyeTransitionClock.Reset(slotTransitionMilliseconds, previousEyeParameters.Delay);
            _eyeTransition = _eyeClock.Active;
            _right.PreviousPose = _right.CurrentPose;
            _left.PreviousPose = _left.CurrentPose;
            _right.Damped = _right.CurrentPose;
            _left.Damped = _left.CurrentPose;
            _eyesAway = false;
            // Setup evaluates against the outgoing record before committing the new slot.
            bool eyesRegion = RegionAtOrigin(
                previousEyeParameters,
                rightLocal.Origin,
                rightParent,
                rightTarget,
                rc,
                true).Inside;
            if (!eyesRegion)
            {
                var mirroredPrevious = MirrorYaw(previousEyeParameters);
                eyesRegion = RegionAtOrigin(
                    mirroredPrevious,
                    leftLocal.Origin,
                    leftParent,
                    leftTarget,
                    lc,
                    true).Inside;
            }
            _eyesRegion = eyesRegion;
            if (selectedEyeParameters.Algorithm == GazeAlgorithm.Averted)
            {
                global::Godot.Vector3 rightYawAxis = Vector3.Up;
                float rightPreviousYaw = _right.Side ? previousEyeParameters.YawNegative : previousEyeParameters.YawPositive;
                global::Godot.Basis rightPreviousYawBasis = new Basis(rightYawAxis,
                    rightPreviousYaw);
                var rightCandidate = new Transform3D(rightPreviousYawBasis, rightLocal.Origin);
                var leftPrevious = MirrorYaw(previousEyeParameters);
                global::Godot.Vector3 leftYawAxis = Vector3.Up;
                float leftPreviousYaw = _left.Side ? leftPrevious.YawNegative : leftPrevious.YawPositive;
                global::Godot.Basis leftPreviousYawBasis = new Basis(leftYawAxis,
                    leftPreviousYaw);
                var leftCandidate = new Transform3D(leftPreviousYawBasis, leftLocal.Origin);
                if (Region(
                    previousEyeParameters,
                    rightCandidate,
                    rightParent,
                    rightTarget,
                    rc,
                    false,
                    divideByDistance: true,
                    _eyeDistance).Inside ||
                    Region(
                        leftPrevious,
                        leftCandidate,
                        leftParent,
                        leftTarget,
                        lc,
                        false,
                        divideByDistance: true,
                        _eyeDistance).Inside)
                {
                    _right.Side = !_right.Side;
                    _left.Side = !_left.Side;
                }
            }
        }

        var rightPose = _right.CurrentPose;
        var leftPose = _left.CurrentPose;
        if (_eyeTransition)
        {
            // The native wrapper evaluates a copied controller with record gain temporarily zero.
            var rightParameters = selectedEyeParameters with
            {
                Gain = 0
            };
            var leftParameters = lp with
            {
                Gain = 0
            };
            (rightPose, leftPose) = EyeAlgorithm(
                rightParameters,
                leftParameters,
                rightLocal,
                rightParent,
                leftLocal,
                leftParent,
                rightTarget,
                leftTarget,
                rc,
                lc,
                dt,
                mutateState: false);
            rightPose = CorrectOpenness(rightPose, selectedEyeParameters, openness);
            leftPose = CorrectOpenness(leftPose, lp, openness);
            _right.Cached = rightPose;
            _left.Cached = leftPose;
            float transitionWeight = _eyeClock.Advance(dt);
            _eyeTransition = _eyeClock.Active;
            rightPose = _right.PreviousPose.InterpolateWith(rightPose, transitionWeight);
            leftPose = _left.PreviousPose.InterpolateWith(leftPose, transitionWeight);
            if (selectedEyeParameters.Algorithm is GazeAlgorithm.Region or GazeAlgorithm.ImmediateRegion)
            {
                bool copiedRegion = RegionAtOrigin(
                    selectedEyeParameters,
                    rightPose.Origin,
                    rightParent,
                    rightTarget,
                    rc,
                    true).Inside ||
                    RegionAtOrigin(
                        lp,
                        leftPose.Origin,
                        leftParent,
                        leftTarget,
                        lc,
                        true).Inside;
                if (copiedRegion != _eyesRegion)
                {
                    // 0x5CCFxx compares the copied region flag after blending, then dispatches live state.
                    _right.CurrentPose = rightPose;
                    _left.CurrentPose = leftPose;
                    (rightPose, leftPose) = EyeAlgorithm(
                        selectedEyeParameters,
                        lp,
                        rightPose,
                        rightParent,
                        leftPose,
                        leftParent,
                        rightTarget,
                        leftTarget,
                        rc,
                        lc,
                        dt,
                        mutateState: true);
                    rightPose = CorrectOpenness(rightPose, selectedEyeParameters, openness);
                    leftPose = CorrectOpenness(leftPose, lp, openness);
                }
            }
        }
        else
        {
            (rightPose, leftPose) = EyeAlgorithm(
                selectedEyeParameters,
                lp,
                rightLocal,
                rightParent,
                leftLocal,
                leftParent,
                rightTarget,
                leftTarget,
                rc,
                lc,
                dt,
                mutateState: true);
            rightPose = CorrectOpenness(rightPose, selectedEyeParameters, openness);
            leftPose = CorrectOpenness(leftPose, lp, openness);
        }
        rightPose.Origin = rightLocal.Origin;
        leftPose.Origin = leftLocal.Origin;
        _right.CurrentPose = rightPose;
        _left.CurrentPose = leftPose;

        return new EyePoses(rightPose, leftPose);
    }

    private EyePoses EyeAlgorithm(
        Parameters rightEyeParameters,
        Parameters lp,
        Transform3D rightLocalPose,
        Transform3D rp,
        Transform3D leftLocalPose,
        Transform3D lparent,
        Vector3 rt,
        Vector3 lt,
        float rc,
        float lc,
        uint dt,
        bool mutateState)
    {
        if (rightEyeParameters.Algorithm is not (GazeAlgorithm.Averted or GazeAlgorithm.Region or GazeAlgorithm.ImmediateRegion))
        {
            global::Godot.Transform3D instantRightPose = Instant(
                rightEyeParameters,
                rightLocalPose,
                rp,
                rt,
                rc,
                dt,
                _right.Damped);
            global::Godot.Transform3D instantLeftPose = Instant(
                lp,
                leftLocalPose,
                lparent,
                lt,
                lc,
                dt,
                _left.Damped);
            var eyePoses = new EyePoses(instantRightPose,
                instantLeftPose);
            if (rightEyeParameters.Algorithm == GazeAlgorithm.Damped && mutateState)
            {
                (_right.Damped, _left.Damped) = eyePoses;
                _right.Cached = Bounded(
                    rightEyeParameters,
                    rightLocalPose,
                    rp,
                    rt,
                    rc);
                _left.Cached = Bounded(
                    lp,
                    leftLocalPose,
                    lparent,
                    lt,
                    lc);
            }

            return eyePoses;
        }
        bool region = RegionAtOrigin(
            rightEyeParameters,
            rightLocalPose.Origin,
            rp,
            rt,
            rc,
            true).Inside ||
            RegionAtOrigin(
                lp,
                leftLocalPose.Origin,
                lparent,
                lt,
                lc,
                true).Inside;
        if (rightEyeParameters.Algorithm == GazeAlgorithm.Averted)
        {
            if (!_eyesAway)
            {
                if (mutateState)
                {
                    // 0x5CD3D0 selects the nearer eye's projected region/side test.
                    bool leftNearer = lt.DistanceSquaredTo(lparent.Origin) < rt.DistanceSquaredTo(rp.Origin);
                    var check = leftNearer ? Region(
                        lp,
                        _left.Cached,
                        lparent,
                        lt,
                        lc,
                        true,
                        divideByDistance: true,
                        _eyeDistance)
                        : Region(
                            rightEyeParameters,
                            _right.Cached,
                            rp,
                            rt,
                            rc,
                            true,
                            divideByDistance: true,
                            _eyeDistance);
                    bool side = leftNearer ? _left.Side : _right.Side;
                    if (check.Inside && check.Sign == (side ? -1 : 1))
                    {
                        _eyesAway = true;
                        BeginEyeTransition(rightEyeParameters.EnterDuration, rightEyeParameters.EnterDelay);
                    }
                }

                return new EyePoses(_right.Cached, _left.Cached);
            }
            // 0x5CD700 constructs one shared pitch from the right target, then applies each side's yaw.
            var rightRelativeTarget = new Transform3D(Basis.Identity, rightLocalPose.Origin).AffineInverse() * (rp.AffineInverse() * rt);
            float pitchY = -rightRelativeTarget.Y;
            var pitchVector = new Vector3(0, pitchY, rightRelativeTarget.Z);
            float pitchLimit = rightRelativeTarget.Y >= 0 ? rightEyeParameters.PitchPositive : -rightEyeParameters.PitchNegative;
            var pitch = Axis(pitchVector, Vector3.Back, pitchLimit).Rotation;

            float rightYaw = _right.Side ? rightEyeParameters.YawNegative : rightEyeParameters.YawPositive;
            global::Godot.Basis rightAvertedBasis = new Basis(Vector3.Up, rightYaw) * pitch;
            global::Godot.Transform3D rightAvertedPose = new Transform3D(rightAvertedBasis, rightLocalPose.Origin);
            float leftYaw = _left.Side ? lp.YawNegative : lp.YawPositive;
            global::Godot.Basis leftAvertedBasis = new Basis(Vector3.Up, leftYaw) * pitch;
            global::Godot.Transform3D leftAvertedPose = new Transform3D(leftAvertedBasis, leftLocalPose.Origin);

            return new EyePoses(rightAvertedPose,
                leftAvertedPose);
        }
        bool active = _eyesRegion;
        if (mutateState && region != active)
        {
            _eyesRegion = region;
            uint regionTransitionMilliseconds = region ? rightEyeParameters.Algorithm == GazeAlgorithm.ImmediateRegion ? 0 : rightEyeParameters.EnterDuration : rightEyeParameters.ReturnDuration;
            uint regionTransitionDelayMilliseconds = region ? rightEyeParameters.EnterDelay : rightEyeParameters.ReturnDelay;
            BeginEyeTransition(regionTransitionMilliseconds,
                regionTransitionDelayMilliseconds);
        }
        if (!active)
        {
            var rightRest = new Transform3D(Basis.Identity, rightLocalPose.Origin);
            var leftRest = new Transform3D(Basis.Identity, leftLocalPose.Origin);

            return new EyePoses(rightRest, leftRest);
        }

        var algorithm = rightEyeParameters.Algorithm == GazeAlgorithm.ImmediateRegion ? GazeAlgorithm.Damped : GazeAlgorithm.Bounded;
        var rightParameters = rightEyeParameters with
        {
            Algorithm = algorithm
        };
        global::Godot.Transform3D trackedRightPose = Instant(
            rightParameters,
            rightLocalPose,
            rp,
            rt,
            rc,
            dt,
            _right.Damped,
            wrap: false);
        var leftParameters = lp with
        {
            Algorithm = algorithm
        };
        global::Godot.Transform3D trackedLeftPose = Instant(
            leftParameters,
            leftLocalPose,
            lparent,
            lt,
            lc,
            dt,
            _left.Damped,
            wrap: false);
        var tracked = new EyePoses(trackedRightPose,
            trackedLeftPose);
        if (algorithm == GazeAlgorithm.Damped && mutateState)
        {
            (_right.Damped, _left.Damped) = tracked;
            _right.Cached = Bounded(
                rightEyeParameters,
                rightLocalPose,
                rp,
                rt,
                rc,
                wrap: false);
            _left.Cached = Bounded(
                lp,
                leftLocalPose,
                lparent,
                lt,
                lc,
                wrap: false);
        }

        return tracked;
    }

    private void BeginEyeTransition(uint duration, uint delay)
    {
        _right.PreviousPose = _right.CurrentPose;
        _left.PreviousPose = _left.CurrentPose;
        _right.Damped = _right.CurrentPose;
        _left.Damped = _left.CurrentPose;
        _eyeClock.Reset(duration, delay);
        _eyeTransition = _eyeClock.Active;
    }

    private sealed class Controller
    {
        internal Transform3D CurrentPose, PreviousPose, Cached, Damped;
        internal bool Side;
        internal bool Transition
        {
            get
            {
                return _clock.Active;
            }
        }

        private bool _initialized;
        private bool _region;
        private bool _away;
        private readonly Clock _clock = new();

        internal void Initialize(Transform3D authoredLocalPose)
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            CurrentPose = PreviousPose = Cached = Damped = authoredLocalPose;
        }

        internal void Select(
            Parameters old,
            Parameters nextParameters,
            Transform3D authoredLocalPose,
            Transform3D parentPose,
            Vector3 modelTarget,
            float convergence)
        {
            PreviousPose = CurrentPose;
            Damped = CurrentPose;
            global::AAReborn.Characters.Rendering.Shared.CharacterConversationGaze.Clock transitionClock = _clock;
            uint slotTransitionMilliseconds = nextParameters.Algorithm == GazeAlgorithm.Damped ? 0 : old.Duration;
            transitionClock.Reset(slotTransitionMilliseconds, old.Delay);
            _away = false;
            if (nextParameters.Algorithm == GazeAlgorithm.Averted)
            {
                global::Godot.Vector3 aversionYawAxis = Vector3.Up;
                float previousAversionYaw = Side ? old.YawNegative : old.YawPositive;
                global::Godot.Basis aversionYawBasis = new Basis(aversionYawAxis, previousAversionYaw);
                var candidate = new Transform3D(aversionYawBasis, authoredLocalPose.Origin);
                if (Region(
                    old,
                    candidate,
                    parentPose,
                    modelTarget,
                    convergence,
                    false,
                    divideByDistance: true).Inside)
                {
                    Side = !Side;
                }
            }
            _region = RegionAtOrigin(
                old,
                authoredLocalPose.Origin,
                parentPose,
                modelTarget,
                convergence,
                true).Inside;
        }

        internal Transform3D Update(
            Parameters parameters,
            Transform3D authoredLocalPose,
            Transform3D parentPose,
            Vector3 modelTarget,
            float convergence,
            uint dt)
        {
            bool transition = _clock.Active;
            Parameters evaluationParameters = transition ? parameters with
            {
                Gain = 0
            } : parameters;
            global::Godot.Transform3D evaluationPose = authoredLocalPose;
            global::Godot.Transform3D evaluationParentPose = parentPose;
            global::Godot.Vector3 evaluationTarget = modelTarget;
            float evaluationConvergence = convergence;
            uint elapsedMilliseconds = dt;
            bool mutateLiveState = !transition;
            var updatedPose = Evaluate(
                evaluationParameters,
                evaluationPose,
                evaluationParentPose,
                evaluationTarget,
                evaluationConvergence,
                elapsedMilliseconds,
                mutateLiveState);
            if (transition)
            {
                Cached = updatedPose;
                var previousPose = PreviousPose;
                float transitionWeight = _clock.Advance(dt);
                updatedPose = previousPose.InterpolateWith(updatedPose, transitionWeight);
                // The single transition wrapper shares byte +0x38 with mode-5's state.
                if (parameters.Algorithm == GazeAlgorithm.Averted)
                {
                    _away = _clock.Active;
                }
                // 0x5CC389..5CC39B: the copy may cross a region during a fade.
                // Re-dispatch live state immediately, using the just blended working local.
                if (parameters.Algorithm is GazeAlgorithm.Region or GazeAlgorithm.ImmediateRegion && RegionAtOrigin(
                    parameters,
                    updatedPose.Origin,
                    parentPose,
                    modelTarget,
                    convergence,
                    true).Inside != _region)
                {
                    CurrentPose = updatedPose;
                    updatedPose = Evaluate(
                        parameters,
                        updatedPose,
                        parentPose,
                        modelTarget,
                        convergence,
                        dt,
                        mutate: true);
                }
            }
            CurrentPose = updatedPose;

            return updatedPose;
        }

        private Transform3D Evaluate(
            Parameters parameters,
            Transform3D authoredLocalPose,
            Transform3D parentPose,
            Vector3 modelTarget,
            float convergence,
            uint dt,
            bool mutate)
        {
            if (parameters.Algorithm is not (GazeAlgorithm.Averted or GazeAlgorithm.Region or GazeAlgorithm.ImmediateRegion))
            {
                var instantPose = Instant(
                    parameters,
                    authoredLocalPose,
                    parentPose,
                    modelTarget,
                    convergence,
                    dt,
                    Damped);
                if (parameters.Algorithm == GazeAlgorithm.Damped && mutate)
                {
                    Damped = instantPose;
                    Cached = Bounded(
                        parameters,
                        authoredLocalPose,
                        parentPose,
                        modelTarget,
                        convergence);
                }

                return instantPose;
            }
            Parameters regionParameters = parameters;
            global::Godot.Transform3D regionSourcePose = parameters.Algorithm == GazeAlgorithm.Averted ? Cached : new Transform3D(Basis.Identity, authoredLocalPose.Origin);
            global::Godot.Transform3D regionParentPose = parentPose;
            global::Godot.Vector3 regionTarget = modelTarget;
            float regionConvergence = convergence;
            bool useUnboundedYaw = parameters.Algorithm != GazeAlgorithm.Averted;
            bool scaleToleranceByDistance = parameters.Algorithm == GazeAlgorithm.Averted;
            var region = Region(
                regionParameters,
                regionSourcePose,
                regionParentPose,
                regionTarget,
                regionConvergence,
                useUnboundedYaw,
                divideByDistance: scaleToleranceByDistance);
            if (parameters.Algorithm == GazeAlgorithm.Averted)
            {
                if (!_away)
                {
                    if (region.Inside && mutate)
                    {
                        _away = true;
                        PreviousPose = Damped = CurrentPose;
                        _clock.Reset(parameters.EnterDuration, parameters.EnterDelay);
                    }

                    return Cached;
                }

                // 0x5CC5D0 delegates to projected rotation, with no explicit vector.
                return Projected(
                    parameters,
                    authoredLocalPose,
                    parentPose,
                    modelTarget);
            }
            bool active = _region;
            if (region.Inside != active && mutate)
            {
                _region = region.Inside;
                PreviousPose = Damped = CurrentPose;
                global::AAReborn.Characters.Rendering.Shared.CharacterConversationGaze.Clock regionTransitionClock = _clock;
                uint regionTransitionMilliseconds = region.Inside ? parameters.Algorithm == GazeAlgorithm.ImmediateRegion ? 0 : parameters.EnterDuration : parameters.ReturnDuration;
                uint regionTransitionDelayMilliseconds = region.Inside ? parameters.EnterDelay : parameters.ReturnDelay;
                regionTransitionClock.Reset(regionTransitionMilliseconds,
                    regionTransitionDelayMilliseconds);
            }
            if (!active)
            {
                return authoredLocalPose;
            }

            var trackedParameters = parameters with
            {
                Algorithm = parameters.Algorithm == GazeAlgorithm.ImmediateRegion ? GazeAlgorithm.Damped : GazeAlgorithm.Bounded
            };
            var tracked = Instant(
                trackedParameters,
                authoredLocalPose,
                parentPose,
                modelTarget,
                convergence,
                dt,
                Damped,
                wrap: false);
            if (parameters.Algorithm == GazeAlgorithm.ImmediateRegion && mutate)
            {
                Damped = tracked;
                Cached = Bounded(
                    parameters,
                    authoredLocalPose,
                    parentPose,
                    modelTarget,
                    convergence,
                    wrap: false);
            }

            return tracked;
        }
    }

    private static Transform3D Instant(
        Parameters parameters,
        Transform3D authoredLocalPose,
        Transform3D parentPose,
        Vector3 modelTarget,
        float convergence,
        uint dt,
        Transform3D previousDampedPose,
        bool wrap = true)
    {
        switch (parameters.Algorithm)
        {
            case GazeAlgorithm.Unchanged:
                return authoredLocalPose;
            case GazeAlgorithm.Rest:
                return new Transform3D(Basis.Identity, authoredLocalPose.Origin);
            case GazeAlgorithm.Bounded:
                return Bounded(
                    parameters,
                    authoredLocalPose,
                    parentPose,
                    modelTarget,
                    convergence,
                    wrap);
            case GazeAlgorithm.Damped:
                return Damped(
                    parameters,
                    authoredLocalPose,
                    parentPose,
                    modelTarget,
                    convergence,
                    dt,
                    previousDampedPose,
                    wrap);
            case GazeAlgorithm.Projected:
                return Projected(
                    parameters,
                    authoredLocalPose,
                    parentPose,
                    modelTarget);
            case GazeAlgorithm.Averted:
            case GazeAlgorithm.Region:
            case GazeAlgorithm.ImmediateRegion:
            default:
                throw new InvalidOperationException("Stateful gaze algorithm requires its controller.");
        }
    }

    private static Transform3D Damped(
        Parameters parameters,
        Transform3D authoredLocalPose,
        Transform3D parentPose,
        Vector3 modelTarget,
        float convergence,
        uint dt,
        Transform3D previousDampedPose,
        bool wrap)
    {
        var bounded = Bounded(
            parameters,
            authoredLocalPose,
            parentPose,
            modelTarget,
            convergence,
            wrap);
        float gain = dt * parameters.Gain * DampedGainScale;
        float dampingWeight = Math.Min(1, gain);

        return previousDampedPose.InterpolateWith(bounded, dampingWeight);
    }

    // Native +Z forward; transposition reverses P*Y into Godot Y*P.
    internal static Transform3D Bounded(
        Parameters parameters,
        Transform3D authoredLocalPose,
        Transform3D parentPose,
        Vector3 modelTarget,
        float convergence = 0,
        bool wrap = true)
    {
        var world = parentPose * new Transform3D(Basis.Identity, authoredLocalPose.Origin);
        var originRelativeTarget = world.AffineInverse() * modelTarget;
        float distance = originRelativeTarget.Length();
        if (distance != 0)
        {
            originRelativeTarget.X += convergence / Math.Max(distance, 1);
        }

        float scale = BoundedScaleHalf + BoundedScaleHalf * Mathf.Clamp(distance, 0, BoundedMaximumDistance) * BoundedDistanceReciprocal;
        var yawVector = new Vector3(originRelativeTarget.X, 0, originRelativeTarget.Z);
        var yaw = Axis(yawVector, Vector3.Back, NoAngleCap);
        float bound = yaw.Axis.Y > 0 ? parameters.YawPositive * scale : -parameters.YawNegative * scale;
        float angle = ClampYaw(
            yaw.Angle,
            bound,
            wrap,
            strictPositive: false);
        Basis pitch = Basis.Identity;
        if (parameters.PitchNegative != 0 || parameters.PitchPositive != 0)
        {
            var yawAdjustedTarget = (world * new Transform3D(yaw.Rotation, Vector3.Zero)).AffineInverse() * modelTarget;
            var pitchVector = new Vector3(0, yawAdjustedTarget.Y, yawAdjustedTarget.Z);
            float pitchLimit = yawAdjustedTarget.Y < 0 ? parameters.PitchPositive : -parameters.PitchNegative;
            pitch = Axis(pitchVector, Vector3.Back, pitchLimit).Rotation;
        }
        Basis yawBasis;
        if (yaw.Axis.LengthSquared() > MinimumAxisSquared)
        {
            yawBasis = new Basis(yaw.Axis, angle);
        }
        else
        {
            var sourceScale = Lengths(authoredLocalPose.Basis);
            yawBasis = Basis.FromScale(sourceScale);
        }

        global::Godot.Basis gazeBasis = yawBasis * pitch;

        return new Transform3D(gazeBasis, authoredLocalPose.Origin);
    }

    internal static Transform3D Projected(
        Parameters parameters,
        Transform3D authoredLocalPose,
        Transform3D parentPose,
        Vector3 modelTarget)
    {
        var world = parentPose * new Transform3D(Basis.Identity, authoredLocalPose.Origin);
        var originRelativeTarget = world.AffineInverse() * modelTarget;
        float mirroredTargetX = -originRelativeTarget.X;
        global::Godot.Vector3 mirroredYawVector = new Vector3(mirroredTargetX, 0, originRelativeTarget.Z);
        var yaw = Axis(mirroredYawVector, Vector3.Back, NoAngleCap);
        float bound = originRelativeTarget.X < 0 ? parameters.YawPositive : -parameters.YawNegative;
        float angle = ClampYaw(
            yaw.Angle,
            bound,
            true,
            strictPositive: true);
        Basis pitch = Basis.Identity;
        if (parameters.PitchNegative != 0 || parameters.PitchPositive != 0)
        {
            var yawVector = new Vector3(originRelativeTarget.X, 0, originRelativeTarget.Z);
            var unflipped = Axis(yawVector, Vector3.Back, NoAngleCap);
            var yawAdjustedTarget = (world * new Transform3D(unflipped.Rotation, Vector3.Zero)).AffineInverse() * modelTarget;
            float pitchY = -yawAdjustedTarget.Y;
            var pitchVector = new Vector3(0, pitchY, yawAdjustedTarget.Z);
            float pitchLimit = yawAdjustedTarget.Y >= 0 ? parameters.PitchPositive : -parameters.PitchNegative;
            pitch = Axis(pitchVector, Vector3.Back, pitchLimit).Rotation;
        }
        Basis yawBasis;
        if (yaw.Axis.LengthSquared() > MinimumAxisSquared)
        {
            yawBasis = new Basis(yaw.Axis, angle);
        }
        else
        {
            var sourceScale = Lengths(authoredLocalPose.Basis);
            yawBasis = Basis.FromScale(sourceScale);
        }

        global::Godot.Basis gazeBasis = yawBasis * pitch;

        return new Transform3D(gazeBasis, authoredLocalPose.Origin);
    }

    private static float ClampYaw(
        float angle,
        float bound,
        bool wrap,
        bool strictPositive)
    {
        if ((strictPositive ? bound > 0 : bound >= 0) && angle >= bound)
        {
            return wrap && angle > Mathf.Pi - bound ? Mathf.Pi - angle : bound;
        }

        return angle;
    }

    private static RegionResult Region(
        Parameters parameters,
        Transform3D sourcePose,
        Transform3D parentPose,
        Vector3 modelTarget,
        float convergence,
        bool unboundedYaw,
        bool divideByDistance = false,
        float? measuredDistance = null)
    {
        // 0x5CEFB0..5CF023: the byte indexes {positiveYaw,-1} and {negativeYaw,-1}.
        // It is a bound selector, NOT the rear-wrap option. Region tests select index 1
        // for an uncapped yaw target; index 0 negates the stored negative input.
        var regionParameters = unboundedYaw ? parameters with
        {
            YawPositive = UnboundedYaw,
            YawNegative = 1
        }
            : parameters with
            {
                YawNegative = -parameters.YawNegative
            };
        var bounded = Bounded(
            regionParameters,
            sourcePose,
            parentPose,
            modelTarget,
            convergence,
            wrap: false);
        var boundedForwardXZ = new Vector3(bounded.Basis.Z.X, 0, bounded.Basis.Z.Z);
        var sourceForwardXZ = new Vector3(sourcePose.Basis.Z.X, 0, sourcePose.Basis.Z.Z);
        float angle = AngleBetween(boundedForwardXZ, sourceForwardXZ);
        float distance = measuredDistance ?? (parentPose * sourcePose).Origin.DistanceTo(modelTarget);
        float tolerance = divideByDistance && distance != 0 ? parameters.Tolerance / distance : parameters.Tolerance;

        bool inside = angle <= tolerance;
        float xzCrossDeterminant = boundedForwardXZ.X * sourceForwardXZ.Z - boundedForwardXZ.Z * sourceForwardXZ.X;
        int sign = Math.Sign(xzCrossDeterminant);

        return new RegionResult(inside, sign);
    }

    private static RegionResult RegionAtOrigin(
        Parameters parameters,
        Vector3 origin,
        Transform3D parentPose,
        Vector3 modelTarget,
        float convergence,
        bool unboundedYaw)
    {
        var originPose = new Transform3D(Basis.Identity, origin);

        return Region(
            parameters,
            originPose,
            parentPose,
            modelTarget,
            convergence,
            unboundedYaw);
    }

    internal static Transform3D CorrectOpenness(Transform3D matrix, Parameters parameters, float openness)
    {
        var forward = matrix.Basis.Z;
        float forwardLength = forward.Length();
        float yaw = 0;
        float pitch = 0;
        if (forwardLength != 0)
        {
            float normalizedX = forward.X / forwardLength;
            float normalizedZ = forward.Z / forwardLength;
            yaw = MathF.Atan2(normalizedX, normalizedZ);
            float normalizedY = forward.Y / forwardLength;
            float boundedY = Mathf.Clamp(normalizedY, -1, 1);
            pitch = -MathF.Asin(boundedY);
        }
        float normalizedOpenness = openness * (1f / MaximumOpenness);
        float negativePitchLimit = parameters.PitchNegative;
        float positivePitchLimit = parameters.PitchPositive;
        float opennessAdjustedPitchLimit = parameters.PitchPositive - (parameters.PitchPositive - parameters.PitchNegative) * normalizedOpenness * normalizedOpenness;
        float upperClampedOpennessPitchLimit = Math.Min(positivePitchLimit,
            opennessAdjustedPitchLimit);
        float lower = Math.Max(negativePitchLimit, upperClampedOpennessPitchLimit);
        float upper = Math.Max(parameters.PitchNegative, parameters.PitchPositive);
        float lowerPitchLimit = lower;
        float upperClampedPitch = Math.Min(upper, pitch);
        pitch = Math.Max(lowerPitchLimit, upperClampedPitch);
        var rotation = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch);
        var scale = Lengths(matrix.Basis);
        matrix.Basis = rotation * Basis.FromScale(scale);

        return matrix;
    }

    private static AxisResult Axis(Vector3 targetDirection, Vector3 referenceDirection, float cap)
    {
        float angle = AngleBetween(targetDirection, referenceDirection);
        if (cap > 0 && angle > cap)
        {
            angle = cap;
        }

        var axis = referenceDirection.Cross(targetDirection).Normalized();

        var rotation = axis == Vector3.Zero ? Basis.Identity : new Basis(axis, angle);

        return new AxisResult(rotation, axis, angle);
    }

    private static float AngleBetween(Vector3 a, Vector3 b)
    {
        float product = a.Length() * b.Length();
        if (product == 0)
        {
            return 0;
        }
        float normalizedDot = a.Dot(b) / product;
        float boundedDot = Mathf.Clamp(normalizedDot, -1, 1);

        return MathF.Acos(boundedDot);
    }

    private static Vector3 Lengths(Basis basis)
    {
        float xAxisLength = basis.X.Length();
        float yAxisLength = basis.Y.Length();
        float zAxisLength = basis.Z.Length();

        return new(xAxisLength, yAxisLength, zAxisLength);
    }

    private static Basis UnitBasis(Basis basis)
    {
        global::Godot.Vector3 unitXAxis = basis.X.Normalized();
        global::Godot.Vector3 unitYAxis = basis.Y.Normalized();
        global::Godot.Vector3 unitZAxis = basis.Z.Normalized();

        return new(unitXAxis, unitYAxis, unitZAxis);
    }

    // 0x50DA30: transpose native S*rest into Godot rest*S, preserving rest translation.
    internal static Transform3D EyeExpressionScale(Transform3D rest, int selector)
    {
        float eyeScaleFactor = selector == 0 ? 1 : NarrowEyeScale;
        var scale = new Vector3(eyeScaleFactor, 1, eyeScaleFactor);
        var basis = Basis.FromScale(scale);
        var extra = new Transform3D(basis, Vector3.Zero);

        return rest * extra;
    }

    internal static uint Milliseconds(double delta)
    {
        if (!double.IsFinite(delta) || delta <= 0)
        {
            return 0;
        }
        double elapsed = delta * MillisecondsPerSecond;

        return (uint)Math.Min(elapsed, uint.MaxValue);
    }

    // Godot exposes seconds while the native owner supplies wall-clock integer milliseconds.
    // Carry the sub-millisecond remainder so 60 fixed ticks represent 1000ms, not 960ms.
    internal sealed class MillisecondDelta
    {
        private double _fraction;

        internal uint Advance(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds <= 0)
            {
                return 0;
            }

            double elapsed = seconds * MillisecondsPerSecond + _fraction;
            uint milliseconds = (uint)Math.Min(elapsed, uint.MaxValue);
            _fraction = elapsed >= uint.MaxValue ? 0 : elapsed - milliseconds;

            return milliseconds;
        }
    }

    // 0x5CF1E0: unsigned clocks, delay overshoot discarded, ratio sampled before increment.
    internal sealed class Clock
    {
        internal uint Duration, Delay, Elapsed, DelayElapsed;
        internal bool Active;

        internal void Reset(uint duration, uint delay)
        {
            Duration = duration;
            Delay = delay;
            Elapsed = DelayElapsed = 0;
            Active = duration != 0 || delay != 0;
        }

        internal float Advance(uint dt)
        {
            if (DelayElapsed < Delay)
            {
                DelayElapsed = unchecked(DelayElapsed + dt);
                Active = true;

                return 0;
            }
            float ratio = Duration == 0 ? 1 : Elapsed / (float)Duration;
            Elapsed = unchecked(Elapsed + dt);
            Active = ratio < 1;

            return Active ? (2 - ratio) * ratio : 1;
        }
    }
}

// 0x50C0E0/0x50C330. Apply as a mode-2 extra matrix: local = authored * extra.
internal sealed class EyeHighlightShimmer
{
    private const uint InitialClock = 25;
    private const uint Duration = 50;
    private const float ProgressRate = 0.019999999552965164f;
    private uint _clock = InitialClock;
    private bool _phase;
    private readonly CharacterConversationGaze.MillisecondDelta _milliseconds = new();

    internal void Restart()
    {
        _clock = InitialClock;
    }

    internal float Update(double delta)
    {
        uint elapsed = unchecked(_clock + _milliseconds.Advance(delta));
        _clock = Math.Min(Duration, elapsed);
        float phaseProgress = _clock * ProgressRate;
        const float amplitude = 0.008999999612569809f;
        float phaseStartOffset = _phase ? amplitude : -amplitude, phaseEndOffset = -phaseStartOffset;
        float localXOffset = phaseStartOffset + (phaseEndOffset - phaseStartOffset) * (3 - 2 * phaseProgress) * phaseProgress * phaseProgress;
        if (_clock == Duration)
        {
            _clock = 0;
            _phase = !_phase;
        }

        return localXOffset;
    }
}
