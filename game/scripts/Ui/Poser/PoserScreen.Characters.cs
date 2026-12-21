using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Cards;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const int CreatorLightingProfile = 0;
    private readonly PhotoLimbIk _limbIk = new();
    private readonly PhotoJointMarkers _markerMap = new();

    private readonly Control _markers = new()
    {
        Name = "PhotoJointMarkers",
        MouseFilter = MouseFilterEnum.Ignore,
        Visible = false
    };

    private CharacterLightingBinding? _characterLighting;
    private CardSheet? _characterSheet;

    private PhotoJointControls? _jointControls;
    private string? _mirrorBone;
    private PoserCharacter? PosingActor => _jointControls is not null && _selected?.Visual is PoserCharacter actor && actor.IsVisibleInTree() ? actor : null;

    private void OpenCharacterBrowser(Guid parent)
    {
        CharacterCardBrowser.Open(OpenCharacterSheet, AddCharacter);

        void AddCharacter(CharacterCard card)
        {
            string name = $"{card.Member.Family} {card.Member.Given}".Trim();

            var item = new PoserItem
            {
                ParentId = parent,
                Kind = PoserItemKind.Character,
                Source = card.Path,
                Name = name.Length == 0 ? Path.GetFileNameWithoutExtension(card.Path) : name
            };

            AddItem(item, BuildCharacter(item));
        }
    }

    private CardSheet OpenCharacterSheet(string title, Vector2I minimumSize)
    {
        _characterSheet = CharacterCardBrowser.OpenSheet(this, new CharacterCardBrowser.SheetOptions(title, minimumSize), () => _characterSheet = null);

        return _characterSheet;
    }

    private void RelinkCharacter()
    {
        EndInteraction();
        SceneEntry entry = _selected!;
        CharacterCardBrowser.Open(OpenCharacterSheet, ReplaceCard);

        void ReplaceCard(CharacterCard card)
        {
            ReplaceCharacter(entry, entry.Item with
            {
                Source = card.Path
            }, null);
        }
    }

    private void ReplaceCharacter(SceneEntry entry, PoserItem item, CreatorDocument? document)
    {
        PoserCharacter actor = BuildCharacter(item, document, entry.Visual is PoserCharacter { MotionRig: not null });
        item = actor.ResolveAppearance(item);

        if (entry.Item != item)
            Record(new SceneEdit(entry.Row.GetIndex(), entry.Item, item));

        UpdateEntry(entry, item, actor);
        Select(entry);
    }

    private PoserCharacter BuildCharacter(PoserItem item, CreatorDocument? document = null, bool performer = false)
    {
        if (_characterLighting is null)
        {
            var profile = CharacterLightingState.Load(CreatorLightingProfile);
            _characterLighting = new CharacterLightingBinding(profile, profile);
        }

        return PoserCharacter.Create(document ?? CreatorCardFile.LoadForEditor(item.Source), item, _characterLighting, performer);
    }

    private void CharacterAppearanceFields(SceneEntry entry)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        OptionButton styles = Picker("Style");
        OptionButton outfits = Picker("Outfit");
        PropertyKey(row, SequenceChannel.Outfit);
        OptionButton states = Picker("Clothing state");
        PropertyKey(row, SequenceChannel.ClothingState);

        if (entry.Visual is not PoserCharacter actor)
        {
            styles.Disabled = true;
            outfits.Disabled = true;
            states.Disabled = true;

            return;
        }

        CreatorDocument document = actor.Document;

        for (var index = 0; index < document.StyleCount; index++)
            styles.AddItem(document.StyleName(index), index);

        styles.Select(entry.Item.StyleIndex);
        styles.Disabled = document.StyleCount == 1;
        outfits.AddItem("School", (int)WardrobeSlot.Uniform);
        outfits.AddItem("Sports", (int)WardrobeSlot.Sports);
        outfits.AddItem("Swimsuit", (int)WardrobeSlot.Swimsuit);
        outfits.AddItem("Club", (int)WardrobeSlot.Club);
        outfits.Select(outfits.GetItemIndex((int)entry.Item.Outfit));

        foreach (CreatorCatalog.Choice choice in CreatorCatalog.ClothingStates(document, entry.Item.Outfit))
            states.AddItem(choice.Name, choice.Id);

        states.Select(states.GetItemIndex((int)entry.Item.Clothing));
        styles.ItemSelected += ChangeStyle;
        outfits.ItemSelected += ChangeOutfit;
        states.ItemSelected += ChangeClothing;

        OptionButton Picker(string label)
        {
            var column = new VBoxContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            row.AddChild(column);

            column.AddChild(new Label
            {
                Text = label
            });

            var picker = new OptionButton
            {
                AccessibilityName = label,
                FitToLongestItem = false,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
            };

            column.AddChild(picker);

            return picker;
        }

        void ChangeStyle(long index)
        {
            ChangeAppearance(entry.Item with
            {
                StyleIndex = styles.GetItemId((int)index)
            });
        }

        void ChangeOutfit(long index)
        {
            ChangeAppearance(entry.Item with
            {
                Outfit = (WardrobeSlot)outfits.GetItemId((int)index)
            });
        }

        void ChangeClothing(long index)
        {
            ChangeAppearance(entry.Item with
            {
                Clothing = (ClothingPreviewState)states.GetItemId((int)index)
            });
        }

        void ChangeAppearance(PoserItem item)
        {
            if (item == entry.Item)
                return;

            try
            {
                ReplaceCharacter(entry, item, document);
            }
            catch (Exception error) when (IsFileError(error))
            {
                RefreshInspector();
                Notice(error.Message);
            }
        }
    }

    private static void ApplyCharacter(Node3D root, PoserItem item)
    {
        ((PoserCharacter)root).Apply(item.Pose);
    }

    private void CharacterInspector(PoserCharacter actor)
    {
        PoserPose pose = CurrentItem.Pose;

        if (_characterTab == CharacterTab.Face)
        {
            FaceInspector(actor.MotionRig is not null);

            return;
        }

        var actions = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center
        };

        _properties.AddChild(actions);
        CreatorScreen.PhotoAction(actions, "Load pose…", ChoosePose);
        CreatorScreen.PhotoAction(actions, "Save pose…", ChoosePoseDestination);
        Button physics = null!;
        physics = CreatorScreen.PhotoAction(actions, pose.PhysicsPaused ? "Resume physics" : "Pause physics", TogglePhysics);

        _jointControls = new PhotoJointControls
        {
            Skeleton = actor.Rig,
            Markers = _markerMap,
            Bone = actor.SelectedJoint,
            Tool = actor.JointTool,
            Mirror = actor.MirrorJoints,
            Selected = ChangeJoint,
            Adjustment = Adjustment,
            Rotate = Rotate,
            ResetLimb = ResetLimb
        };

        PhotoCharacterControls.BuildPose(_properties, _jointControls);
        Number("Base pose", pose.Clip, new NumberRange(0, actor.LastClip, 1), ChangeClip);
        Vector2 range = actor.FrameRange(pose.Clip);
        SliderField("Still frame", pose.Frame, new NumberRange(range.X, range.Y, .1), ChangeFrame);

        void ChangeFrame(double frame)
        {
            SetCharacterPose(CurrentItem.Pose with
            {
                Frame = (float)frame
            });
        }

        void ChangeClip(double clip)
        {
            SetCharacterPose(CurrentItem.Pose with
            {
                Clip = (int)clip,
                Frame = actor.FrameRange((int)clip).X
            });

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

        Transform3D Adjustment() => actor.Adjustments.GetValueOrDefault(actor.SelectedJoint, Transform3D.Identity);

        void Rotate(Vector3 radians)
        {
            CharacterPreview.RotateJoint(actor.Adjustments, actor.SelectedJoint, _mirrorBone, radians);
            SaveJointChanges(actor);
        }

        void ResetLimb()
        {
            PhotoLimbIk.Reset(actor.Rig, actor.Adjustments, actor.SelectedJoint, _mirrorBone);
            SaveJointChanges(actor);
        }

        void TogglePhysics()
        {
            PoserPose pose = CurrentItem.Pose;

            SetCharacterPose(pose.PhysicsPaused
                ? pose with
                {
                    PhysicsPaused = false
                }
                : actor.PausePhysics(pose));

            physics.Text = CurrentItem.Pose.PhysicsPaused ? "Resume physics" : "Pause physics";
        }
    }

    private void FaceInspector(bool hasMotionRig)
    {
        var dragging = false;
        PhotoFaceSettings? pendingFace = null;
        KeyActions(SequenceChannel.Eyes, SequenceChannel.Lips, SequenceChannel.Gaze);
        PhotoCharacterControls.BuildFace(_properties, CurrentItem.Pose.Face, ChangeFace, new PhotoFaceBindings(hasMotionRig ? BindFaceSlider : null, _trackEditor ? FaceKey : null));

        void FaceKey(HBoxContainer row, PhotoFaceField field)
        {
            PropertyKey(row, field switch
            {
                PhotoFaceField.Blush => SequenceChannel.Blush,
                PhotoFaceField.BlushLines => SequenceChannel.BlushLines,
                PhotoFaceField.Tears => SequenceChannel.Tears,
                PhotoFaceField.Shimmer => SequenceChannel.Shimmer,
                PhotoFaceField.EyeExpression => SequenceChannel.EyeExpression,
                PhotoFaceField.LeftEye => SequenceChannel.LeftEye,
                PhotoFaceField.RightEye => SequenceChannel.RightEye,
                PhotoFaceField.HorizontalGaze => SequenceChannel.HorizontalGaze,
                PhotoFaceField.VerticalGaze => SequenceChannel.VerticalGaze,
                PhotoFaceField.Brow => SequenceChannel.Brow,
                PhotoFaceField.MouthExpression => SequenceChannel.MouthExpression,
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            });
        }

        void ChangeFace(PhotoFaceSettings face)
        {
            if (dragging)
                pendingFace = face;
            else
                SetCharacterPose(CurrentItem.Pose with
                {
                    Face = face
                });
        }

        void BindFaceSlider(Slider slider)
        {
            // The MMD palette is built for the saved face, so rebuild it once per drag.
            slider.DragStarted += BeginSlide;
            slider.DragEnded += EndSlide;
        }

        void BeginSlide()
        {
            dragging = true;
        }

        void EndSlide(bool changed)
        {
            dragging = false;

            if (pendingFace is { } face)
            {
                pendingFace = null;
                ChangeFace(face);
            }
        }
    }

    private void SetCharacterPose(PoserPose pose)
    {
        EditItem(CurrentItem with
        {
            Pose = pose
        });
    }

    private void SaveJointChanges(PoserCharacter actor)
    {
        SetCharacterPose(CurrentItem.Pose with
        {
            Joints = new Dictionary<string, Transform3D>(actor.Adjustments, StringComparer.Ordinal)
        });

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
        PoserPose pose = CurrentItem.Pose;
        new AauPhotoPose(pose.Clip, pose.Frame, new Dictionary<string, Transform3D>(pose.Joints, StringComparer.Ordinal), pose.Face.ToPose()).Save(path.EndsWith(".pose", StringComparison.OrdinalIgnoreCase) ? path : path + ".pose");
    }

    private void LoadCharacterPose(string path)
    {
        AauPhotoPose.Source source = AauPhotoPose.ReadSource(path);

        if (source.Count == 1)
        {
            Apply(source.ReadCharacter(0));

            return;
        }

        CardSheet sheet = CharacterCardBrowser.OpenSheet(this, new CharacterCardBrowser.SheetOptions("Choose a character pose", new Vector2I(320, 0)), () => _characterSheet = null);
        _characterSheet = sheet;

        var picker = new OptionButton
        {
            AccessibilityName = "Scene character",
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        sheet.Content.AddChild(picker);

        for (var index = 0; index < source.Count; index++)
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

            Vector2 range = actor.FrameRange(clip);
            var joints = new Dictionary<string, Transform3D>(imported.Joints.Count, StringComparer.Ordinal);

            foreach ((string bone, Transform3D transform) in imported.Joints)
            {
                if (actor.Rig.FindBone(bone) >= 0)
                    joints.Add(bone, transform);
            }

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