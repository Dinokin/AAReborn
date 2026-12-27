using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.Mmd;
using AAReborn.Rendering.Poser;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Playback;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly Camera3D _performanceCamera = new()
    {
        Name = "PerformanceCamera",
        Far = PoserItem.CameraFarDistance,
        CullMask = CameraCullMask
    };

    private PoserMotionCamera _motionCamera = null!;
    private bool _watchCamera;

    private PoserCharacter? SoloCameraActor => _scene.Characters.Count == 1 ? _scene.Characters[0].Visual as PoserCharacter : null;

    private VmdMotion.CameraTrack? CameraTrack => _playback.Sources.Camera;

    private Transform3D MotionCameraPlacement() => _performance?.CharacterRelativeCamera == true && SoloCameraActor is { } actor ? actor.GlobalTransform : Transform3D.Identity;

    private void EvaluateMotionCamera()
    {
        if (CameraTrack is null || _performance is not { } performance)
            return;

        float frame = PoserPlayback.SourceFrame(performance.CameraTiming, _frame);

        if (frame < 0)
        {
            PoserCamera.RestoreCamera(_performanceCamera, _editor, false);
            _motionCamera.Clearance.Frame = double.NaN;

            return;
        }

        if (performance.AvoidObstructions && !_scene.PropsActive)
            _scene.PreparePropColliders(true);

        _motionCamera.Apply(performance, MotionCameraPlacement(), _frame, frame);
    }

    private void RefreshCharacterRelativeCamera()
    {
        if (!_watchCamera || _performance?.CharacterRelativeCamera != true)
            return;

        _motionCamera.Clearance.Frame = double.NaN;
        EvaluateMotionCamera();
    }

    private float InitialCameraScale()
    {
        foreach (Performer performer in _playback.Performers.Values)
        {
            if (performer.Eligible && performer.Entry.Visual is PoserCharacter actor)
                return MmdBodyMotion.TranslationScale(actor.Rig);
        }

        foreach (SceneEntry entry in _scene.Characters)
        {
            if (entry.Visual is PoserCharacter actor && entry.Pivot.IsVisibleInTree())
                return MmdBodyMotion.TranslationScale(actor.Rig);
        }

        return 1;
    }

    private void RefreshPerformanceCamera()
    {
        if (_watchCamera && CameraTrack is not null)
            EvaluateMotionCamera();

        PresentCameraFocusPoints();
    }

    private void WatchPerformance(bool authored, bool restore = false)
    {
        _watchCamera = authored && CameraTrack is not null;

        if (_watchCamera)
        {
            EndInteraction();

            if (!restore)
                _motionCamera.Clearance.Frame = double.NaN;

            RefreshPerformanceCamera();
            _performanceCamera.MakeCurrent();
        }
        else
        {
            _editor.MakeCurrent();
        }

        _cameraView.SetPressedNoSignal(_watchCamera);
        PresentCameraFocusPoints(true);
    }
}