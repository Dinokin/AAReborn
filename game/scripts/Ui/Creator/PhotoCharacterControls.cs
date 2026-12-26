using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using Godot;
using static AAReborn.Characters.Rendering.HighDetail.PhotoExpression;
using static AAReborn.Ui.Creator.CreatorScreen;

namespace AAReborn.Ui.Creator;

internal sealed class PhotoJointControls
{
    internal Action<string, ModelRuleTool>? Pick;
    internal Action? Refresh;
    internal required CharacterSkeleton? Skeleton { get; init; }
    internal required PhotoJointMarkers Markers { get; init; }
    internal required string Bone { get; set; }
    internal ModelRuleTool Tool { get; set; }
    internal bool Mirror { get; set; }
    internal required Func<Transform3D> Adjustment { get; init; }
    internal required Action<Vector3> Rotate { get; init; }
    internal required Action ResetLimb { get; init; }
    internal required Action<string?> Selected { get; init; }
}

internal enum PhotoFaceField
{
    Blush,
    BlushLines,
    Tears,
    Shimmer,
    EyeExpression,
    LeftEye,
    RightEye,
    HorizontalGaze,
    VerticalGaze,
    LeftGazeYaw,
    LeftGazePitch,
    RightGazeYaw,
    RightGazePitch,
    Brow,
    MouthExpression
}

internal enum PhotoFaceSection
{
    Effects,
    Eyes,
    Brows,
    Mouth
}

internal readonly record struct PhotoFaceBindings(Action<Slider>? Gesture, Action<HBoxContainer, PhotoFaceField>? Key = null, int MaximumEyeOpening = PhotoFaceSettings.MaximumEyeOpening, Action<PhotoFaceSection>? Adjustments = null);

internal static class PhotoCharacterControls
{
    internal static HSlider PhotoSlider(string caption, Vector2I range, double step, double initial) => new()
    {
        AccessibilityName = caption,
        MinValue = range.X,
        MaxValue = range.Y,
        Step = step,
        Value = initial,
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        CustomMinimumSize = new Vector2(60, CreatorControlHeight),
        Scrollable = false
    };

    internal static Label AdjustmentReadout(HBoxContainer row, string text)
    {
        const int captionWidth = 124;
        const int numberWidth = 48;
        row.GetChild<Label>(0).CustomMinimumSize = new Vector2(captionWidth, CreatorRowHeight);
        Label readout = Text(row, text);
        readout.CustomMinimumSize = new Vector2(numberWidth, CreatorRowHeight);
        readout.HorizontalAlignment = HorizontalAlignment.Right;
        readout.VerticalAlignment = VerticalAlignment.Center;

        return readout;
    }

