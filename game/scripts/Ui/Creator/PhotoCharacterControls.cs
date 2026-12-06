using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Characters.Rendering.HighDetail;
using Godot;
using static AAReborn.Characters.Rendering.HighDetail.PhotoExpression;
using static AAReborn.Ui.Creator.CreatorScreen;

namespace AAReborn.Ui.Creator;

internal sealed class PhotoJointControls
{
    internal required Skeleton3D? Skeleton { get; init; }
    internal required PhotoJointMarkers Markers { get; init; }
    internal required string Bone { get; set; }
    internal ModelRuleTool Tool { get; set; }
    internal bool Mirror { get; set; }
    internal required Func<Transform3D> Adjustment { get; init; }
    internal required Action<Vector3> Rotate { get; init; }
    internal required Action ResetLimb { get; init; }
    internal required Action<string?> Selected { get; init; }
    internal Action<string, ModelRuleTool>? Pick;
    internal Action? Refresh;
}

internal static class PhotoCharacterControls
{
    internal static void BuildFace(VBoxContainer page, PhotoFaceSettings initial, Action<PhotoFaceSettings> changed, Action<Slider>? bindGesture = null)
    {
        var face = initial.Expression;
        float leftEye = initial.LeftEye, rightEye = initial.RightEye, mouth = initial.Mouth;

        void Apply()
        {
            changed(new(face, leftEye, rightEye, mouth, initial.Tongue));
        }

        Knob("Blush", face.Blush * 100, new(0, 100), n => face = face with { Blush = n / 100f });
        Knob("Blush lines", face.BlushLines * 100, new(0, 100), n => face = face with { BlushLines = n / 100f });
        var tears = new CheckBox { Text = "Tears", ButtonPressed = CharacterFaceEffects.TearsVisible(face.TearMode) };
        var shimmer = new CheckBox { Text = "Eye shimmer", ButtonPressed = CharacterFaceEffects.HighlightShimmer(face.TearMode) };
        var effects = new HBoxContainer();
        page.AddChild(effects);
        effects.AddChild(tears);
        effects.AddChild(shimmer);
        tears.Toggled += UpdateEffects;
        shimmer.Toggled += UpdateEffects;
        var eyePicker = Expression("Eye expression", face.Eyes, EyeExpressions);
        var showLeftEye = Knob("Left eye openness", leftEye, new(0, 9), n => leftEye = n);
        var showRightEye = Knob("Right eye openness", rightEye, new(0, 9), n => rightEye = n);
        var showGazeYaw = Knob("Horizontal gaze", face.PhotoGazeDegrees.X, new(-GazeLimitDegrees.X, GazeLimitDegrees.X), yaw => face = face with { PhotoGazeDegrees = face.PhotoGazeDegrees with { X = yaw } });
        var showGazePitch = Knob("Vertical gaze", face.PhotoGazeDegrees.Y, new(-GazeLimitDegrees.Y, GazeLimitDegrees.Y), pitch => face = face with { PhotoGazeDegrees = face.PhotoGazeDegrees with { Y = pitch } });
        PhotoAction(page, "Center gaze", CenterGaze);
        eyePicker.ItemSelected += SelectEyes;
        var brows = PhotoRow(page, "Brow expression");
        var previous = BrowArrow(false);
        var browNumber = Text(brows, "");
        var next = BrowArrow(true);
        previous.Pressed += () => ChangeBrow(-1);
        next.Pressed += () => ChangeBrow(1);
        RefreshBrow();
        Expression("Mouth expression", face.Mouth, MouthExpressions).ItemSelected += SelectMouth;

        void CenterGaze()
        {
            face = face with { PhotoGazeDegrees = Vector2.Zero };
            showGazeYaw(0);
            showGazePitch(0);
            Apply();
        }

        void SelectEyes(long index)
        {
            if (leftEye == EyeExpressions[face.Eyes].Opening && rightEye == leftEye)
            {
                leftEye = rightEye = EyeExpressions[index].Opening;
                showLeftEye(leftEye);
                showRightEye(rightEye);
            }
            face = face with { Eyes = (int)index };
            Apply();
        }

        void SelectMouth(long index)
        {
            mouth = MouthExpressions[index].Opening;
            face = face with { Mouth = (int)index };
            Apply();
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
            face = face with { TearMode = (int)mode };
            Apply();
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
            face = face with { Brow = face.Brow + step };
            RefreshBrow();
            Apply();
        }

        void RefreshBrow()
        {
            browNumber.Text = (face.Brow + 1).ToString();
            previous.Disabled = face.Brow == 0;
            next.Disabled = face.Brow == BrowExpressionCount - 1;
        }

        OptionButton Expression(string label, int selected, PhotoExpression[] faces)
        {
            var picker = new OptionButton { AccessibilityName = label, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            foreach (var face in faces)
                picker.AddItem(face.Caption);
            picker.Select(selected);
            PhotoRow(page, label).AddChild(picker);
            return picker;
        }

        Action<float> Knob(string label, float initial, Vector2I range, Action<float> change)
        {
            var row = PhotoRow(page, label);
            var slider = new HSlider { AccessibilityName = label, MinValue = range.X, MaxValue = range.Y, Step = range.Y == 100 ? 1 : 0.1, Value = initial, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new(60, CreatorControlHeight), Scrollable = false };
            row.AddChild(slider);
            bindGesture?.Invoke(slider);
            var display = Text(row, Readout(initial));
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
                Apply();
            }
        }
    }

