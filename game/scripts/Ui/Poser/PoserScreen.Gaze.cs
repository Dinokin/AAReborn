using AAReborn.Poser;
using AAReborn.Rendering.Poser.Actors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private void EditFaceOptions(SceneEntry entry, PoserFaceOptions options)
    {
        EditItem(entry.Item with
        {
            FaceOptions = options
        });
    }

    private void EmoteControls(SceneEntry entry, PoserCharacter actor)
    {
        ToggleField("Hide Irises", entry.Item.FaceOptions.HideIrises, HideIrises);
        ToggleField("Hide Eyelids and Lashes", entry.Item.FaceOptions.HideEyelids, HideEyelids);

        if (actor.Emotes.Count != 0 || !entry.Item.FaceOptions.Emotes.IsEmpty)
            VisibilityPicker("Emotes", actor.Emotes.Keys, new VisibilityActions(entry.Item.FaceOptions.Emotes.Contains, ShowEmote, HideAll));

        void HideIrises(bool hidden)
        {
            EditFaceOptions(entry, entry.Item.FaceOptions with
            {
                HideIrises = hidden
            });
        }

        void HideEyelids(bool hidden)
        {
            EditFaceOptions(entry, entry.Item.FaceOptions with
            {
                HideEyelids = hidden
            });
        }

        void ShowEmote(string name, bool visible)
        {
            PoserFaceOptions options = entry.Item.FaceOptions;

            EditFaceOptions(entry, options with
            {
                Emotes = visible ? options.Emotes.Add(name) : options.Emotes.Remove(name)
            });
        }

        void HideAll()
        {
            PoserFaceOptions options = entry.Item.FaceOptions;

            EditFaceOptions(entry, options with
            {
                Emotes = options.Emotes.Clear()
            });

            RefreshInspector();
        }
    }

    private static OptionButton TargetPicker(Container panel, string title)
    {
        var picker = new OptionButton
        {
            AccessibilityName = title,
            FitToLongestItem = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        panel.AddChild(picker);

        return picker;
    }

    private void GazeControls(SceneEntry entry)
    {
        SectionTitle("Gaze");
        PoserFaceOptions options = entry.Item.FaceOptions;
        OptionButton modes = TargetPicker(_properties, "Gaze mode");

        foreach (PoserGazeMode mode in Enum.GetValues<PoserGazeMode>())
            modes.AddItem(mode.ToString(), (int)mode);

        modes.Select((int)options.Gaze);
        modes.ItemSelected += ChangeMode;

        if (PoserFaceOptions.TargetKind(options.Gaze) is not { } kind)
            return;

        OptionButton targets = TargetPicker(_properties, "Gaze target");
        targets.AddItem("Choose target…");
        List<SceneEntry> choices = [];

        foreach (SceneEntry candidate in _scene.Items.Values)
        {
            if (candidate.Item.Kind != kind || candidate.Visual is null || (candidate == entry && options.Gaze == PoserGazeMode.Character))
                continue;

            choices.Add(candidate);
            targets.AddItem(candidate.Item.Name);

            if (candidate.Item.Id == options.Target)
                targets.Select(choices.Count);
        }

        targets.ItemSelected += ChangeTarget;

        if (targets.Selected == 0)
        {
            Wrapped("Using manual gaze until a target is available.");

            return;
        }

        if (options.Gaze != PoserGazeMode.Bone)
            return;

        PoseBone[] bones = ((PoserCharacter)choices[targets.Selected - 1].Visual!).Bones;
        LineEdit search = FrameSearch(_properties, "Find gaze bone");
        ItemList list = FrameList(_properties, "Gaze bone");
        search.TextChanged += Populate;
        list.ItemSelected += ChooseBone;
        Populate("");

        void ChangeMode(long index)
        {
            EditFaceOptions(entry, entry.Item.FaceOptions with
            {
                Gaze = (PoserGazeMode)index,
                Target = Guid.Empty,
                Bone = ""
            });

            RefreshInspector();
        }

        void ChangeTarget(long index)
        {
            SceneEntry? selected = index == 0 ? null : choices[(int)index - 1];
            string bone = options.Gaze == PoserGazeMode.Bone && selected?.Visual is PoserCharacter actor ? actor.SelectedJoint : "";

            EditFaceOptions(entry, entry.Item.FaceOptions with
            {
                Target = selected?.Item.Id ?? Guid.Empty,
                Bone = bone
            });

            RefreshInspector();
        }

        void Populate(string query)
        {
            list.Clear();

            for (var index = 0; index < bones.Length; index++)
            {
                ref readonly PoseBone bone = ref bones[index];

                if (query.Length != 0 && !bone.Label.Contains(query, StringComparison.OrdinalIgnoreCase) && !bone.Id.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                int row = list.AddItem(bone.Label);
                list.SetItemMetadata(row, index);
                list.SetItemTooltip(row, bone.Id);

                if (bone.Id == entry.Item.FaceOptions.Bone)
                    list.Select(row);
            }

            list.EnsureCurrentIsVisible();
        }

        void ChooseBone(long row)
        {
            EditFaceOptions(entry, entry.Item.FaceOptions with
            {
                Bone = bones[list.GetItemMetadata((int)row).AsInt32()].Id
            });
        }
    }

    private void SnapControls(PoserCharacter actor)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        OptionButton picker = TargetPicker(row, "Camera to snap");
        picker.AddItem("Viewport");
        List<SceneEntry> cameras = [];

        foreach (SceneEntry candidate in _scene.Items.Values)
        {
            if (candidate.Item.Kind != PoserItemKind.Camera)
                continue;

            cameras.Add(candidate);
            picker.AddItem(candidate.Item.Name);
        }

        Command(row, "Snap to bone", Snap);

        void Snap()
        {
            SnapToBone(actor, picker.Selected == 0 ? null : cameras[picker.Selected - 1]);
        }
    }

    private void SnapToBone(PoserCharacter actor, SceneEntry? camera)
    {
        if (actor.BoneTransform(actor.SelectedJoint) is not { } joint)
            return;

        const float halfHeight = 1.5f;
        float fov = camera?.Item.Fov ?? _editor.Fov;
        Basis axes = (camera?.Pivot.GlobalBasis ?? _editor.GlobalBasis).Orthonormalized();
        Vector3 position = joint.Origin + axes.Z * (halfHeight / Mathf.Tan(Mathf.DegToRad(fov) / 2));

        if (camera is null)
        {
            if (_watchCamera)
                WatchPerformance(false);

            _editor.GlobalPosition = position;
            PresentGizmo();
        }
        else
        {
            Vector3 local = camera.Pivot.GetParent() is Node3D parent ? parent.ToLocal(position) : position;

            EditItem(camera.Item with
            {
                Position = local
            });
        }
    }
}