    internal static void BuildFace(VBoxContainer page, PhotoFaceSettings initial, Action<PhotoFaceSettings> changed, PhotoFaceBindings bindings)
    {
        CharacterFaceExpression face = initial.Expression;
        float leftEye = initial.LeftEye, rightEye = initial.RightEye, mouth = initial.Mouth;

        void Apply()
        {
            changed(new PhotoFaceSettings(face, leftEye, rightEye, mouth, initial.Tongue));
        }

        Knob(PhotoFaceField.Blush, face.Blush * 100, new Vector2I(0, 100), n => face = face with
        {
            Blush = n / 100f
        });

        Knob(PhotoFaceField.BlushLines, face.BlushLines * 100, new Vector2I(0, 100), n => face = face with
        {
            BlushLines = n / 100f
        });

        CheckBox? tears = null;
        bindings.Adjustments?.Invoke(PhotoFaceSection.Effects);

        var shimmer = new CheckBox
        {
            Text = "Eye shimmer",
            ButtonPressed = CharacterFaceEffects.HighlightShimmer(face.TearMode)
        };

        var effects = new HBoxContainer();
        page.AddChild(effects);

        if (bindings.Adjustments is null)
        {
            tears = new CheckBox
            {
                Text = "Tears",
                ButtonPressed = CharacterFaceEffects.TearsVisible(face.TearMode)
            };

            effects.AddChild(tears);
            bindings.Key?.Invoke(effects, PhotoFaceField.Tears);
            tears.Toggled += UpdateEffects;
        }

        effects.AddChild(shimmer);
        bindings.Key?.Invoke(effects, PhotoFaceField.Shimmer);
        shimmer.Toggled += UpdateEffects;
        OptionButton eyePicker = Expression("Eye expression", face.Eyes, EyeExpressions);
        var eyeRange = new Vector2I(0, bindings.MaximumEyeOpening);
        Action<float> showLeftEye = Knob(PhotoFaceField.LeftEye, leftEye, eyeRange, n => leftEye = n);
        Action<float> showRightEye = Knob(PhotoFaceField.RightEye, rightEye, eyeRange, n => rightEye = n);

        bindings.Adjustments?.Invoke(PhotoFaceSection.Eyes);

        bool splitGaze = bindings.Adjustments is not null;
        var yawRange = new Vector2I(-GazeLimitDegrees.X, GazeLimitDegrees.X);
        var pitchRange = new Vector2I(-GazeLimitDegrees.Y, GazeLimitDegrees.Y);
        Action<float> showGazeYaw = Knob(splitGaze ? PhotoFaceField.LeftGazeYaw : PhotoFaceField.HorizontalGaze, face.PhotoGaze.Left.X, yawRange, SetYaw);
        Action<float> showGazePitch = Knob(splitGaze ? PhotoFaceField.LeftGazePitch : PhotoFaceField.VerticalGaze, face.PhotoGaze.Left.Y, pitchRange, SetPitch);
        Action<float>? showRightYaw = null;
        Action<float>? showRightPitch = null;

        if (splitGaze)
        {
            showRightYaw = Knob(PhotoFaceField.RightGazeYaw, face.PhotoGaze.Right.X, yawRange, SetRightYaw);
            showRightPitch = Knob(PhotoFaceField.RightGazePitch, face.PhotoGaze.Right.Y, pitchRange, SetRightPitch);
        }

        PhotoAction(page, "Center gaze", CenterGaze);
        eyePicker.ItemSelected += SelectEyes;
        HBoxContainer brows = PhotoRow(page, "Brow expression");
        Button previous = BrowArrow(false);
        Label browNumber = Text(brows, "");
        Button next = BrowArrow(true);
        previous.Pressed += () => ChangeBrow(-1);
        next.Pressed += () => ChangeBrow(1);
        bindings.Key?.Invoke(brows, PhotoFaceField.Brow);
        RefreshBrow();
        bindings.Adjustments?.Invoke(PhotoFaceSection.Brows);
        Expression("Mouth expression", face.Mouth, MouthExpressions).ItemSelected += SelectMouth;
        bindings.Adjustments?.Invoke(PhotoFaceSection.Mouth);

        void SetYaw(float degrees)
        {
            SetGaze(face.PhotoGaze.Left with { X = degrees }, face.PhotoGaze.Right);
        }

        void SetPitch(float degrees)
        {
            SetGaze(face.PhotoGaze.Left with { Y = degrees }, face.PhotoGaze.Right);
        }

        void SetRightYaw(float degrees)
        {
            SetGaze(face.PhotoGaze.Left, face.PhotoGaze.Right with { X = degrees });
        }

        void SetRightPitch(float degrees)
        {
            SetGaze(face.PhotoGaze.Left, face.PhotoGaze.Right with { Y = degrees });
        }

        void SetGaze(Vector2 left, Vector2 right)
        {
            face = face with
            {
                PhotoGazeDegrees = left,
                PhotoRightGazeDegrees = splitGaze && right != left ? right : null
            };
        }

        void CenterGaze()
        {
            SetGaze(Vector2.Zero, Vector2.Zero);
            showGazeYaw(0);
            showGazePitch(0);
            showRightYaw?.Invoke(0);
            showRightPitch?.Invoke(0);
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

            face = face with
            {
                Eyes = (int)index
            };

            Apply();
        }

        void SelectMouth(long index)
        {
            mouth = MouthExpressions[index].Opening;

            face = face with
            {
                Mouth = (int)index
            };

            Apply();
        }

        void UpdateEffects(bool pressed)
        {
            bool visible = tears?.ButtonPressed ?? CharacterFaceEffects.TearsVisible(face.TearMode);

            CharacterFaceEffects.TearMode mode = (visible, shimmer.ButtonPressed) switch
            {
                (true, true) => CharacterFaceEffects.TearMode.TearsAndShimmer,
                (true, false) => CharacterFaceEffects.TearMode.Tears,
                (false, true) => CharacterFaceEffects.TearMode.Shimmer,
                (false, false) => CharacterFaceEffects.TearMode.None
            };

            face = face with
            {
                TearMode = (int)mode
            };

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
                CustomMinimumSize = new Vector2(ToolbarIconSize, CreatorControlHeight)
            };

            brows.AddChild(arrow);

            return arrow;
        }

        void ChangeBrow(int step)
        {
            face = face with
            {
                Brow = face.Brow + step
            };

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
            var picker = new OptionButton
            {
                AccessibilityName = label,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };

            foreach (PhotoExpression face in faces)
                picker.AddItem(face.Caption);

            picker.Select(selected);
            HBoxContainer row = PhotoRow(page, label);
            row.AddChild(picker);
            bindings.Key?.Invoke(row, faces == EyeExpressions ? PhotoFaceField.EyeExpression : PhotoFaceField.MouthExpression);

            return picker;
        }

