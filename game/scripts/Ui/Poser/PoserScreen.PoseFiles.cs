using AAReborn.Formats.AA2U;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private bool CanTransferPose(SceneEntry? entry) => entry?.Visual is PoserCharacter && (entry.Player is null || PausedPlayer(entry) is not null);

    private static PoserPose CapturePose(SceneEntry entry, Performer? paused)
    {
        if (paused is null)
            return entry.Item.Pose;

        return entry.Item.Pose with
        {
            Face = paused.PausedFace(),
            FaceSample = paused.CaptureFace(),
            Adjustments = default,
            PhysicsPaused = true,
            Joints = new Dictionary<string, Transform3D>(((PoserCharacter)entry.Visual!).Adjustments, StringComparer.Ordinal)
        };
    }

    private void SavePoseAs(SceneEntry target)
    {
        PickFile("Save pose", ["*.pose ; Pose"], Save, FileDialog.FileModeEnum.SaveFile);

        void Save(string path)
        {
            string file = path.EndsWith(".pose", StringComparison.OrdinalIgnoreCase) ? path : path + ".pose";
            PoseOptions(target, file, null);
        }
    }

    private void BrowsePose(SceneEntry target)
    {
        PickFile("Load pose", ["*.pose,*.scene,*.png ; AA2U poses and scenes ; image/png,application/json,application/octet-stream"], path => LoadCharacterPose(target, path));
    }

    private void LoadCharacterPose(SceneEntry target, string path)
    {
        PoseOptions(target, path, AauPhotoPose.ReadSource(path));
    }

    private void PoseOptions(SceneEntry target, string path, AauPhotoPose.Source? source)
    {
        if (!_byId.ContainsKey(target.Item.Id) || !CanTransferPose(target))
            return;

        var actor = (PoserCharacter)target.Visual!;
        Performer? paused = PausedPlayer(target);
        paused?.CaptureJoints();
        PoserPose start = CapturePose(target, paused);
        PoserPose end = start;
        PoserPose displayed = start;
        AauPhotoPose? imported = null;
        byte[]? simulation = null;
        var previewing = false;
        PoseMode mode = PoseMode.Merge;
        var character = 0;
        const int percent = 100;
        float weight = 1;

        var dialog = new ConfirmationDialog
        {
            Title = $"{(source is null ? "Save pose" : "Apply pose")} · {target.Item.Name}",
            OkButtonText = source is null ? "Save" : "Apply",
            Exclusive = true
        };

        var categories = new GridContainer
        {
            Columns = 2
        };

        PoseParts parts = PoseParts.All;

        var warning = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Visible = false
        };

        var panel = new VBoxContainer();
        dialog.AddChild(panel);

        if (source is { Count: > 1 })
        {
            var picker = new OptionButton
            {
                AccessibilityName = "Scene character"
            };

            panel.AddChild(picker);

            for (var index = 0; index < source.Count; index++)
                picker.AddItem($"Character {index + 1}");

            picker.ItemSelected += ChangeCharacter;
        }

        var actions = new HBoxContainer();
        panel.AddChild(actions);

        if (source is not null)
        {
            var policy = new OptionButton
            {
                AccessibilityName = "Load mode",
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            actions.AddChild(policy);
            policy.AddItem("Merge");
            policy.AddItem("Replace");
            policy.SetItemTooltip((int)PoseMode.Merge, "Keep omitted adjustments.");
            policy.SetItemTooltip((int)PoseMode.Replace, "Clear omitted adjustments in the selected categories.");
            policy.ItemSelected += ChangeMode;
        }

        Command(actions, "All", () => SelectParts(PoseParts.All));
        Command(actions, "None", () => SelectParts(PoseParts.None));
        panel.AddChild(categories);

        foreach (PoseCategory group in PoseCategories)
        {
            var option = new CheckBox
            {
                Text = group.Title,
                ButtonPressed = true,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            categories.AddChild(option);
            option.Toggled += ChangePart;

            void ChangePart(bool enabled)
            {
                parts = enabled ? parts | group.Part : parts & ~group.Part;
                UpdateSelection();
            }
        }

        if (source is not null)
        {
            var row = new HBoxContainer();
            panel.AddChild(row);

            var slider = new HSlider
            {
                AccessibilityName = "Pose blend",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.Fill,
                MinValue = 0,
                MaxValue = percent,
                Step = 1,
                Value = percent,
                Scrollable = false
            };

            row.AddChild(slider);

            var amount = new Label
            {
                Text = "Blend 100%",
                CustomMinimumSize = new Vector2(90, 0)
            };

            row.AddChild(amount);
            slider.ValueChanged += ChangeWeight;

            void ChangeWeight(double position)
            {
                weight = (float)position / percent;
                amount.Text = $"Blend {position}%";
                Preview();
            }
        }

        panel.AddChild(warning);
        dialog.Confirmed += Confirm;
        dialog.Canceled += Cancel;
        AddChild(dialog);
        UpdateSelection();
        dialog.PopupCenteredClamped(new Vector2I(318, 300));

        if (source is not null && dialog.IsEmbedded())
            dialog.Position = new Vector2I(Math.Max(0, (int)GetViewportRect().Size.X - dialog.Size.X - 12), dialog.Position.Y);

        void ChangeCharacter(long index)
        {
            character = (int)index;
            imported = null;
            UpdateSelection();
        }

        void ChangeMode(long index)
        {
            mode = (PoseMode)index;
            UpdateSelection();
        }

        void SelectParts(PoseParts scope)
        {
            parts = scope;

            for (var index = 0; index < PoseCategories.Length; index++)
                categories.GetChild<CheckBox>(index).SetPressedNoSignal((scope & PoseCategories[index].Part) != 0);

            UpdateSelection();
        }

        void UpdateSelection()
        {
            dialog.GetOkButton().Disabled = parts == PoseParts.None;

            if (source is null)
                return;

            warning.Hide();

            try
            {
                imported ??= source.ReadCharacter(character, true);
                end = new PoseSelection(parts, mode).Apply(start, actor, imported);
            }
            catch (Exception error) when (IsFileError(error))
            {
                end = start;
                warning.Text = error.Message;
                warning.Show();
                dialog.GetOkButton().Disabled = true;
            }

            Preview();
        }

        void Preview()
        {
            PoserPose next = PoseSelection.Blend(start, end, weight);

            if (next == displayed)
                return;

            if (next == start)
            {
                RestorePreview();

                return;
            }

            if (!previewing && (actor.BodyDriven || !start.PhysicsPaused))
                simulation ??= actor.SequenceRig.Physics.Secondary.Runtime?.CaptureSimulation();

            if (!previewing && paused is not null)
                actor.RestorePose(next);
            else
                actor.Apply(next);

            previewing = true;
            displayed = next;
            PresentGizmo();
        }

        void Cancel()
        {
            dialog.QueueFree();

            if (previewing)
                RestorePreview();
        }

        void RestorePreview()
        {
            previewing = false;
            displayed = start;

            if (paused is not null)
            {
                paused.Release(true);
                paused.Bind(_playback.Sources, Notice);
                _playback.Resample(paused, _frame >= _lastFrame);

                if (_heldPerformance && actor.BodyDriven)
                    actor.SetPlaybackPhysics(true);
            }
            else
            {
                actor.Apply(start);
            }

            if (simulation is not null && actor.SequenceRig.Physics.Secondary.Runtime is { } runtime)
            {
                if (!runtime.RestoreSimulation(simulation))
                {
                    actor.SequenceRig.Physics.Refit();
                    actor.SequenceRig.ResetSprings();
                    Notice("The simulation changed during preview and was reset.");
                }

                if (_heldPerformance && (actor.BodyDriven || !start.PhysicsPaused))
                    runtime.Hold(true);
            }

            paused?.CaptureJoints();
            PresentGizmo();
        }

        void Confirm()
        {
            if (source is null)
            {
                dialog.QueueFree();
                TryFileAction(Save, path);

                return;
            }

            if (displayed == start)
            {
                Cancel();

                return;
            }

            dialog.QueueFree();

            if (paused is not null)
            {
                KeepPausedPose(target, displayed);
            }
            else
            {
                EditItem(target.Item with
                {
                    Pose = displayed
                });

                RefreshInspector();
            }

            RememberPose(path);
        }

        void Save(string file)
        {
            new PoseSelection(parts).Export(start, actor).Save(file);
            RememberPose(file);
        }
    }
}