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
    private PoserCharacter? PosingActor => _jointControls is not null && Inspected == _selected && Inspected?.Visual is PoserCharacter actor && actor.IsVisibleInTree() ? actor : null;

    private void OpenCharacterBrowser(Guid parent)
    {
        CharacterCardBrowser.Open(OpenCharacterSheet, AddCharacter);

        void AddCharacter(CreatorDocument document, string path)
        {
            string name = $"{document.Family} {document.Given}".Trim();

            var item = new PoserItem
            {
                ParentId = parent,
                Kind = PoserItemKind.Character,
                Source = path,
                Name = name.Length == 0 ? Path.GetFileNameWithoutExtension(path) : name
            };

            AddItem(item, BuildCharacter(item, document));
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
        SceneEntry entry = Inspected!;
        CharacterCardBrowser.Open(OpenCharacterSheet, ReplaceCard);

        void ReplaceCard(CreatorDocument document, string path)
        {
            ReplaceCharacter(entry, entry.Item with
            {
                Source = path
            }, document);
        }
    }

    private void ReplaceCharacter(SceneEntry entry, PoserItem item, CreatorDocument? document)
    {
        PoserCharacter actor = BuildCharacter(item, document);
        item = actor.ResolveAppearance(item);

        if (entry.Item != item)
            Record(new SceneEdit(entry.Row.GetIndex(), entry.Item, item));

        UpdateEntry(entry, item, actor);

        if (entry == _selected)
            Select(entry);
        else
            RefreshInspector();
    }

    private PoserCharacter BuildCharacter(PoserItem item, CreatorDocument? document = null)
    {
        if (_characterLighting is null)
        {
            var profile = CharacterLightingState.Load(CreatorLightingProfile);
            _characterLighting = new CharacterLightingBinding(profile, profile);
        }

        return PoserCharacter.Create(document ?? CreatorCardFile.LoadForEditor(item.Source), item, _characterLighting);
    }

    private void CharacterAppearanceFields(SceneEntry entry)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        OptionButton styles = Picker("Style");
        OptionButton outfits = Picker("Outfit");
        OptionButton states = Picker("Clothing state");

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

        if (document.Gender == 1)
        {
            SectionTitle("Effects");
            ToggleField("Bleeding", entry.Item.BodyEffects.Blood, SetBleeding);
            ToggleField("Tongue liquid", entry.Item.BodyEffects.MouthLiquid, SetMouthLiquid);

            const string caption = "Body liquid overlay";
            var coverage = (byte)entry.Item.BodyEffects.Coverage;
            HBoxContainer coverageRow = CreatorScreen.PhotoRow(_properties, caption);
            HSlider slider = PhotoCharacterControls.PhotoSlider(caption, new Vector2I(0, (byte)PoserLiquidCoverage.Heavy), 1, coverage);
            slider.TooltipText = "0 = Off, 1 = Light, 2 = Medium, 3 = Heavy";
            slider.TickCount = (byte)PoserLiquidCoverage.Heavy + 1;
            coverageRow.AddChild(slider);
            Label readout = CreatorScreen.Text(coverageRow, coverage.ToString());
            readout.CustomMinimumSize = new Vector2(0, CreatorScreen.CreatorRowHeight);
            readout.VerticalAlignment = VerticalAlignment.Center;
            slider.ValueChanged += SetCoverage;

            void SetCoverage(double tier)
            {
                readout.Text = ((byte)tier).ToString();

                SetEffects(entry.Item.BodyEffects with
                {
                    Coverage = (PoserLiquidCoverage)tier
                });
            }
        }

        void SetBleeding(bool enabled)
        {
            SetEffects(entry.Item.BodyEffects with
            {
                Blood = enabled
            });
        }

        void SetMouthLiquid(bool enabled)
        {
            SetEffects(entry.Item.BodyEffects with
            {
                MouthLiquid = enabled
            });
        }

        void SetEffects(PoserBodyEffects effects)
        {
            EditItem(entry.Item with
            {
                BodyEffects = effects
            });
        }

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

    private void PoseInspector(PoserCharacter actor)
    {
        PoserPose pose = CurrentItem.Pose;
        SectionTitle("Joint");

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

        PhotoCharacterControls.BuildPose(_properties, _jointControls, true);
        _properties.AddChild(new HSeparator());
        SectionTitle("Animation");
        Number("Base pose", pose.Clip, new NumberRange(0, actor.LastClip, 1), ChangeClip);
        Vector2 range = actor.FrameRange(pose.Clip);
        SliderField("Still frame", pose.Frame, new NumberRange(range.X, range.Y, .1), ChangeFrame);

        var actions = new HBoxContainer();
        _properties.AddChild(actions);
        CreatorScreen.ToolbarAction(actions, "Load pose…", "load", ChoosePose);
        CreatorScreen.ToolbarAction(actions, "Save pose…", "save", ChoosePoseDestination);
        Button physics = null!;
        physics = CreatorScreen.PhotoAction(actions, pose.PhysicsPaused ? "Resume physics" : "Pause physics", TogglePhysics);
        physics.SizeFlagsHorizontal = SizeFlags.ExpandFill;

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

    private void FaceInspector(bool hasMotionRig, SceneEntry entry)
    {
        var dragging = false;
        PhotoFaceSettings? pendingFace = null;
        PhotoCharacterControls.BuildFace(_properties, entry.Item.Pose.Face, ChangeFace, new PhotoFaceBindings(hasMotionRig ? BindFaceSlider : null, MaximumEyeOpening: CharacterFaceAnimation.MaximumOpenness));

        void ChangeFace(PhotoFaceSettings face)
        {
            if (dragging)
                pendingFace = face;
            else
                EditItem(entry.Item with
                {
                    Pose = entry.Item.Pose with
                    {
                        Face = face
                    }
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
        BrowsePose(Inspected!);
    }

    private void ChoosePoseDestination()
    {
        SavePoseAs(Inspected!);
    }

    private void SavePoseAs(SceneEntry target)
    {
        PickFile("Save pose", ["*.pose ; Pose"], Save, FileDialog.FileModeEnum.SaveFile);

        void Save(string path)
        {
            PoserPose pose = target.Item.Pose;
            string file = path.EndsWith(".pose", StringComparison.OrdinalIgnoreCase) ? path : path + ".pose";
            new AauPhotoPose(pose.Clip, pose.Frame, new Dictionary<string, Transform3D>(pose.Joints, StringComparer.Ordinal), pose.Face.ToPose()).Save(file);
            RememberPose(file);
        }
    }

    private void BrowsePose(SceneEntry target)
    {
        PickFile("Load pose", ["*.pose,*.scene,*.png ; AA2U poses and scenes ; image/png,application/json,application/octet-stream"], path => LoadCharacterPose(target, path));
    }

    private void LoadCharacterPose(SceneEntry target, string path)
    {
        CreatorScreen.PickCharacterPose(path, OpenChooser, Apply, IsFileError);

        CardSheet OpenChooser(OptionButton _)
        {
            _characterSheet = CharacterCardBrowser.OpenSheet(this, new CharacterCardBrowser.SheetOptions("Choose a character pose", new Vector2I(320, 0)), () => _characterSheet = null);

            return _characterSheet;
        }

        void Apply(AauPhotoPose imported)
        {
            if (!_byId.ContainsKey(target.Item.Id) || target.Visual is not PoserCharacter { BodyDriven: false } actor)
                return;

            int clip = imported.Clip ?? target.Item.Pose.Clip;

            if ((uint)clip > (uint)actor.LastClip)
                throw new InvalidDataException("This pose uses a base animation unavailable on this character.");

            Vector2 range = actor.FrameRange(clip);
            var joints = new Dictionary<string, Transform3D>(imported.Joints.Count, StringComparer.Ordinal);

            foreach ((string bone, Transform3D transform) in imported.Joints)
            {
                if (actor.Rig.FindBone(bone) >= 0)
                    joints.Add(bone, transform);
            }

            EditItem(target.Item with
            {
                Pose = target.Item.Pose with
                {
                    Clip = clip,
                    Frame = Mathf.Clamp(imported.Frame ?? range.X, range.X, range.Y),
                    Joints = joints,
                    Face = target.Item.Pose.Face.FromPose(imported.Face)
                }
            });

            RememberPose(path);
            RefreshInspector();
        }
    }
}