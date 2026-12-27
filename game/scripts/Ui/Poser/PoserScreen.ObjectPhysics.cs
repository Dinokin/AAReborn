using AAReborn.Rendering.Poser.Objects;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private bool _draggingPropBranch;

    private void RefreshPartCollision(SceneEntry entry, PoserObjectParts.Change change)
    {
        if (change == PoserObjectParts.Change.Transform && _gestureStep >= 0)
        {
            if (_scene.PendingPartCollision == entry)
                return;

            if (_scene.PendingPartCollision is null)
                CallDeferred(MethodName.RefreshPendingPart);
            else
                RefreshPendingPart();

            _scene.PendingPartCollision = entry;

            return;
        }

        _scene.ApplyPartCollision(entry, change);
    }

    private void RefreshPendingPart()
    {
        if (_scene.PendingPartCollision is not { } entry)
            return;

        _scene.ApplyPartCollision(entry, PoserObjectParts.Change.Transform);
        _motionCamera.Clearance.Frame = double.NaN;
        RefreshPerformanceCamera();
    }
}