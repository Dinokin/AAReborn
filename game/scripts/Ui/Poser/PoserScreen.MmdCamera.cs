using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private static readonly string[] CameraSightlineBones = ["a01_J_Neck_03", "a01_J_Spin_020", "a01_J_ArmL_01", "a01_J_ArmR_01", "a01_J_Hip_010", "a01_J_LegL_01", "a01_J_LegR_01"];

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

    private Vector3[] _cameraSightlinePoints = [];

    private NativeSequence.CameraState _clearance = new()
    {
        Frame = double.NaN,
        Fraction = 1
    };

    private PoserCharacter? SoloCameraActor => _sceneCharacters.Count == 1 ? _sceneCharacters[0].Visual as PoserCharacter : null;

    private static unsafe NativeSequence.Performer BindCameraSightlines(SceneEntry entry, CharacterSkeleton rig)
    {
        var binding = new NativeSequence.Performer
        {
            Rig = rig.Handle,
            Node = rig.GetInstanceId(),
            Pivot = entry.PivotId
        };

        for (var index = 0; index < NativeSequence.Performer.SightlineCount; index++)
            binding.Bones[index] = rig.FindBone(CameraSightlineBones[index]);

        return binding;
    }

    private Transform3D MotionCameraPlacement() => _performance?.CharacterRelativeCamera == true && SoloCameraActor is { } actor ? actor.GlobalTransform : Transform3D.Identity;

    private unsafe void EvaluateMotionCamera()
    {
        if (CameraTrack is not { } track || _performance is not { } performance)
            return;

        _performanceLens = null;
        Camera3D camera = _performanceCamera;
        float frame = SourceFrame(performance.CameraTiming);

        if (frame < 0)
        {
            RestoreCamera(camera, _editor, false);
            _clearance.Frame = double.NaN;

            return;
        }

        var shot = new VmdMotion.CameraPlacement
        {
            Placement = MotionCameraPlacement(),
            Scale = performance.CameraScale
        };

        Performer? solo = FindSoloFocusPerformer();

        if (solo is not null)
            shot.Offset = solo.FocusOffset.GetValueOrDefault();

        int count = solo is null || performance.AvoidObstructions ? CollectCameraActors() : 0;

        fixed (NativeSequence.Performer* actors = _cameraActors)
        {
            shot.Actors = actors;
            shot.ActorCount = solo is null ? count : 0;
            Vector3? groupFocus = MmdCameraMotion.Apply(camera, track, frame, ref shot);

            if (performance.AvoidObstructions)
            {
                var view = new NativeSequence.Sightlines
                {
                    Camera = camera.GetInstanceId(),
                    Actors = actors,
                    ActorCount = count
                };

                AvoidCameraObstructions(track, groupFocus, frame, ref view);
            }
        }
    }

    private int CollectCameraActors()
    {
        if (_cameraActors.Length < _performers.Count)
            _cameraActors = new NativeSequence.Performer[_performers.Count];

        var count = 0;

        foreach (Performer performer in _performers.Values)
        {
            if (!performer.Eligible || performer.Entry.Visual is not PoserCharacter actor || performer.CameraBinding.Rig == 0)
                continue;

            if (performer.CameraBinding.Rig != actor.Rig.Handle)
                performer.CameraBinding = BindCameraSightlines(performer.Entry, actor.Rig);

            ref NativeSequence.Performer subject = ref _cameraActors[count++];
            subject = performer.CameraBinding;
            subject.Offset = performer.FocusOffset.GetValueOrDefault();
            subject.Reference = performer.FocusReferencePosition.GetValueOrDefault();
            subject.FocusGroup = performer.FocusOffset.HasValue ? VmdMotion.FocusGroup.Manual : VmdMotion.FocusGroup.Automatic;
            subject.HasReference = performer.FocusReferencePosition.HasValue ? 1 : 0;
            subject.Clearance = performer.Actor?.MotionRig is null ? 0 : 1;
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
                Sight = _cameraSightline.GetInstanceId(),
                Floor = _cameraFloorProbe.GetInstanceId(),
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