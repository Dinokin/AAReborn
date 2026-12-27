using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.HighDetail;
using Godot;
using static AAReborn.Ui.Editors.EditorTheme;
using static AAReborn.Ui.Editors.EditorToolbar;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private bool _mirrorShot;
    private string _shotJoint = "a01_J_Neck_03";
    private ModelRuleTool _shotJointTool = ModelRuleTool.Rotate;

    private void BuildPhotoPose(VBoxContainer page)
    {
        BuildPoseActions(page);
        Node scroll = page.GetParent();
        int poseTab = scroll.GetIndex();
        TabContainer tabs = scroll.GetParent<TabContainer>();

        var bones = new OptionButton
        {
            AccessibilityName = "Pose joint",
            FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        page.AddChild(bones);

        var names = new List<CharacterPreview.PhotoJointChoice>();

        if (!PopulateJoints())
            return;

        var options = new HBoxContainer();
        page.AddChild(options);

        var mirror = new CheckBox
        {
            Text = "Mirror joints",
            ButtonPressed = _mirrorShot
        };

        options.AddChild(mirror);

        var showAll = new CheckBox
        {
            Text = "Display all bones",
            ButtonPressed = _preview.JointMarkers.ShowAll
        };

        options.AddChild(showAll);

        var fields = new SpinBox[3];

        for (var axis = 0; axis < fields.Length; axis++)
        {
            var field = new SpinBox
            {
                MinValue = -180,
                MaxValue = 180,
                Step = 1,
                Format = "%s °",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                AccessibilityName = $"Rotate {"XYZ"[axis]}"
            };

            PhotoRow(page, field.AccessibilityName).AddChild(field);
            fields[axis] = field;
            field.ValueChanged += Rotate;
        }

        Button reset = PhotoAction(page, "Reset joint", ResetSelection);
        Label help = Text(page, OS.HasFeature("android") ? "Tap a joint for FK. Double-tap it for IK, then drag an arrow." : "Click a joint for FK. Right-click it for IK, then drag an arrow.");
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        bones.ItemSelected += i => SelectJoint(names[(int)i].Bone, _shotJointTool);
        mirror.Toggled += ToggleMirror;
        showAll.Toggled += ToggleAllBones;
        _preview.PhotoBonePicked += SelectJoint;
        _preview.PhotoRotationChanged += ShowRotation;
        tabs.TabChanged += OnTab;
        page.TreeExiting += Disconnect;
        SelectJoint(_shotJoint, _shotJointTool);

        void OnTab(long tab)
        {
            if (tab == poseTab)
                SelectJoint(_shotJoint, _shotJointTool);
            else
                _preview.SelectPhotoBone(null);
        }

        void Disconnect()
        {
            _preview.PhotoBonePicked -= SelectJoint;
            _preview.PhotoRotationChanged -= ShowRotation;
            tabs.TabChanged -= OnTab;
        }

        bool PopulateJoints()
        {
            bones.Clear();

            if (!_preview.CollectPhotoJoints(names, _shotJoint))
                return false;

            names.Sort(static (left, right) => string.CompareOrdinal(left.Label, right.Label));

            foreach (CharacterPreview.PhotoJointChoice joint in names)
                bones.AddItem(joint.Label);

            return true;
        }

        void ToggleAllBones(bool enabled)
        {
            _preview.JointMarkers.SetShowAll(enabled);
            PopulateJoints();
            SelectJoint(_shotJoint, _shotJointTool);
        }

        void ToggleMirror(bool enabled)
        {
            _mirrorShot = enabled;
            SelectJoint(_shotJoint, _shotJointTool);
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

            _shotJoint = names[index].Bone;
            _shotJointTool = tool;
            bones.Select(index);
            reset.Text = tool == ModelRuleTool.Move ? "Reset IK chain" : "Reset joint";

            foreach (SpinBox field in fields)
                field.GetParent<Control>().Visible = tool == ModelRuleTool.Rotate;

            string? opposite = names.Find(item => CreatorModelSymmetry.AreOppositeNames(_shotJoint, item.Bone)).Bone;
            mirror.Disabled = opposite is null;
            _preview.SelectPhotoBone(tabs.CurrentTab == poseTab ? _shotJoint : null, _shotJointTool);
            _preview.PhotoMirrorBone = _mirrorShot ? opposite : null;
            ShowRotation();
        }

        void ShowRotation()
        {
            Vector3 rotation = _preview.PhotoJoints.GetValueOrDefault(_shotJoint, Transform3D.Identity).Basis.GetEuler() * (180f / Mathf.Pi);

            for (var i = 0; i < fields.Length; i++)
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
}