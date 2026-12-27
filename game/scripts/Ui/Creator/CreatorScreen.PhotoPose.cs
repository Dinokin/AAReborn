using AAReborn.Formats.AA2U;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Storage;
using AAReborn.Ui.Editors;
using Godot;
using static AAReborn.Ui.Editors.EditorDialogs;
using static AAReborn.Ui.Editors.EditorTheme;
using static AAReborn.Ui.Editors.EditorToolbar;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private PhotoFaceSettings CurrentPhotoFace => new(_shotFace, _shotEyes, _shotRightEye, _shotMouth, _shotTongue);

    private void ApplyShotFace()
    {
        _preview.PhotoFace(_shotFace with
        {
            PhotoRightEye = _shotRightEye
        }, _shotEyes, _shotMouth, _shotTongue);

        PhotoChanged();
    }

    private void BuildPhotoFace(VBoxContainer page)
    {
        PhotoCharacterControls.BuildFace(page, CurrentPhotoFace, UpdateFace, new PhotoFaceBindings(BindPhotoGesture));

        void UpdateFace(PhotoFaceSettings settings)
        {
            _shotFace = settings.Expression;
            _shotEyes = settings.LeftEye;
            _shotRightEye = settings.RightEye;
            _shotMouth = settings.Mouth;
            ApplyShotFace();
        }
    }

    private void BuildPoseActions(VBoxContainer page)
    {
        var actions = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center
        };

        page.AddChild(actions);
        PhotoAction(actions, "Load pose…", OpenPoseFile);
        PhotoAction(actions, "Save pose…", ChoosePoseDestination);

        var physics = new Button
        {
            Text = _preview.PhotoPhysicsPaused ? "Resume physics" : "Pause physics",
            CustomMinimumSize = new Vector2(0, EditorControlHeight)
        };

        actions.AddChild(physics);
        physics.Pressed += TogglePhysics;

        void TogglePhysics()
        {
            _preview.SetPhotoPhysicsPaused(!_preview.PhotoPhysicsPaused);
            physics.Text = _preview.PhotoPhysicsPaused ? "Resume physics" : "Pause physics";
            PhotoChanged();
        }
    }

    private void OpenPoseFile()
    {
        PhotoFileDialog("Load pose", FileDialog.FileModeEnum.OpenFile, ["*.pose,*.scene,*.png ; AA2U poses and scenes ; image/png,application/json,application/octet-stream"], LoadShotPose);
    }

    private void ChoosePoseDestination()
    {
        PhotoFileDialog("Save pose", FileDialog.FileModeEnum.SaveFile, PoseFiles.SaveFilters, SaveShotPose);
    }

    private void LoadShotPose(string path)
    {
        AauPhotoPose.Source source = PoseFiles.ReadSource(path);

        if (source.Count == 1)
        {
            ApplyShotPose(source.ReadCharacter(0));

            return;
        }

        var picker = new OptionButton
        {
            AccessibilityName = "Scene character",
            CustomMinimumSize = new Vector2(0, EditorControlHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        CardSheet sheet = OpenCardSheet("Choose a character pose", PhotoPromptSize, photoPrompt: true);
        sheet.Content.AddChild(picker);

        for (var index = 0; index < source.Count; index++)
            picker.AddItem($"Character {index + 1}");

        picker.Select(0);
        DialogAction(sheet, "Load pose").Pressed += LoadSelected;

        void LoadSelected()
        {
            try
            {
                ApplyShotPose(source.ReadCharacter(picker.Selected));
                sheet.Close();
            }
            catch (InvalidDataException error)
            {
                sheet.ShowError(error.Message);
            }
        }
    }

    private void ApplyShotPose(AauPhotoPose pose)
    {
        _preview.ApplyPhotoPose(pose);
        PhotoFaceSettings settings = CurrentPhotoFace.FromPose(pose.Face);
        _shotFace = settings.Expression;
        _shotEyes = settings.LeftEye;
        _shotRightEye = settings.RightEye;
        _shotMouth = settings.Mouth;
        _shotTongue = settings.Tongue;
        ApplyShotFace();
        RefreshPreviewPoseControls();
        PhotoJointsChanged();
        BuildPhotoPanel();
    }

    private void SaveShotPose(string path)
    {
        var pose = new AauPhotoPose(_preview.EditorPoseNumber, _preview.PhotoAnimationFrame, _preview.PhotoJoints, CurrentPhotoFace.ToPose());
        PoseFiles.Save(pose, path);
    }
}