using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.AA2U;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private bool _mirrorShot;
    private string _shotJoint = "a01_J_Neck_03";
    private ModelRuleTool _shotJointTool = ModelRuleTool.Rotate;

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
            CustomMinimumSize = new Vector2(0, CreatorControlHeight)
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
        PhotoFileDialog("Save pose", FileDialog.FileModeEnum.SaveFile, ["*.pose ; Pose"], SaveShotPose);
    }

    private void BuildPhotoPose(VBoxContainer page)
    {
        BuildPoseActions(page);
        TabContainer tabs = page.GetParent().GetParent<TabContainer>();
        PhotoJointControls state = null!;

        state = new PhotoJointControls
        {
            Skeleton = _preview.PhotoSkeleton,
            Markers = _preview.JointMarkers,
            Bone = _shotJoint,
            Tool = _shotJointTool,
            Mirror = _mirrorShot,
            Adjustment = GetAdjustment,
            Rotate = _preview.RotatePhotoBone,
            ResetLimb = _preview.ResetPhotoIk,
            Selected = OnSelection
        };

        PhotoCharacterControls.BuildPose(page, state);

        if (state.Pick is null)
            return;

        _preview.PhotoBonePicked += state.Pick;
        _preview.PhotoRotationChanged += state.Refresh;
        tabs.TabChanged += OnTab;
        page.TreeExiting += Disconnect;

        Transform3D GetAdjustment() => _preview.PhotoJoints.GetValueOrDefault(_shotJoint, Transform3D.Identity);

        void OnSelection(string? mirror)
        {
            _shotJoint = state.Bone;
            _shotJointTool = state.Tool;
            _mirrorShot = state.Mirror;
            _preview.SelectPhotoBone(tabs.CurrentTab == 1 ? _shotJoint : null, _shotJointTool);
            _preview.PhotoMirrorBone = mirror;
        }

        void OnTab(long tab)
        {
            if (tab == 1)
                state.Pick(_shotJoint, _shotJointTool);
            else
                _preview.SelectPhotoBone(null);
        }

        void Disconnect()
        {
            _preview.PhotoBonePicked -= state.Pick;
            _preview.PhotoRotationChanged -= state.Refresh;
            tabs.TabChanged -= OnTab;
        }
    }

    private void LoadShotPose(string path)
    {
        PickCharacterPose(path, OpenChooser, ApplyShotPose, static error => error is InvalidDataException);

        CardSheet OpenChooser(OptionButton picker)
        {
            picker.CustomMinimumSize = new Vector2(0, CreatorControlHeight);

            return OpenCardSheet("Choose a character pose", PhotoPromptSize, photoPrompt: true);
        }
    }

    internal static void PickCharacterPose(string path, Func<OptionButton, CardSheet> open, Action<AauPhotoPose> apply, Predicate<Exception> isFileError)
    {
        AauPhotoPose.Source source = AauPhotoPose.ReadSource(path);

        if (source.Count == 1)
        {
            apply(source.ReadCharacter(0));

            return;
        }

        var picker = new OptionButton
        {
            AccessibilityName = "Scene character",
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        CardSheet sheet = open(picker);
        sheet.Content.AddChild(picker);

        for (var index = 0; index < source.Count; index++)
            picker.AddItem($"Character {index + 1}");

        picker.Select(0);
        DialogAction(sheet, "Load pose").Pressed += LoadSelected;

        void LoadSelected()
        {
            try
            {
                apply(source.ReadCharacter(picker.Selected));
                sheet.Close();
            }
            catch (Exception error) when (isFileError(error))
            {
                sheet.ShowError(error.Message);
            }
        }
    }

    private void ApplyShotPose(AauPhotoPose pose)
    {
        if (pose.Clip is { } clip && (uint)clip > (uint)_preview.LastEditorPoseNumber)
            throw new InvalidDataException("This pose uses a base animation unavailable on this character.");

        _preview.PhotoJoints.Clear();

        foreach ((string bone, Transform3D transform) in pose.Joints)
        {
            if (_preview.PhotoSkeleton?.FindBone(bone) >= 0)
                _preview.PhotoJoints.Add(bone, transform);
        }

        _preview.ApplyEditorPose(pose.Clip ?? _preview.EditorPoseNumber, true, pose.Frame);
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
        pose.Save(path.EndsWith(".pose", StringComparison.OrdinalIgnoreCase) ? path : path + ".pose");
    }
}