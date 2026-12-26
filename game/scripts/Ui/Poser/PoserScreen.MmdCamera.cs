using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly RayCast3D _cameraFloorProbe = new()
    {
        Enabled = false,
        ExcludeParent = false,
        CollisionMask = PoserObjectPhysics.ObjectLayer,
        HitBackFaces = false
    };

    private readonly RayCast3D _cameraSightline = new()
    {
        Enabled = false,
        ExcludeParent = false,
        CollisionMask = PoserObjectPhysics.ObjectLayer
    };

    private NativeSequence.Performer[] _cameraActors = [];
    private ulong _cameraFloorProbeId;
    private ulong _cameraSightlineId;

    private Vector3[] _cameraSightlinePoints = [];

    private NativeSequence.CameraState _clearance = new()
    {
        Frame = double.NaN,
        Fraction = 1
    };

    private ulong _performanceCameraId;

    private PoserCharacter? SoloCameraActor => _sceneCharacters.Count == 1 ? _sceneCharacters[0].Visual as PoserCharacter : null;

    private Transform3D MotionCameraPlacement() => _performance?.CharacterRelativeCamera == true && SoloCameraActor is { } actor ? actor.GlobalTransform : Transform3D.Identity;

    private unsafe void EvaluateMotionCamera()
    {
        if (CameraTrack is not { } track || _performance is not { } performance)
            return;

        float frame = PoserPlayback.SourceFrame(performance.CameraTiming, _frame);

        if (frame < 0)
        {
            RestoreCamera(_performanceCamera, _editor, false);
            _clearance.Frame = double.NaN;

            return;
        }

        var shot = new VmdMotion.CameraPlacement
        {
            Placement = MotionCameraPlacement(),
            Scale = performance.CameraScale
        };

        int count = CollectCameraActors(ref shot);

        if (count == 1)
            shot.Offset = _cameraActors[0].Offset;
        else
            shot.ActorCount = count;

        fixed (NativeSequence.Performer* actors = _cameraActors)
        {
            shot.Actors = actors;
            Vector3? groupFocus = MmdCameraMotion.Apply(_performanceCameraId, track, frame, ref shot);

            if (performance.AvoidObstructions)
            {
                var view = new NativeSequence.Sightlines
                {
                    Camera = _performanceCameraId,
                    Actors = actors,
                    ActorCount = count
                };

                AvoidCameraObstructions(track, groupFocus, frame, ref view);
            }
        }
    }

    private unsafe int CollectCameraActors(ref VmdMotion.CameraPlacement shot)
    {
        if (_cameraActors.Length < _playback.Performers.Count)
            _cameraActors = new NativeSequence.Performer[_playback.Performers.Count];

        var count = 0;

        foreach (Performer performer in _playback.Performers.Values)
        {
            if (performer.Entry.Visual is not PoserCharacter actor || !performer.Eligible)
                continue;

            if (performer.CameraBinding.Rig != actor.Rig.Handle)
                performer.BindCamera(actor.Rig);

            ref NativeSequence.Performer subject = ref _cameraActors[count++];
            subject = performer.CameraBinding;
            subject.Offset = performer.FocusOffset.GetValueOrDefault();
            subject.Reference = performer.FocusReferencePosition.GetValueOrDefault();
            subject.FocusGroup = performer.FocusOffset.HasValue ? VmdMotion.FocusGroup.Manual : VmdMotion.FocusGroup.Automatic;
            subject.HasReference = performer.FocusReferencePosition.HasValue ? 1 : 0;
            subject.Clearance = performer.Actor is null ? 0 : 1;

            if (subject.FocusGroup == VmdMotion.FocusGroup.Manual && (subject.Bones[0] >= 0 || subject.Bones[1] >= 0))
                shot.Group = VmdMotion.FocusGroup.Manual;
        }

        return count;
    }

    private void RefreshCharacterRelativeCamera()
    {
        if (!_watchCamera || _performance?.CharacterRelativeCamera != true)
            return;

        _clearance.Frame = double.NaN;
        EvaluateMotionCamera();
    }

    private unsafe void AvoidCameraObstructions(VmdMotion.CameraTrack track, Vector3? selectedFocus, float frame, ref NativeSequence.Sightlines view)
    {
        if (!_propsActive)
            PreparePropColliders(true);

        int capacity = view.ActorCount * NativeSequence.Performer.SightlineCount;

        if (_cameraSightlinePoints.Length < capacity)
            _cameraSightlinePoints = new Vector3[capacity];

        fixed (Vector3* points = _cameraSightlinePoints)
        {
            view.Points = points;

            var request = new NativeSequence.CameraRequest
            {
                Sight = _cameraSightlineId,
                Floor = _cameraFloorProbeId,
                Frame = _frame,
                Focus = selectedFocus.GetValueOrDefault(),
                Selected = selectedFocus.HasValue ? 1 : 0,
                Cut = _clearance.Fraction < 1 && track.CrossesCut(_clearance.Source, frame) ? 1 : 0,
                Source = frame,
                Scale = _performance!.CameraScale
            };

            NativeSequence.Runtime->ClearCamera(ref _clearance, request, ref view);
        }
    }
}