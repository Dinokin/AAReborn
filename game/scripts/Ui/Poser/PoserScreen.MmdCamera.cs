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

    private Vector3[] _cameraSightlinePoints = [];

    private NativeSequence.CameraState _clearance = new()
    {
        Frame = double.NaN,
        Fraction = 1
    };

    private PoserCharacter? SoloCameraActor => _sceneCharacters.Count == 1 ? _sceneCharacters[0].Visual as PoserCharacter : null;

    private static int[] BindCameraSightlines(CharacterSkeleton rig)
    {
        var joints = new int[CameraSightlineBones.Length];

        for (var index = 0; index < joints.Length; index++)
            joints[index] = rig.FindBone(CameraSightlineBones[index]);

        return joints;
    }

    private Transform3D MotionCameraPlacement() => _performance?.CharacterRelativeCamera == true && SoloCameraActor is { } actor ? actor.GlobalTransform : Transform3D.Identity;

    private void EvaluateMotionCamera()
    {
        if (CameraTrack is not { } track || _performance is not { } performance)
            return;

        Camera3D camera = _performanceCamera;
        float frame = SourceFrame(performance.CameraTiming);

        if (frame < 0)
        {
            NativeSequence.RestoreCamera(camera, _editor, false);
            _clearance.Frame = double.NaN;

            return;
        }

        var shot = new VmdMotion.CameraPlacement
        {
            Placement = MotionCameraPlacement(),
            Scale = performance.CameraScale
        };

        if (FindSoloFocusPerformer() is { } solo)
        {
            shot.Offset = solo.FocusOffset.GetValueOrDefault();
        }
        else
        {
            ResolveGroupFocus(ref shot, false);

            if (shot.Count == 0)
                ResolveGroupFocus(ref shot, true);
        }

        Vector3? groupFocus = MmdCameraMotion.Apply(camera, track.Sample(frame), ref shot);

        if (performance.AvoidObstructions)
            AvoidCameraObstructions(camera, track, groupFocus, frame);
    }

    private void RefreshCharacterRelativeCamera()
    {
        if (!_watchCamera || _performance?.CharacterRelativeCamera != true)
            return;

        _clearance.Frame = double.NaN;
        EvaluateMotionCamera();
    }

    private unsafe void AvoidCameraObstructions(Camera3D camera, VmdMotion.CameraTrack track, Vector3? selectedFocus, float frame)
    {
        if (!_propsActive)
            PreparePropColliders(true);

        int capacity = _performers.Count * CameraSightlineBones.Length;

        if (_cameraSightlinePoints.Length < capacity)
            _cameraSightlinePoints = new Vector3[capacity];

        fixed (Vector3* points = _cameraSightlinePoints)
        {
            var view = new NativeSequence.Sightlines
            {
                Camera = camera.GetInstanceId(),
                Points = points
            };

            foreach (Performer performer in _performers.Values)
            {
                if (!performer.Eligible || performer.Actor?.MotionRig is not { } motion)
                    continue;

                CharacterSkeleton rig = motion.Body;

                fixed (int* bones = performer.SightlineBones)
                {
                    NativeSequence.Runtime->Collect(ref view, new NativeSequence.Performer(rig.Handle, rig.GlobalTransform, (nint)bones, performer.SightlineBones.Length));
                }
            }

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

            NativeSequence.Runtime->ClearCamera(ref _clearance, request, view);
        }
    }
}