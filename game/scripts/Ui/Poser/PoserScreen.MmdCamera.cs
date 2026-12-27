using AAReborn.Rendering.Poser;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Playback;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private PoserMotionCamera _motionCamera = null!;

    private PoserCharacter? SoloCameraActor => _scene.Characters.Count == 1 ? _scene.Characters[0].Visual as PoserCharacter : null;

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
}