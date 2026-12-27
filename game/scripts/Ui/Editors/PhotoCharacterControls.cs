using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;
using static AAReborn.Ui.Editors.EditorTheme;
using static AAReborn.Ui.Editors.EditorToolbar;
using static AAReborn.Ui.Editors.PhotoExpression;

namespace AAReborn.Ui.Editors;

internal enum PhotoFaceSection
{
    Effects,
    Eyes,
    Brows,
    Mouth
}

internal readonly record struct PhotoFaceBindings(Action<Slider>? Gesture, int MaximumEyeOpening = PhotoFaceSettings.MaximumEyeOpening, Action<PhotoFaceSection>? Adjustments = null);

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
        CustomMinimumSize = new Vector2(60, EditorControlHeight),
        Scrollable = false
    };

    internal static Label AdjustmentReadout(HBoxContainer row, string text)
    {
        const int captionWidth = 124;
        const int numberWidth = 48;
        row.GetChild<Label>(0).CustomMinimumSize = new Vector2(captionWidth, EditorRowHeight);
        Label readout = Text(row, text);
        readout.CustomMinimumSize = new Vector2(numberWidth, EditorRowHeight);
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

        Knob("Blush", face.Blush * 100, new Vector2I(0, 100), n => face = face with
        {
            Blush = n / 100f
        });

        Knob("Blush lines", face.BlushLines * 100, new Vector2I(0, 100), n => face = face with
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
            tears.Toggled += UpdateEffects;
        }

        effects.AddChild(shimmer);
        shimmer.Toggled += UpdateEffects;
        OptionButton eyePicker = Expression("Eye expression", face.Eyes, EyeExpressions);
        var eyeRange = new Vector2I(0, bindings.MaximumEyeOpening);
        Action<float> showLeftEye = Knob("Left eye openness", leftEye, eyeRange, n => leftEye = n);
        Action<float> showRightEye = Knob("Right eye openness", rightEye, eyeRange, n => rightEye = n);

        bindings.Adjustments?.Invoke(PhotoFaceSection.Eyes);

        bool splitGaze = bindings.Adjustments is not null;
        var yawRange = new Vector2I(-PhotoFaceSettings.GazeLimitDegrees.X, PhotoFaceSettings.GazeLimitDegrees.X);
        var pitchRange = new Vector2I(-PhotoFaceSettings.GazeLimitDegrees.Y, PhotoFaceSettings.GazeLimitDegrees.Y);
        Action<float> showGazeYaw = Knob(splitGaze ? "Left gaze X" : "Horizontal gaze", face.PhotoGaze.Left.X, yawRange, SetYaw);
        Action<float> showGazePitch = Knob(splitGaze ? "Left gaze Y" : "Vertical gaze", face.PhotoGaze.Left.Y, pitchRange, SetPitch);
        Action<float>? showRightYaw = null;
        Action<float>? showRightPitch = null;

        if (splitGaze)
        {
            showRightYaw = Knob("Right gaze X", face.PhotoGaze.Right.X, yawRange, SetRightYaw);
            showRightPitch = Knob("Right gaze Y", face.PhotoGaze.Right.Y, pitchRange, SetRightPitch);
        }

        PhotoAction(page, "Center gaze", CenterGaze);
        eyePicker.ItemSelected += SelectEyes;
        HBoxContainer brows = PhotoRow(page, "Brow expression");
        Button previous = BrowArrow(false);
        Label browNumber = Text(brows, "");
        Button next = BrowArrow(true);
        previous.Pressed += () => ChangeBrow(-1);
        next.Pressed += () => ChangeBrow(1);
        RefreshBrow();
        bindings.Adjustments?.Invoke(PhotoFaceSection.Brows);
        Expression("Mouth expression", face.Mouth, MouthExpressions).ItemSelected += SelectMouth;
        bindings.Adjustments?.Invoke(PhotoFaceSection.Mouth);

        void SetYaw(float degrees)
        {
            SetGaze(face.PhotoGaze.Left with
            {
                X = degrees
            }, face.PhotoGaze.Right);
        }

        void SetPitch(float degrees)
        {
            SetGaze(face.PhotoGaze.Left with
            {
                Y = degrees
            }, face.PhotoGaze.Right);
        }

        void SetRightYaw(float degrees)
        {
            SetGaze(face.PhotoGaze.Left, face.PhotoGaze.Right with
            {
                X = degrees
            });
        }

        void SetRightPitch(float degrees)
        {
            SetGaze(face.PhotoGaze.Left, face.PhotoGaze.Right with
            {
                Y = degrees
            });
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
                Icon = EditorIcons.HorizontalStepper(brows, forward),
                IconAlignment = HorizontalAlignment.Center,
                CustomMinimumSize = new Vector2(ToolbarIconSize, EditorControlHeight)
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
            next.Disabled = face.Brow == PhotoFaceSettings.BrowExpressionCount - 1;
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
            PhotoRow(page, label).AddChild(picker);

            return picker;
        }

        Action<float> Knob(string label, float initial, Vector2I range, Action<float> change)
        {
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
}