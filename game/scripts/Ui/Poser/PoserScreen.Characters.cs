using AAReborn.Formats.AA2U;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Cards;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private CardSheet? _characterSheet;

    private void OpenCharacterBrowser(Guid parent)
    {
        CharacterCardBrowser.Open(OpenCharacterSheet, AddCharacter);

        void AddCharacter(CharacterCard card)
        {
            string name = $"{card.Member.Family} {card.Member.Given}".Trim();
            var item = new PoserItem { ParentId = parent, Kind = PoserItemKind.Character, Source = card.Path, Name = name.Length == 0 ? Path.GetFileNameWithoutExtension(card.Path) : name };
            AddItem(item, BuildCharacter(item));
        }
    }

    private CardSheet OpenCharacterSheet(string title, Vector2I minimumSize)
    {
        _characterSheet = CharacterCardBrowser.OpenSheet(this, new(title, minimumSize), () => _characterSheet = null);
        return _characterSheet;
    }

    private void RelinkCharacter()
    {
        EndInteraction();
        var entry = _selected!;
        CharacterCardBrowser.Open(OpenCharacterSheet, ReplaceCard);

        void ReplaceCard(CharacterCard card)
        {
            var item = entry.Item with { Source = card.Path };
            var actor = BuildCharacter(item);
            if (entry.Item != item)
                Record(new(entry.Row.GetIndex(), entry.Item, item));
            UpdateEntry(entry, item, actor);
            Select(entry);
        }
    }

    private static Node3D BuildCharacter(PoserItem item)
    {
        var document = CreatorCardFile.LoadForEditor(item.Source);
        return PoserCharacter.Create(document.ToMember(Path.GetFileName(item.Source)), item.Pose);
    }

    private static void ApplyCharacter(Node3D root, PoserItem item)
    {
        ((PoserCharacter)root).Apply(item.Pose);
    }

    private PhotoJointControls? _jointControls;
    private string? _mirrorBone;
    private readonly PhotoLimbIk _limbIk = new();
    private readonly PhotoJointMarkers _markerMap = new();
    private readonly Control _markers = new() { Name = "PhotoJointMarkers", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
    private PoserCharacter? PosingActor => _jointControls is not null && _selected?.Visual is PoserCharacter actor && actor.IsVisibleInTree() ? actor : null;

    private void CharacterInspector(PoserCharacter actor)
    {
        var pose = CurrentItem.Pose;
        if (_characterTab == CharacterTab.Face)
        {
            PhotoCharacterControls.BuildFace(_properties, pose.Face, ChangeFace);
            return;
        }

        var actions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        _properties.AddChild(actions);
        CreatorScreen.PhotoAction(actions, "Load pose…", ChoosePose);
        CreatorScreen.PhotoAction(actions, "Save pose…", ChoosePoseDestination);
        Button physics = null!;
        physics = CreatorScreen.PhotoAction(actions, pose.PhysicsPaused ? "Resume physics" : "Pause physics", TogglePhysics);
        _jointControls = new()
        {
            Skeleton = actor.Rig,
            Bone = actor.SelectedJoint,
            Tool = actor.JointTool,
            Mirror = actor.MirrorJoints,
            Selected = ChangeJoint,
            Adjustment = Adjustment,
            Rotate = Rotate,
            ResetLimb = ResetLimb
        };
        PhotoCharacterControls.BuildPose(_properties, _jointControls);
        Number("Base pose", pose.Clip, new(0, actor.LastClip, 1), ChangeClip);
        var range = actor.FrameRange(pose.Clip);
        Number("Still frame", pose.Frame, new(range.X, range.Y, .1), ChangeFrame);

        void ChangeFace(PhotoFaceSettings face)
        {
            SetCharacterPose(CurrentItem.Pose with { Face = face });
        }

        void ChangeFrame(double frame)
        {
            SetCharacterPose(CurrentItem.Pose with { Frame = (float)frame });
        }

        void ChangeClip(double clip)
        {
            SetCharacterPose(CurrentItem.Pose with { Clip = (int)clip, Frame = actor.FrameRange((int)clip).X });
            RefreshInspector();
        }

        void ChangeJoint(string? opposite)
        {
            actor.SelectedJoint = _jointControls!.Bone;
            actor.JointTool = _jointControls.Tool;
            actor.MirrorJoints = _jointControls.Mirror;
            _mirrorBone = opposite;
            PresentGizmo();
        }

        Transform3D Adjustment()
        {
            return actor.Adjustments.GetValueOrDefault(actor.SelectedJoint, Transform3D.Identity);
        }

        void Rotate(Vector3 radians)
        {
            CharacterPreview.RotateJoint(actor.Adjustments, actor.SelectedJoint, _mirrorBone, radians);
            SaveJointChanges(actor);
        }

        void ResetLimb()
        {
            PhotoLimbIk.Reset(actor.Adjustments, actor.SelectedJoint, _mirrorBone);
            SaveJointChanges(actor);
        }

        void TogglePhysics()
        {
            SetCharacterPose(CurrentItem.Pose with { PhysicsPaused = !CurrentItem.Pose.PhysicsPaused });
            physics.Text = CurrentItem.Pose.PhysicsPaused ? "Resume physics" : "Pause physics";
        }
    }

    private void SetCharacterPose(PoserPose pose)
    {
        EditItem(CurrentItem with { Pose = pose });
    }

    private void SaveJointChanges(PoserCharacter actor)
    {
        SetCharacterPose(CurrentItem.Pose with { Joints = new Dictionary<string, Transform3D>(actor.Adjustments, StringComparer.Ordinal) });
        _jointControls?.Refresh?.Invoke();
    }

    private void ChoosePose()
    {
        PickFile("Load pose", ["*.pose,*.scene,*.png ; AA2U poses and scenes ; image/png,application/json,application/octet-stream"], LoadCharacterPose);
    }

    private void ChoosePoseDestination()
    {
        PickFile("Save pose", ["*.pose ; Pose"], SaveCharacterPose, FileDialog.FileModeEnum.SaveFile);
    }

    private void SaveCharacterPose(string path)
    {
        var pose = CurrentItem.Pose;
        new AauPhotoPose(pose.Clip, pose.Frame, new(pose.Joints, StringComparer.Ordinal), pose.Face.ToPose())
            .Save(path.EndsWith(".pose", StringComparison.OrdinalIgnoreCase) ? path : path + ".pose");
    }

    private void LoadCharacterPose(string path)
    {
        var source = AauPhotoPose.ReadSource(path);
        if (source.Count == 1)
        {
            Apply(source.ReadCharacter(0));
            return;
        }

        var sheet = CharacterCardBrowser.OpenSheet(this, new("Choose a character pose", new(320, 0)), () => _characterSheet = null);
        _characterSheet = sheet;
        var picker = new OptionButton { AccessibilityName = "Scene character", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        sheet.Content.AddChild(picker);
        for (int index = 0; index < source.Count; index++)
            picker.AddItem($"Character {index + 1}");
        CreatorScreen.DialogAction(sheet, "Load pose").Pressed += LoadSelected;

        void LoadSelected()
        {
            try
            {
                Apply(source.ReadCharacter(picker.Selected));
                sheet.Close();
            }
            catch (Exception error) when (IsFileError(error))
            {
                sheet.ShowError(error.Message);
            }
        }

        void Apply(AauPhotoPose imported)
        {
            var actor = (PoserCharacter)_selected!.Visual!;
            int clip = imported.Clip ?? CurrentItem.Pose.Clip;
            if ((uint)clip > (uint)actor.LastClip)
                throw new InvalidDataException("This pose uses a base animation unavailable on this character.");
            var range = actor.FrameRange(clip);
            var joints = new Dictionary<string, Transform3D>(imported.Joints.Count, StringComparer.Ordinal);
            foreach (var (bone, transform) in imported.Joints)
                if (actor.Rig.FindBone(bone) >= 0)
                    joints.Add(bone, transform);
            SetCharacterPose(CurrentItem.Pose with
            {
                Clip = clip,
                Frame = Mathf.Clamp(imported.Frame ?? range.X, range.X, range.Y),
                Joints = joints,
                Face = CurrentItem.Pose.Face.FromPose(imported.Face)
            });
            RefreshInspector();
        }
    }
}
