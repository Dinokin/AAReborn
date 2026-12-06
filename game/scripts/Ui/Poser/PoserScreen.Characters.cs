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
        CharacterCardBrowser.Open(OpenSheet, AddCharacter);

        CardSheet OpenSheet(string title, Vector2I minimumSize)
        {
            _characterSheet = CharacterCardBrowser.OpenSheet(this, new(title, minimumSize), () => _characterSheet = null);
            return _characterSheet;
        }

        void AddCharacter(CharacterCard card)
        {
            string name = $"{card.Member.Family} {card.Member.Given}".Trim();
            var item = new PoserItem { ParentId = parent, Kind = PoserItemKind.Character, Source = card.Path, Name = name.Length == 0 ? Path.GetFileNameWithoutExtension(card.Path) : name };
            AddItem(item, BuildCharacter(item));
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

    private void CharacterInspector(PoserItem item)
    {
        var actor = (PoserCharacter)VisualFor(item.Id)!;
        Number("Base pose", item.Pose.Clip, new(0, actor.LastClip, 1), ChangeClip);
        var range = actor.FrameRange(item.Pose.Clip);
        Number("Still frame", Mathf.Clamp(item.Pose.Frame, range.X, range.Y), new(range.X, range.Y, 0.1), ChangeFrame);
        if (actor.Joints.Count > 0)
        {
            var joint = PosePicker("Joint");
            int selected = 0;
            for (int index = 0; index < actor.Joints.Count; index++)
            {
                var choice = actor.Joints[index];
                joint.AddItem(choice.Label);
                if (actor.SelectedJoint == choice.Bone)
                    selected = index;
            }
            joint.Select(selected);
            actor.SelectedJoint = actor.Joints[selected].Bone;
            joint.ItemSelected += SelectJoint;
            var rotation = item.Pose.JointDegrees.GetValueOrDefault(actor.SelectedJoint);
            for (int axis = 0; axis < 3; axis++)
            {
                int component = axis;
                Number($"Joint rotation {"XYZ"[axis]}", rotation[axis], new(-180, 180, 1), ChangeAxis);

                void ChangeAxis(double amount)
                {
                    var pose = CurrentItem.Pose;
                    var jointRotation = pose.JointDegrees.GetValueOrDefault(actor.SelectedJoint);
                    jointRotation[component] = (float)amount;
                    var joints = new Dictionary<string, Vector3>(pose.JointDegrees, StringComparer.Ordinal);
                    if (jointRotation == Vector3.Zero)
                        joints.Remove(actor.SelectedJoint);
                    else
                        joints[actor.SelectedJoint] = jointRotation;
                    SetPose(pose with { JointDegrees = joints });
                }
            }
        }

        AddExpression("Eye expression", PhotoExpression.EyeExpressions, item.Pose.Eyes, SetEyes);
        Number("Brow expression", item.Pose.Brow, new(0, PhotoExpression.BrowExpressionCount - 1, 1), SetBrow);
        AddExpression("Mouth expression", PhotoExpression.MouthExpressions, item.Pose.Mouth, SetMouth);
        Number("Horizontal gaze", item.Pose.GazeDegrees.X, new(-PhotoExpression.GazeLimitDegrees.X, PhotoExpression.GazeLimitDegrees.X, 0.1), SetYaw);
        Number("Vertical gaze", item.Pose.GazeDegrees.Y, new(-PhotoExpression.GazeLimitDegrees.Y, PhotoExpression.GazeLimitDegrees.Y, 0.1), SetPitch);

        void SetPose(PoserPose pose)
        {
            EditItem(CurrentItem with { Pose = pose });
        }

        void ChangeClip(double amount)
        {
            int clip = (int)amount;
            SetPose(CurrentItem.Pose with { Clip = clip, Frame = actor.FrameRange(clip).X });
            RefreshInspector();
        }

        void ChangeFrame(double frame)
        {
            SetPose(CurrentItem.Pose with { Frame = (float)frame });
        }

        void SelectJoint(long index)
        {
            actor.SelectedJoint = actor.Joints[(int)index].Bone;
            RefreshInspector();
        }

        void SetEyes(long expression)
        {
            SetPose(CurrentItem.Pose with { Eyes = (int)expression });
        }

        void SetBrow(double expression)
        {
            SetPose(CurrentItem.Pose with { Brow = (int)expression });
        }

        void SetMouth(long expression)
        {
            SetPose(CurrentItem.Pose with { Mouth = (int)expression });
        }

        void SetYaw(double degrees)
        {
            var pose = CurrentItem.Pose;
            SetPose(pose with { GazeDegrees = pose.GazeDegrees with { X = (float)degrees } });
        }

        void SetPitch(double degrees)
        {
            var pose = CurrentItem.Pose;
            SetPose(pose with { GazeDegrees = pose.GazeDegrees with { Y = (float)degrees } });
        }
    }

    private OptionButton PosePicker(string label)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        row.AddChild(new Label { Text = label });
        var picker = new OptionButton { AccessibilityName = label, FitToLongestItem = false, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new(0, CreatorScreen.CreatorControlHeight) };
        row.AddChild(picker);

        return picker;
    }

    private void AddExpression(string label, PhotoExpression[] choices, int selected, OptionButton.ItemSelectedEventHandler change)
    {
        var picker = PosePicker(label);
        foreach (var choice in choices)
            picker.AddItem(choice.Caption);
        picker.Select(selected);
        picker.ItemSelected += change;
    }
}
