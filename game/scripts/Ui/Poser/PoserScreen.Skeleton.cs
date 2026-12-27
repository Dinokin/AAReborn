using AAReborn.Characters.Appearance;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Playback;
using AAReborn.Ui.Editors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly PhotoLimbIk _limbIk = new();
    private readonly PhotoJointMarkers _markerMap = new();

    private readonly Control _markers = new()
    {
        Name = "PhotoJointMarkers",
        MouseFilter = MouseFilterEnum.Ignore,
        Visible = false
    };

    private PoseParts _boneFilter = PoseParts.All;
    private string _boneQuery = "";

    private JointControls? _jointControls;
    private string? _mirrorBone;

    private bool _skeletonFolded;

    private PoserCharacter? PosingActor => _jointControls is not null && Inspected == _selected && Inspected?.Visual is PoserCharacter actor && actor.IsVisibleInTree() ? actor : null;

    private void BuildSkeleton(PoserCharacter actor, Performer? paused)
    {
        var fold = new FoldableContainer
        {
            Title = "Skeleton",
            Folded = _skeletonFolded
        };

        _properties.AddChild(fold);
        fold.FoldingChanged += folded => _skeletonFolded = folded;
        var panel = new VBoxContainer();
        fold.AddChild(panel);
        var filters = new HBoxContainer();
        panel.AddChild(filters);

        var search = new LineEdit
        {
            AccessibilityName = "Find bone",
            PlaceholderText = "Find bone",
            ClearButtonEnabled = true,
            Text = _boneQuery,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        search.AddThemeConstantOverride("minimum_character_width", 3);
        filters.AddChild(search);

        var category = new OptionButton
        {
            AccessibilityName = "Bone category"
        };

        filters.AddChild(category);
        category.AddItem("All bones", (int)PoseParts.All);

        foreach (PoseCategory group in PoseCategories)
        {
            if (group.Part is not (PoseParts.BasePose or PoseParts.Frame))
                category.AddItem(group.Title, (int)group.Part);
        }

        category.Select(category.GetItemIndex((int)_boneFilter));

        var list = new ItemList
        {
            AccessibilityName = "Skeleton bones",
            CustomMinimumSize = new Vector2(0, 140),
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        panel.AddChild(list);
        var locks = new HBoxContainer();
        panel.AddChild(locks);
        var selected = new HBoxContainer();
        _properties.AddChild(selected);

        var caption = new Label
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };

        caption.AddThemeColorOverride("font_color", EditorTheme.Accent);
        selected.AddChild(caption);

        var protect = new CheckBox
        {
            Text = "Lock",
            TooltipText = "Keep this adjustment during pose loads and blends. Manual edits and IK are still available."
        };

        selected.AddChild(protect);
        PoseBone[] bones = actor.Bones;
        var shown = new List<int>(bones.Length);
        HBoxContainer tools = EditorToolbar.ToolbarRow(_properties);

        var toolPicker = new OptionButton
        {
            AccessibilityName = "Bone tool",
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        tools.AddChild(toolPicker);
        toolPicker.AddItem("Move");
        toolPicker.AddItem("Rotate");
        toolPicker.AddItem("Scale");
        toolPicker.AddItem("IK");

        var mirror = new CheckBox
        {
            Text = "Mirror",
            ButtonPressed = actor.MirrorJoints
        };

        tools.AddChild(mirror);
        var row = new HBoxContainer();
        _properties.AddChild(row);
        var fields = new SpinBox[3];

        for (var axis = 0; axis < fields.Length; axis++)
            AddAxis(axis);

        var resets = new HBoxContainer();
        _properties.AddChild(resets);
        Button reset = Command(resets, "", ResetComponent);
        Command(resets, "Reset bone", ResetBone);

        var markers = new CheckBox
        {
            Text = "All markers",
            ButtonPressed = _markerMap.ShowAll
        };

        panel.AddChild(markers);
        Button lockShown = null!, unlockShown = null!;
        lockShown = Command(locks, "Lock results", () => LockResults(true));
        unlockShown = Command(locks, "Unlock results", () => LockResults(false));
        toolPicker.ItemSelected += index => SelectJoint(actor.SelectedJoint, (PoseTool)index);

        markers.Toggled += ToggleMarkers;
        search.TextChanged += Search;
        category.ItemSelected += Filter;
        list.ItemSelected += SelectBone;
        protect.Toggled += LockBone;
        mirror.Toggled += ToggleMirror;
        _jointControls = new JointControls(Pick, Refresh, paused is null ? null : new Dictionary<string, Transform3D>(actor.Adjustments, StringComparer.Ordinal));
        Populate();
        SelectJoint(actor.Rig.FindBone(actor.SelectedJoint) < 0 ? bones[0].Id : actor.SelectedJoint, actor.JointTool);

        void AddAxis(int axis)
        {
            var field = new SpinBox
            {
                AllowGreater = true,
                AllowLesser = true,
                Step = 0.001,
                Format = $"{"XYZ"[axis]} %s",
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            field.GetLineEdit().AddThemeConstantOverride("minimum_character_width", 2);
            fields[axis] = field;
            row.AddChild(field);
            field.ValueChanged += Change;

            void Change(double amount)
            {
                Vector3 vector = JointVector(actor);
                vector[axis] = actor.JointTool == PoseTool.Rotate ? Mathf.DegToRad((float)amount) : (float)amount;
                ChangeJointVector(actor, vector);
                SaveJointChanges(actor);
            }
        }

        void ToggleMarkers(bool enabled)
        {
            _markerMap.SetShowAll(enabled);
            _markers.QueueRedraw();
        }

        void ToggleMirror(bool enabled)
        {
            actor.MirrorJoints = enabled;
            SelectJoint(actor.SelectedJoint, actor.JointTool);
        }

        void Search(string query)
        {
            _boneQuery = query;
            Populate();
        }

        void Filter(long index)
        {
            _boneFilter = (PoseParts)category.GetItemId((int)index);
            Populate();
        }

        void Populate()
        {
            list.Clear();
            shown.Clear();
            IReadOnlySet<string> locked = CurrentItem.Pose.LockedBones;
            var protectedCount = 0;

            for (var index = 0; index < bones.Length; index++)
            {
                ref readonly PoseBone bone = ref bones[index];

                if ((bone.Parts & _boneFilter) == 0 || !MatchesBone(bone, _boneQuery))
                    continue;

                shown.Add(index);
                bool isLocked = locked.Contains(bone.Id);
                int item = list.AddItem(isLocked ? $"{bone.Label}  ·  Locked" : bone.Label);
                list.SetItemTooltip(item, bone.Id);

                if (isLocked)
                    protectedCount++;

                if (bone.Id == actor.SelectedJoint)
                {
                    list.Select(item);
                    list.EnsureCurrentIsVisible();
                }
            }

            lockShown.Disabled = protectedCount == shown.Count;
            unlockShown.Disabled = protectedCount == 0;
        }

        void LockBone(bool enabled)
        {
            var locked = new HashSet<string>(CurrentItem.Pose.LockedBones, StringComparer.Ordinal);
            SetLocked(locked, actor.SelectedJoint, enabled);
            SaveLocks(locked);
        }

        void LockResults(bool enabled)
        {
            var locked = new HashSet<string>(CurrentItem.Pose.LockedBones, StringComparer.Ordinal);

            foreach (int index in shown)
                SetLocked(locked, bones[index].Id, enabled);

            SaveLocks(locked);
        }

        static void SetLocked(HashSet<string> locked, string id, bool enabled)
        {
            if (enabled)
                locked.Add(id);
            else
                locked.Remove(id);
        }

        void SaveLocks(HashSet<string> locked)
        {
            SetCharacterPose(CurrentItem.Pose with
            {
                LockedBones = locked
            });

            protect.SetPressedNoSignal(locked.Contains(actor.SelectedJoint));
            Populate();
        }

        void SelectBone(long item)
        {
            SelectJoint(bones[shown[(int)item]].Id, actor.JointTool);
        }

        void Pick(string id, PoseTool tool)
        {
            bool sameBone = actor.SelectedJoint == id;
            SelectJoint(id, tool);

            if (sameBone)
                return;

            int item = shown.IndexOf(actor.Rig.FindBone(id));

            if (item >= 0)
            {
                list.Select(item);
                list.EnsureCurrentIsVisible();

                return;
            }

            _boneFilter = PoseParts.All;
            category.Select(0);
            _boneQuery = "";
            search.Text = "";
            Populate();
        }

        void SelectJoint(string id, PoseTool tool)
        {
            actor.SelectedJoint = id;
            actor.JointTool = tool;
            caption.Text = bones[actor.Rig.FindBone(id)].Label;
            caption.TooltipText = id;
            protect.SetPressedNoSignal(CurrentItem.Pose.LockedBones.Contains(id));
            string? opposite = null;

            foreach (ref readonly PoseBone bone in bones.AsSpan())
            {
                if (ModelFrameNames.AreOppositeNames(id, bone.Id))
                {
                    opposite = bone.Id;

                    break;
                }
            }

            mirror.Disabled = opposite is null;
            _mirrorBone = actor.MirrorJoints ? opposite : null;

            toolPicker.Select((int)tool);
            RefreshRail();

            row.Visible = tool != PoseTool.Ik;

            reset.Text = tool switch
            {
                PoseTool.Move => "Reset position",
                PoseTool.Rotate => "Reset rotation",
                PoseTool.Scale => "Reset scale",
                PoseTool.Ik => "Reset IK chain",
                _ => throw new ArgumentOutOfRangeException(nameof(tool))
            };

            reset.TooltipText = reset.AccessibilityName = reset.Text;

            for (var axis = 0; axis < fields.Length; axis++)
                fields[axis].AccessibilityName = $"{tool} {"XYZ"[axis]}";

            Refresh();
            PresentGizmo();
        }

        void Refresh()
        {
            if (actor.JointTool == PoseTool.Ik)
                return;

            Vector3 vector = JointVector(actor);

            if (actor.JointTool == PoseTool.Rotate)
                vector *= 180f / Mathf.Pi;

            for (var axis = 0; axis < fields.Length; axis++)
                fields[axis].SetValueNoSignal(vector[axis]);
        }

        void ResetComponent()
        {
            if (actor.JointTool == PoseTool.Ik)
                PhotoLimbIk.Reset(actor.Rig, actor.Adjustments, actor.SelectedJoint, _mirrorBone);
            else
                ChangeJointVector(actor, actor.JointTool == PoseTool.Scale ? Vector3.One : Vector3.Zero);

            SaveJointChanges(actor);
        }

        void ResetBone()
        {
            actor.Adjustments.Remove(actor.SelectedJoint);

            if (_mirrorBone is not null)
                actor.Adjustments.Remove(_mirrorBone);

            SaveJointChanges(actor);
        }
    }

    private static Transform3D JointAdjustment(PoserCharacter actor) => actor.Adjustments.GetValueOrDefault(actor.SelectedJoint, Transform3D.Identity);

    private static Vector3 JointVector(PoserCharacter actor)
    {
        Transform3D local = JointAdjustment(actor);

        return actor.JointTool switch
        {
            PoseTool.Move => local.Origin,
            PoseTool.Rotate => local.Basis.Orthonormalized().GetEuler(),
            PoseTool.Scale => local.Basis.Scale,
            PoseTool.Ik => throw new InvalidOperationException("IK uses a viewport target."),
            _ => throw new ArgumentOutOfRangeException()
        };
    }

    private void ChangeJointVector(PoserCharacter actor, Vector3 vector)
    {
        if (actor.JointTool == PoseTool.Rotate)
        {
            NativeAnimation.RotatePhoto(actor.Adjustments, actor.SelectedJoint, _mirrorBone, vector);

            return;
        }

        SetJoint(actor.SelectedJoint, vector);

        if (_mirrorBone is not null)
        {
            if (actor.JointTool == PoseTool.Move)
                vector.X = -vector.X;

            SetJoint(_mirrorBone, vector);
        }

        void SetJoint(string id, Vector3 components)
        {
            Transform3D local = actor.Adjustments.GetValueOrDefault(id, Transform3D.Identity);

            if (actor.JointTool == PoseTool.Move)
                local.Origin = components;
            else
                local.Basis = new Basis(local.Basis.GetRotationQuaternion()).ScaledLocal(LimitScale(components, local.Basis.Scale));

            actor.Adjustments[id] = local;
        }
    }

    private void SaveJointChanges(PoserCharacter actor)
    {
        IReadOnlyDictionary<string, Transform3D> previous = _jointControls?.PausedJoints ?? CurrentItem.Pose.Joints;

        if (!SameJoints(actor.Adjustments, previous))
        {
            if (PausedPlayer(Inspected!) is { } paused)
                KeepPausedPose(Inspected!, paused.PausedFace(), paused.CaptureFace());
            else
                SetCharacterPose(CurrentItem.Pose with
                {
                    Joints = new Dictionary<string, Transform3D>(actor.Adjustments, StringComparer.Ordinal)
                });
        }

        _jointControls?.Refresh();
    }

    private static bool SameJoints(Dictionary<string, Transform3D> edited, IReadOnlyDictionary<string, Transform3D> original)
    {
        foreach ((string id, Transform3D local) in edited)
        {
            if (!local.IsEqualApprox(original.GetValueOrDefault(id, Transform3D.Identity)))
                return false;
        }

        foreach ((string id, Transform3D local) in original)
        {
            if (!edited.ContainsKey(id) && !local.IsEqualApprox(Transform3D.Identity))
                return false;
        }

        return true;
    }

    private static bool MatchesBone(in PoseBone bone, string query) => query.Length == 0 || bone.Label.Contains(query, StringComparison.OrdinalIgnoreCase) || bone.Id.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static int PopulateBoneList(ItemList list, PoseBone[] bones, string query, string selected)
    {
        list.Clear();
        int selectedRow = -1;

        for (var index = 0; index < bones.Length; index++)
        {
            ref readonly PoseBone bone = ref bones[index];

            if (!MatchesBone(bone, query))
                continue;

            int row = list.AddItem(bone.Label);
            list.SetItemMetadata(row, index);
            list.SetItemTooltip(row, bone.Id);

            if (bone.Id == selected)
            {
                list.Select(row);
                selectedRow = row;
            }
        }

        list.EnsureCurrentIsVisible();

        return selectedRow;
    }

    private sealed record JointControls(Action<string, PoseTool> Pick, Action Refresh, IReadOnlyDictionary<string, Transform3D>? PausedJoints);
}