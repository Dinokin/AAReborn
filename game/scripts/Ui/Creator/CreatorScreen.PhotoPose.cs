using AAReborn.Characters.Creator;
using AAReborn.Formats.AA2U;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Characters.Rendering.HighDetail;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private string _shotJoint = "a01_J_Neck_03";
    private ModelRuleTool _shotJointTool = ModelRuleTool.Rotate;
    private bool _mirrorShot;
    // DEVIATION: AA2U selects only the shape. Photo Mode also selects an opening so shapes with identical endpoints are visible.
    private readonly record struct PhotoExpression(string Caption, int Opening = PartedLips);
    private const int PartedLips = 4;
    private static readonly PhotoExpression[] EyeExpressions = [new("u_u", 9), new("n_n", 0), new("^_^", 0), new("-_-", 0), new("o_u", 9), new("u_o", 9), new("o_n", 9), new("n_o", 9)];
    private static readonly PhotoExpression[] MouthExpressions = [new("°_°", 0), new("°◡°"), new("°∩°"), new("°w°"), new("°ω°"), new("°O°"), new("°~°"), new("° °"), new("°д°"), new("°o°"), new("°3°"), new("°▽°"), new("°ㅂ°"), new("°-°"), new("°ت°"), new("°v°"), new("°#°"), new("°⌓°"), new("°Ә°")];
    private const int BrowExpressionCount = 7;
    // AA2's gaze pivots sit behind the irises. Larger angles move them outside the eyelids.
    private static readonly Vector2I GazeLimitDegrees = new(8, 5);

    private void ApplyShotFace()
    {
        _preview.PhotoFace(_shotFace with { PhotoRightEye = _shotRightEye }, _shotEyes, _shotMouth, _shotTongue);
        PhotoChanged();
    }

    private void BuildPhotoFace(VBoxContainer page)
    {
        Knob("Blush", _shotFace.Blush * 100, new(0, 100), n => _shotFace = _shotFace with { Blush = n / 100f });
        Knob("Blush lines", _shotFace.BlushLines * 100, new(0, 100), n => _shotFace = _shotFace with { BlushLines = n / 100f });
        var tears = new CheckBox { Text = "Tears", ButtonPressed = CharacterFaceEffects.TearsVisible(_shotFace.TearMode) };
        var shimmer = new CheckBox { Text = "Eye shimmer", ButtonPressed = CharacterFaceEffects.HighlightShimmer(_shotFace.TearMode) };
        var effects = new HBoxContainer();
        page.AddChild(effects);
        effects.AddChild(tears);
        effects.AddChild(shimmer);
        tears.Toggled += UpdateEffects;
        shimmer.Toggled += UpdateEffects;
        var eyePicker = Expression("Eye expression", _shotFace.Eyes, EyeExpressions);
        var showLeftEye = Knob("Left eye openness", _shotEyes, new(0, 9), n => _shotEyes = n);
        var showRightEye = Knob("Right eye openness", _shotRightEye, new(0, 9), n => _shotRightEye = n);
        var showGazeYaw = Knob("Horizontal gaze", _shotFace.PhotoGazeDegrees.X, new(-GazeLimitDegrees.X, GazeLimitDegrees.X), yaw => _shotFace = _shotFace with { PhotoGazeDegrees = _shotFace.PhotoGazeDegrees with { X = yaw } });
        var showGazePitch = Knob("Vertical gaze", _shotFace.PhotoGazeDegrees.Y, new(-GazeLimitDegrees.Y, GazeLimitDegrees.Y), pitch => _shotFace = _shotFace with { PhotoGazeDegrees = _shotFace.PhotoGazeDegrees with { Y = pitch } });
        PhotoAction(page, "Center gaze", CenterGaze);
        eyePicker.ItemSelected += SelectEyes;
        var brows = PhotoRow(page, "Brow expression");
        var previous = BrowArrow(false);
        var browNumber = Text(brows, "", ChromeControlFontSize);
        var next = BrowArrow(true);
        previous.Pressed += () => ChangeBrow(-1);
        next.Pressed += () => ChangeBrow(1);
        RefreshBrow();
        Expression("Mouth expression", _shotFace.Mouth, MouthExpressions).ItemSelected += SelectMouth;

        void CenterGaze()
        {
            _shotFace = _shotFace with { PhotoGazeDegrees = Vector2.Zero };
            showGazeYaw(0);
            showGazePitch(0);
            ApplyShotFace();
        }

        void SelectEyes(long index)
        {
            if (_shotEyes == EyeExpressions[_shotFace.Eyes].Opening && _shotRightEye == _shotEyes)
            {
                _shotEyes = _shotRightEye = EyeExpressions[index].Opening;
                showLeftEye(_shotEyes);
                showRightEye(_shotRightEye);
            }
            _shotFace = _shotFace with { Eyes = (int)index };
            ApplyShotFace();
        }

        void SelectMouth(long index)
        {
            _shotMouth = MouthExpressions[index].Opening;
            _shotFace = _shotFace with { Mouth = (int)index };
            ApplyShotFace();
        }

        void UpdateEffects(bool pressed)
        {
            var mode = (tears.ButtonPressed, shimmer.ButtonPressed) switch
            {
                (true, true) => CharacterFaceEffects.TearMode.TearsAndShimmer,
                (true, false) => CharacterFaceEffects.TearMode.Tears,
                (false, true) => CharacterFaceEffects.TearMode.Shimmer,
                (false, false) => CharacterFaceEffects.TearMode.None
            };
            _shotFace = _shotFace with { TearMode = (int)mode };
            ApplyShotFace();
        }

        Button BrowArrow(bool forward)
        {
            var arrow = new Button
            {
                Flat = true,
                AccessibilityName = forward ? "Next brow expression" : "Previous brow expression",
                Icon = CreatorIcons.HorizontalStepper(brows, forward),
                IconAlignment = HorizontalAlignment.Center,
                CustomMinimumSize = new(ToolbarIconSize, CreatorControlHeight)
            };
            brows.AddChild(arrow);
            return arrow;
        }

        void ChangeBrow(int step)
        {
            _shotFace = _shotFace with { Brow = _shotFace.Brow + step };
            RefreshBrow();
            ApplyShotFace();
        }

        void RefreshBrow()
        {
            browNumber.Text = (_shotFace.Brow + 1).ToString();
            previous.Disabled = _shotFace.Brow == 0;
            next.Disabled = _shotFace.Brow == BrowExpressionCount - 1;
        }

        OptionButton Expression(string label, int selected, PhotoExpression[] faces)
        {
            var picker = new OptionButton { AccessibilityName = label, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            foreach (var face in faces)
                picker.AddItem(face.Caption);
            picker.Select(selected);
            PhotoRow(page, label).AddChild(picker);
            return picker;
        }

        Action<float> Knob(string label, float initial, Vector2I range, Action<float> change)
        {
            var row = PhotoRow(page, label);
            var slider = new HSlider { AccessibilityName = label, MinValue = range.X, MaxValue = range.Y, Step = range.Y == 100 ? 1 : 0.1, Value = initial, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new(60, CreatorControlHeight), Scrollable = false };
            row.AddChild(slider);
            BindPhotoGesture(slider);
            var display = Text(row, Readout(initial), ChromeControlFontSize);
            display.CustomMinimumSize = new(36, 0);
            slider.ValueChanged += UpdateFace;

            return ShowAmount;

            void ShowAmount(float amount)
            {
                slider.SetValueNoSignal(amount);
                display.Text = Readout(amount);
            }

            string Readout(float amount)
            {
                if (range.X < 0)
                    return $"{amount:0.#}°";

                return range.Y == 100 ? $"{amount:0}%" : $"{amount:0.#}";
            }

            void UpdateFace(double number)
            {
                change((float)number);
                display.Text = Readout((float)number);
                ApplyShotFace();
            }
        }
    }

    private static HBoxContainer PhotoRow(Container page, string label)
    {
        var row = new HBoxContainer();
        page.AddChild(row);
        var caption = Text(row, label, ChromeControlFontSize);
        caption.CustomMinimumSize = new(106, CreatorRowHeight);
        caption.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    private void BuildPoseActions(VBoxContainer page)
    {
        var actions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        page.AddChild(actions);
        PhotoAction(actions, "Load pose…", OpenPoseFile);
        PhotoAction(actions, "Save pose…", ChoosePoseDestination);
        var physics = new Button { Text = _preview.PhotoPhysicsPaused ? "Resume physics" : "Pause physics", CustomMinimumSize = new(0, CreatorControlHeight) };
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
        var bones = new OptionButton { AccessibilityName = "Pose joint", FitToLongestItem = false, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        page.AddChild(bones);
        if (_preview.PhotoSkeleton is not { } skeleton)
            return;
        var names = new List<(string Label, string Bone)>();
        for (int i = 0; i < skeleton.GetBoneCount(); i++)
        {
            string bone = skeleton.GetBoneName(i);
            if (CreatorPoserNames.Find(bone) is { } label)
                names.Add((label, bone));
        }
        names.Sort(static (left, right) => string.CompareOrdinal(left.Label, right.Label));
        foreach (var (label, bone) in names)
        {
            bones.AddItem(label);
            bones.SetItemMetadata(bones.ItemCount - 1, bone);
        }
        if (names.Count == 0)
            return;
        var mirror = new CheckBox { Text = "Mirror joints", ButtonPressed = _mirrorShot };
        page.AddChild(mirror);
        var fields = new SpinBox[3];
        for (int axis = 0; axis < fields.Length; axis++)
        {
            var field = new SpinBox { MinValue = -180, MaxValue = 180, Step = 1, Suffix = "°", SizeFlagsHorizontal = SizeFlags.ExpandFill, AccessibilityName = $"Rotate {"XYZ"[axis]}" };
            PhotoRow(page, $"Rotate {"XYZ"[axis]}").AddChild(field);
            fields[axis] = field;
            field.ValueChanged += Rotate;
        }
        var reset = PhotoAction(page, "Reset joint", ResetSelection);
        var help = Text(page, OS.HasFeature("android") ? "Tap a joint to rotate it (FK). Double-tap a limb to move its hand or foot (IK)." : "Click a joint to rotate it (FK). Right-click a limb to move its hand or foot (IK).", ChromeControlFontSize);
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var tabs = page.GetParent().GetParent<TabContainer>();
        bones.ItemSelected += i => SelectJoint(names[(int)i].Bone, ModelRuleTool.Rotate);
        mirror.Toggled += enabled =>
        {
            _mirrorShot = enabled;
            SelectJoint(_shotJoint, _shotJointTool);
        };
        _preview.PhotoBonePicked += SelectJoint;
        _preview.PhotoRotationChanged += ShowRotation;
        tabs.TabChanged += OnTab;
        page.TreeExiting += () =>
        {
            _preview.PhotoBonePicked -= SelectJoint;
            _preview.PhotoRotationChanged -= ShowRotation;
        };
        SelectJoint(_shotJoint, _shotJointTool);

        void OnTab(long tab)
        {
            if (tab == 1)
                SelectJoint(_shotJoint, _shotJointTool);
            else
                _preview.SelectPhotoBone(null);
        }

        void SelectJoint(string bone, ModelRuleTool tool)
        {
            int index = names.FindIndex(item => item.Bone == bone);
            if (index < 0)
            {
                index = 0;
                tool = ModelRuleTool.Rotate;
            }
            _shotJoint = names[index].Bone;
            _shotJointTool = tool;
            bones.Select(index);
            _preview.SelectPhotoBone(tabs.CurrentTab == 1 ? _shotJoint : null, tool);
            reset.Text = tool == ModelRuleTool.Move ? "Reset limb" : "Reset joint";
            foreach (var field in fields)
                field.GetParent<Control>().Visible = tool == ModelRuleTool.Rotate;
            string? opposite = names.Find(item => CreatorModelSymmetry.AreOppositeNames(_shotJoint, item.Bone)).Bone;
            mirror.Disabled = opposite is null;
            _preview.PhotoMirrorBone = _mirrorShot ? opposite : null;
            ShowRotation();
        }

        void ShowRotation()
        {
            var rotation = _preview.PhotoJoints.GetValueOrDefault(_shotJoint, Transform3D.Identity).Basis.GetEuler() * (180f / Mathf.Pi);
            for (int i = 0; i < fields.Length; i++)
                fields[i].SetValueNoSignal(rotation[i]);
        }

        void Rotate(double degrees)
        {
            _preview.RotatePhotoBone(new Vector3((float)fields[0].Value, (float)fields[1].Value, (float)fields[2].Value) * (Mathf.Pi / 180f));
        }

        void ResetSelection()
        {
            if (_shotJointTool == ModelRuleTool.Move)
                _preview.ResetPhotoIk();
            else
                _preview.RotatePhotoBone(Vector3.Zero);
        }
    }

    private void LoadShotPose(string path)
    {
        var source = AauPhotoPose.ReadSource(path);
        if (source.Count == 1)
        {
            ApplyShotPose(source.ReadCharacter(0));
            return;
        }

        var sheet = OpenCardSheet("Choose a character pose", PhotoPromptSize, photoPrompt: true);
        var characters = new OptionButton { AccessibilityName = "Scene character", CustomMinimumSize = new(0, CreatorControlHeight), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        sheet.Content.AddChild(characters);
        for (int index = 0; index < source.Count; index++)
            characters.AddItem($"Character {index + 1}");
        characters.Select(0);
        DialogAction(sheet, "Load pose").Pressed += LoadSelected;

        void LoadSelected()
        {
            try
            {
                ApplyShotPose(source.ReadCharacter(characters.Selected));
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
        if (pose.Clip is { } clip && (uint)clip > (uint)_preview.LastEditorPoseNumber)
            throw new InvalidDataException("This pose uses a base animation unavailable on this character.");
        _preview.PhotoJoints.Clear();
        foreach (var (bone, transform) in pose.Joints)
        {
            if (_preview.PhotoSkeleton?.FindBone(bone) >= 0)
                _preview.PhotoJoints.Add(bone, transform);
        }
        _preview.ApplyEditorPose(pose.Clip ?? _preview.EditorPoseNumber, restorePhotoPose: true, frame: pose.Frame);
        _shotFace = _shotFace with { PhotoGazeDegrees = (pose.Face?.GazeDegrees ?? Vector2.Zero).Clamp(-(Vector2)GazeLimitDegrees, GazeLimitDegrees) };
        if (pose.Face is { } face)
        {
            _shotFace = _shotFace with { Eyes = Math.Clamp(face.Eye, 0, EyeExpressions.Length - 1), Brow = Math.Max(0, face.Brow) % BrowExpressionCount, Mouth = Math.Clamp(face.Mouth, 0, MouthExpressions.Length - 1), Blush = Math.Clamp(face.Blush / 9, 0, 1), BlushLines = Math.Clamp(face.BlushLines / 9, 0, 1), TearMode = Math.Clamp(face.Tears, (int)CharacterFaceEffects.TearMode.None, (int)CharacterFaceEffects.TearMode.TearsAndShimmer) };
            _shotEyes = Math.Clamp(face.EyeOpen, 0, 9);
            _shotRightEye = Math.Clamp(face.RightEyeOpen ?? face.EyeOpen, 0, 9);
            _shotMouth = Math.Clamp(face.ExtendedMouthOpen ?? face.MouthOpen, 0, 18);
            _shotTongue = Math.Clamp(face.Tongue, 0, 9);
            _shotFace = _shotFace with { PhotoTongueSample = face.TongueSample is { } sample ? Math.Clamp(sample, 0, 9) : null };
        }
        ApplyShotFace();
        RefreshPreviewPoseControls();
        PhotoJointsChanged();
        BuildPhotoPanel();
    }

    private void SaveShotPose(string path)
    {
        var face = new AauPhotoFace(_shotFace.Eyes, _shotEyes, _shotFace.Brow, _shotFace.Mouth, Math.Min(9, _shotMouth), _shotFace.Blush * 9, _shotFace.TearMode, _shotTongue)
        {
            RightEyeOpen = _shotRightEye != _shotEyes ? _shotRightEye : null,
            GazeDegrees = _shotFace.PhotoGazeDegrees,
            BlushLines = _shotFace.BlushLines * 9,
            ExtendedMouthOpen = _shotMouth > 9 ? _shotMouth : null,
            TongueSample = _shotFace.PhotoTongueSample
        };
        var pose = new AauPhotoPose(_preview.EditorPoseNumber, _preview.PhotoAnimationFrame, _preview.PhotoJoints, face);
        pose.Save(path.EndsWith(".pose", StringComparison.OrdinalIgnoreCase) ? path : path + ".pose");
    }
}
