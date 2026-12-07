using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    private readonly PhotoLimbIk _limbIk = new();

    internal void ResetPhotoIk()
    {
        PhotoLimbIk.Reset(PhotoSkeleton, PhotoJoints, PhotoBone, PhotoMirrorBone);
        _editorAnimation?.RefreshPose();
        PhotoRotationChanged?.Invoke();
    }

    private void BeginPhotoIkDrag()
    {
        _limbIk.Begin(PhotoSkeleton, PhotoJoints, PhotoBone, PhotoMirrorBone);
    }

    private void MovePhotoIk(Vector3 worldDelta)
    {
        _limbIk.Move(worldDelta, PhotoJoints);
        _editorAnimation?.RefreshPose();
        PhotoRotationChanged?.Invoke();
    }
}