    internal static void BuildPose(VBoxContainer page, PhotoJointControls state)
    {
        var bones = new OptionButton { AccessibilityName = "Pose joint", FitToLongestItem = false, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        page.AddChild(bones);
        if (state.Skeleton is not { } skeleton)
            return;
        var names = new List<JointChoice>();
        PopulateJoints();
        var options = new HBoxContainer();
        page.AddChild(options);
        var mirror = new CheckBox { Text = "Mirror joints", ButtonPressed = state.Mirror };
        options.AddChild(mirror);
        var showAll = new CheckBox { Text = "Display all bones", ButtonPressed = state.Markers.ShowAll };
        options.AddChild(showAll);
        var fields = new SpinBox[3];
        for (int axis = 0; axis < fields.Length; axis++)
        {
            var field = new SpinBox { MinValue = -180, MaxValue = 180, Step = 1, Suffix = "°", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AccessibilityName = $"Rotate {"XYZ"[axis]}" };
            PhotoRow(page, $"Rotate {"XYZ"[axis]}").AddChild(field);
            fields[axis] = field;
            field.ValueChanged += Rotate;
        }
        var reset = PhotoAction(page, "Reset joint", ResetSelection);
        var help = Text(page, OS.HasFeature("android") ? "Tap a joint to rotate it (FK). Double-tap a limb to move its hand or foot (IK)." : "Click a joint to rotate it (FK). Right-click a limb to move its hand or foot (IK).");
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        bones.ItemSelected += i => SelectJoint(names[(int)i].Bone, ModelRuleTool.Rotate);
        mirror.Toggled += ToggleMirror;
        showAll.Toggled += ToggleAllBones;
        state.Pick = SelectJoint;
        state.Refresh = ShowRotation;
        SelectJoint(state.Bone, state.Tool);

        void PopulateJoints()
        {
            names.Clear();
            bones.Clear();
            for (int index = 0, count = skeleton.GetBoneCount(); index < count; index++)
            {
                string bone = skeleton.GetBoneName(index);
                string? label = CreatorPoserNames.Find(bone);
                if (label is not null || state.Markers.ShowAll || bone == state.Bone)
                    names.Add(new(label ?? bone, bone));
            }
            names.Sort(static (left, right) => string.CompareOrdinal(left.Label, right.Label));
            foreach (var (label, bone) in names)
            {
                bones.AddItem(label);
                bones.SetItemMetadata(bones.ItemCount - 1, bone);
            }
        }

        void ToggleAllBones(bool enabled)
        {
            state.Markers.SetShowAll(enabled);
            PopulateJoints();
            SelectJoint(state.Bone, state.Tool);
        }

        void ToggleMirror(bool enabled)
        {
            state.Mirror = enabled;
            SelectJoint(state.Bone, state.Tool);
        }
        void SelectJoint(string bone, ModelRuleTool tool)
        {
            if (names.Count == 0)
                return;

            int index = names.FindIndex(item => item.Bone == bone);
            if (index < 0)
            {
                index = 0;
                tool = ModelRuleTool.Rotate;
            }
            state.Bone = names[index].Bone;
            state.Tool = tool;
            bones.Select(index);
            reset.Text = tool == ModelRuleTool.Move ? "Reset limb" : "Reset joint";
            foreach (var field in fields)
                field.GetParent<Control>().Visible = tool == ModelRuleTool.Rotate;
            string? opposite = names.Find(item => CreatorModelSymmetry.AreOppositeNames(state.Bone, item.Bone)).Bone;
            mirror.Disabled = opposite is null;
            state.Selected(state.Mirror ? opposite : null);
            ShowRotation();
        }

        void ShowRotation()
        {
            var rotation = state.Adjustment().Basis.GetEuler() * (180f / Mathf.Pi);
            for (int i = 0; i < fields.Length; i++)
                fields[i].SetValueNoSignal(rotation[i]);
        }

        void Rotate(double degrees)
        {
            state.Rotate(new Vector3((float)fields[0].Value, (float)fields[1].Value, (float)fields[2].Value) * (Mathf.Pi / 180f));
        }

        void ResetSelection()
        {
            if (state.Tool == ModelRuleTool.Move)
                state.ResetLimb();
            else
                state.Rotate(Vector3.Zero);
        }
    }

    private readonly record struct JointChoice(string Label, string Bone);
}
