using System.Collections.Immutable;
using AAReborn.Formats.AA2U;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private void AssignScene(AauPhotoPose.Source source)
    {
        const int maximumRoles = 1024;
        int roleCount = source.Count;

        if (!source.IsScene || roleCount > maximumRoles)
            throw new InvalidDataException("Choose an AA2U v1 scene with up to 1024 poses.");

        AauPhotoPose.Shot? shot = source.ReadShot();
        Vector3? direction = source.ReadDirection();

        if (_playing)
            FinishPerformance();

        var cast = new List<SceneEntry>(_sceneCharacters.Count);

        foreach (TreeItem row in DescendantRows(_treeRoot))
        {
            SceneEntry entry = _byId[RowId(row)];

            if (entry.Visual is PoserCharacter)
                cast.Add(entry);
        }

        var dialog = new ConfirmationDialog
        {
            Title = "Apply AA2U scene",
            OkButtonText = "Apply",
            Exclusive = true
        };

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };

        dialog.AddChild(scroll);

        var panel = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        scroll.AddChild(panel);
        var roles = new OptionButton[roleCount];
        var assigned = new SceneEntry?[roleCount];
        var labels = new string[cast.Count];

        for (var target = 0; target < cast.Count; target++)
            labels[target] = $"{target + 1} · {cast[target].Item.Name}";

        for (var index = 0; index < roleCount; index++)
            AddRole(index, labels);

        var policy = new OptionButton
        {
            AccessibilityName = "Load mode"
        };

        policy.AddItem("Merge");
        policy.AddItem("Replace");
        panel.AddChild(policy);

        var categories = new GridContainer
        {
            Columns = 3
        };

        panel.AddChild(categories);
        PoseParts parts = PoseParts.All;

        foreach (PoseCategory category in PoseCategories)
        {
            var check = new CheckBox
            {
                Text = category.Title,
                ButtonPressed = true
            };

            categories.AddChild(check);
            check.Toggled += enabled => parts = enabled ? parts | category.Part : parts & ~category.Part;
        }

        var props = new CheckBox
        {
            Text = "Matching props",
            ButtonPressed = true
        };

        var camera = new CheckBox
        {
            Text = "Viewport camera",
            Disabled = shot is null
        };

        var light = new CheckBox
        {
            Text = "Main light direction",
            Disabled = direction is null
        };

        panel.AddChild(props);
        panel.AddChild(camera);
        panel.AddChild(light);

        var warning = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };

        panel.AddChild(warning);
        dialog.DialogHideOnOk = false;
        dialog.Confirmed += Apply;
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCenteredClamped(new Vector2I(490, 520));

        void AddRole(int index, string[] choices)
        {
            var row = new HBoxContainer();
            panel.AddChild(row);

            row.AddChild(new Label
            {
                Text = $"Pose {index + 1}"
            });

            var choice = new OptionButton
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                FitToLongestItem = false
            };

            row.AddChild(choice);
            roles[index] = choice;
            choice.AddItem("Skip");

            foreach (string label in choices)
                choice.AddItem(label);

            if (index < cast.Count)
            {
                assigned[index] = cast[index];
                choice.Select(index + 1);
            }

            choice.ItemSelected += SelectTarget;

            void SelectTarget(long selected)
            {
                SceneEntry? target = selected == 0 ? null : cast[(int)selected - 1];
                int other = target is null ? -1 : Array.IndexOf(assigned, target);

                if (other >= 0 && other != index)
                {
                    assigned[other] = assigned[index];
                    roles[other].Select(assigned[index] is { } old ? cast.IndexOf(old) + 1 : 0);
                }

                assigned[index] = target;
            }
        }

        void Apply()
        {
            try
            {
                ApplyAauScene(new SceneAssignments(source, assigned, new PoseSelection(parts, (PoseMode)policy.Selected))
                {
                    Props = props.ButtonPressed,
                    Camera = camera.ButtonPressed ? shot : null,
                    LightDirection = light.ButtonPressed ? direction : null
                });

                dialog.QueueFree();
            }
            catch (Exception error) when (IsFileError(error))
            {
                warning.Text = error.Message;
            }
        }
    }

    private void ApplyAauScene(SceneAssignments request)
    {
        var changes = new List<SceneEdit>();
        var missing = new List<string>();
        var models = new Dictionary<string, Queue<SceneEntry>>(StringComparer.OrdinalIgnoreCase);
        SceneEntry? sun = null;

        if (request.Props || request.LightDirection.HasValue)
            foreach (TreeItem row in DescendantRows(_treeRoot))
            {
                SceneEntry entry = _byId[RowId(row)];

                if (entry.Item is { Kind: PoserItemKind.Light, LightKind: PoserLightKind.Directional })
                    sun ??= entry;

                if (!request.Props || entry.Item.Kind != PoserItemKind.Object || entry.Visual is null)
                    continue;

                string model = Path.GetFileNameWithoutExtension(PoserObjectLoader.DisplayFileName(entry.Visual, entry.Item.Source));

                if (!models.TryGetValue(model, out Queue<SceneEntry>? instances))
                    models.Add(model, instances = new Queue<SceneEntry>());

                instances.Enqueue(entry);
            }

        if (request.Selection.Parts != PoseParts.None)
            foreach (AauPhotoPose.SceneCharacter character in request.Source.Characters())
            {
                if (request.Cast[character.Index] is not { Visual: PoserCharacter actor } entry)
                    continue;

                Performer? paused = PausedPlayer(entry);
                paused?.CaptureJoints();
                PoserPose pose = request.Selection.Apply(CapturePose(entry, paused), actor, character.ReadPose(true));

                PoserItem next = VisibleTransform(entry) with
                {
                    Pose = pose
                };

                changes.Add(new SceneEdit(entry.Row.GetIndex(), entry.Item, next));
            }

        if (request.Props)
            foreach (AauPhotoPose.Prop prop in request.Source.Props())
            {
                string name = Path.GetFileNameWithoutExtension(prop.Name);

                if (!models.TryGetValue(name, out Queue<SceneEntry>? candidates) || !candidates.TryDequeue(out SceneEntry? entry) || ApplyPropFrames(entry, prop) is not { } next)
                {
                    missing.Add(prop.Name);

                    continue;
                }

                changes.Add(new SceneEdit(entry.Row.GetIndex(), entry.Item, next));
            }

        if (request.LightDirection is { } direction)
        {
            PoserItem light = sun?.Item ??
                new PoserItem
                {
                    Kind = PoserItemKind.Light,
                    Name = "Directional light"
                };

            if (sun?.Pivot.GetParent() is Node3D parent)
                direction = parent.GlobalBasis.Inverse() * direction;

            Vector3 up = Math.Abs(direction.Normalized().Y) > .999f ? Vector3.Right : Vector3.Up;
            Vector3 rotation = Basis.LookingAt(direction, up).GetEuler() * (180 / Mathf.Pi);

            changes.Add(new SceneEdit(sun?.Row.GetIndex() ?? -1, sun?.Item, light with
            {
                Rotation = rotation
            }));
        }

        if (changes.Count != 0 || request.Camera.HasValue)
        {
            PoserPerformance? playback = _performance;

            if (_previewing && playback is not null)
            {
                ImmutableDictionary<Guid, PoserPerformerTracks> performers = playback.Performers;

                foreach (SceneEdit change in changes)
                {
                    if (change.Before is { } item && performers.TryGetValue(item.Id, out PoserPerformerTracks? tracks) && tracks.Enabled)
                        performers = performers.SetItem(item.Id, tracks with
                        {
                            Enabled = false
                        });
                }

                if (performers != playback.Performers)
                    playback = playback with
                    {
                        Performers = performers
                    };
            }

            var edit = new AauSceneEdit(changes, request.Camera.HasValue ? new AauPhotoPose.Shot(_editor.Transform, _editor.Fov) : null, request.Camera)
            {
                BeforePlayback = _performance,
                AfterPlayback = playback,
                Frame = _frame,
                Watching = _watchCamera
            };

            Record(edit);
            RestoreAauScene(edit, false);
        }

        if (missing.Count != 0)
            Notice($"Skipped {missing.Count} unmatched props or frames · {string.Join(", ", missing)}");
    }

    private static PoserItem? ApplyPropFrames(SceneEntry entry, AauPhotoPose.Prop prop)
    {
        PoserObjectParts frames = entry.Parts ??= PoserObjectParts.Index(entry.Visual!);
        var overrides = entry.Item.Parts.ToBuilder();
        var matched = false;

        for (var index = 0; index < frames.Count; index++)
        {
            if (!prop.Joints.TryGetValue(frames.Name(index), out Transform3D transform))
                continue;

            var part = PoserPart.FromOffset(transform, CollectionExtensions.GetValueOrDefault(entry.Item.Parts, index).Hidden);
            matched = true;

            if (part == PoserPart.Identity)
                overrides.Remove(index);
            else
                overrides[index] = part;
        }

        return matched
            ? entry.Item with
            {
                Parts = overrides.ToImmutable()
            }
            : null;
    }

    private void RestoreAauScene(AauSceneEdit edit, bool undo)
    {
        List<PoserItem>? stills = edit.BeforePlayback != edit.AfterPlayback ? new List<PoserItem>(edit.Changes.Count) : null;

        foreach (SceneEdit change in edit.Changes)
        {
            PoserItem? item = undo ? change.Before : change.After;

            if (item is null)
            {
                Remove(_byId[change.After!.Id]);
            }
            else if (_byId.TryGetValue(item.Id, out SceneEntry? entry))
            {
                if (stills is null)
                    UpdateEntry(entry, item);
                else
                    stills.Add(item);
            }
            else
            {
                Insert(item, change.Index);
            }
        }

        if (stills is not null)
        {
            if (_previewing && undo)
                _frame = edit.Frame;

            ApplyPerformance(undo ? edit.BeforePlayback : edit.AfterPlayback, stills: stills);
        }

        if ((undo ? edit.Previous : edit.Next) is { } shot)
        {
            _editor.Transform = shot.View;
            _editor.Fov = Mathf.Clamp(shot.Fov, PoserItem.MinimumFov, PoserItem.MaximumFov);
            WatchPerformance(undo && edit.Watching, true);
        }

        RefreshInspector();
        PresentGizmo();
    }

    private sealed record AauSceneEdit(List<SceneEdit> Changes, AauPhotoPose.Shot? Previous, AauPhotoPose.Shot? Next) : SceneEdit(-1, null, null)
    {
        internal PoserPerformance? BeforePlayback { get; init; }
        internal PoserPerformance? AfterPlayback { get; init; }
        internal bool Watching { get; init; }
        internal double Frame { get; init; }
    }

    private sealed record SceneAssignments(AauPhotoPose.Source Source, SceneEntry?[] Cast, PoseSelection Selection)
    {
        internal bool Props { get; init; }
        internal AauPhotoPose.Shot? Camera { get; init; }
        internal Vector3? LightDirection { get; init; }
    }
}