        Action<float> Knob(PhotoFaceField field, float initial, Vector2I range, Action<float> change)
        {
            string label = field switch
            {
                PhotoFaceField.Blush => "Blush",
                PhotoFaceField.BlushLines => "Blush lines",
                PhotoFaceField.LeftEye => "Left eye openness",
                PhotoFaceField.RightEye => "Right eye openness",
                PhotoFaceField.HorizontalGaze => "Horizontal gaze",
                PhotoFaceField.VerticalGaze => "Vertical gaze",
                PhotoFaceField.LeftGazeYaw => "Left gaze X",
                PhotoFaceField.LeftGazePitch => "Left gaze Y",
                PhotoFaceField.RightGazeYaw => "Right gaze X",
                PhotoFaceField.RightGazePitch => "Right gaze Y",
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };

            HBoxContainer row = PhotoRow(page, label);

            HSlider slider = PhotoSlider(label, range, range.Y == 100 ? 1 : 0.1, initial);

            if (range.Y == PhotoFaceSettings.MaximumEyeOpening)
            {
                slider.TickCount = 3;
                slider.TooltipText = "9 is the original maximum";
            }

            row.AddChild(slider);
            bindings.Gesture?.Invoke(slider);
            Label display;

            if (bindings.Adjustments is null)
            {
                display = Text(row, Readout(initial));
                display.CustomMinimumSize = new Vector2(36, 0);
            }
            else
            {
                display = AdjustmentReadout(row, Readout(initial));
            }

            bindings.Key?.Invoke(row, field);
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

    internal static void BuildPose(VBoxContainer page, PhotoJointControls state, bool compact = false)
    {
        var bones = new OptionButton
        {
            AccessibilityName = "Pose joint",
            FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };

        page.AddChild(bones);

        if (state.Skeleton is not { } skeleton)
            return;

        var names = new List<JointChoice>();
        PopulateJoints();
        var options = new HBoxContainer();
        page.AddChild(options);

        var mirror = new CheckBox
        {
            Text = "Mirror joints",
            ButtonPressed = state.Mirror
        };

        options.AddChild(mirror);

        var showAll = new CheckBox
        {
            Text = "Display all bones",
            ButtonPressed = state.Markers.ShowAll
        };

        options.AddChild(showAll);
        HBoxContainer? rotationRow = null;

        if (compact)
        {
            rotationRow = new HBoxContainer();
            page.AddChild(rotationRow);
        }

        var fields = new SpinBox[3];

        for (var axis = 0; axis < fields.Length; axis++)
        {
            var field = new SpinBox
            {
                MinValue = -180,
                MaxValue = 180,
                Step = 1,
                Format = compact ? $"{"XYZ"[axis]} %s°" : "%s °",
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                AccessibilityName = $"Rotate {"XYZ"[axis]}"
            };

            if (compact)
                field.GetLineEdit().AddThemeConstantOverride("minimum_character_width", 2);

            (rotationRow ?? PhotoRow(page, field.AccessibilityName)).AddChild(field);
            fields[axis] = field;
            field.ValueChanged += Rotate;
        }

        Button reset = PhotoAction(page, "Reset joint", ResetSelection);
        Label help = Text(page, OS.HasFeature("android") ? "Tap a joint for FK. Double-tap it for IK, then drag an arrow." : "Click a joint for FK. Right-click it for IK, then drag an arrow.");
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        bones.ItemSelected += i => SelectJoint(names[(int)i].Bone, state.Tool);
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
                    names.Add(new JointChoice(label ?? bone, bone));
            }

            names.Sort(static (left, right) => string.CompareOrdinal(left.Label, right.Label));

            foreach (JointChoice joint in names)
                bones.AddItem(joint.Label);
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
            reset.Text = tool == ModelRuleTool.Move ? "Reset IK chain" : "Reset joint";

            if (rotationRow is not null)
                rotationRow.Visible = tool == ModelRuleTool.Rotate;
            else
                foreach (SpinBox field in fields)
                    field.GetParent<Control>().Visible = tool == ModelRuleTool.Rotate;

            string? opposite = names.Find(item => CreatorModelSymmetry.AreOppositeNames(state.Bone, item.Bone)).Bone;
            mirror.Disabled = opposite is null;
            state.Selected(state.Mirror ? opposite : null);
            ShowRotation();
        }

        void ShowRotation()
        {
            Vector3 rotation = state.Adjustment().Basis.GetEuler() * (180f / Mathf.Pi);

            for (var i = 0; i < fields.Length; i++)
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