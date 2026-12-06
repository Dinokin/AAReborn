using AAReborn.Characters.Rendering;
using AAReborn.AssetLoading;
using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private static readonly string[] HairPartNames = ["Front", "Sides", "Back", "Extra"];
    private static readonly string[] PalettePartNames = ["Top 1", "Top 2", "Top 3", "Top 4", "Bottom 1", "Bottom 2", "Underwear", "Socks", "Indoor shoes", "Outdoor shoes"];
    private static readonly List<CreatorCatalog.Choice> MaleSocks = [new(0, "None"), new(1, "Socks")];
    private static readonly List<CreatorCatalog.Choice> FemaleSocks = [new(0, "None"), new(1, "Knee socks"), new(2, "Short socks"), new(3, "Loose socks"), new(4, "Ankle socks"), new(OriginalLegSelection.IntegratedSockSelection, "Pantyhose")];
    private static readonly List<CreatorCatalog.Choice> FemaleShoes = [new(0, "0 - None"), new(1, "1 - Slippers"), new(2, "2 - Loafers"), new(3, "3 - Sneakers"), new(4, "4 - Pumps")];
    private static readonly List<CreatorCatalog.Choice> MaleShoes = FemaleShoes.GetRange(0, 4);
    private static readonly List<CreatorCatalog.Choice> SkirtLengths = [new(0, "Long"), new(1, "Short")];
    private const int GroupTitleFontSize = 12;
    private const int EyeHighlightChoiceCount = 7;
    private const int MoleFieldCount = 4;
    private const int ChestShapeChoiceCount = 4;
    private const int DescriptionEditHeight = 170;
    private const int CreatorDescriptionMaximumCharacters = 4096;
    private const int CreatorControlHeight = 26;
    private const int CompactColorWidth = 160;
    private const int CompactColorHeight = 120;
    private const int CompactHueWidth = 14;
    private const int ColorPopoverWidth = 250;
    private const int HairPartCount = 4;
    private const int HairPartSeparation = 6;
    private const int HairPartButtonHeight = 24;
    private const int CatalogSearchHeight = 24;
    private const int MinimumSelectablePatternCount = 2;
    private const int SliderLabelWidth = 80;
    private const int SliderWidth = 72;
    private const int SliderNumberWidth = 48;
    private const int FullOpacityPercent = 100;
    private const int CreatorRowHeight = 24;
    private const int ChoiceRowSeparation = 6;
    private const int InlineFieldLabelWidth = 70;
    private const int RgbHexInputLength = 7;
    private const int TraitGridColumns = 2;
    private const int TraitHorizontalSeparation = 6;
    private const int TraitVerticalSeparation = 8;
    private static readonly Vector2 ColorControlSize = new(32, 24);
    private static readonly Vector2 ColorHexSize = new(70, 24);
    private static readonly Vector2 VoiceReplaySize = new(26, 26);
    private static readonly Vector2 TraitButtonSize = new(124, 26);

    private void BuildFaceShape()
    {
        List<CreatorCatalog.Choice> faceChoices = CreatorCatalog.Faces(Document.Gender);
        int selectedFaceId = (int)Document.Get("face");
        CatalogChoices(
            "Face type",
            "face",
            faceChoices,
            selectedFaceId,
            faceId => Change(
                d =>
            {
                uint faceValue = (uint)faceId;
                d.Set("face", faceValue);
            }));
        FieldSlider("headSize");
        FieldSlider("headLength");
    }

    private void BuildFaceEyes()
    {
        foreach (string key in new[]
        {
                    "eyeWidth",
                    "eyeHeight",
                    "eyePosition",
                    "eyeSpacing",
                    "eyeAngle"
                })
        {
            FieldSlider(key);
        }
        FacePartField("irisShape");
        CatalogIrisFields();
        CatalogField("eyeHighlight", EyeHighlightChoiceCount);
        ColorField("leftEyeColor");
        ColorField("rightEyeColor");
        ActionButton(
            "Copy left eye color to both eyes",
            () => Change(
                d =>
                {
                    uint leftEyeColor = d.Get("leftEyeColor");
                    d.Set("rightEyeColor", leftEyeColor);
                },
                true));
        foreach (string key in new[]
        {
                    "irisWidth",
                    "irisHeight",
                    "irisPosition"
                })
        {
            FieldSlider(key);
        }
        FaceThroughHairToggle(FaceThroughHair.Eyes);
    }

    private void BuildFaceBrows()
    {
        FacePartField("eyebrow");
        FieldSlider("eyebrowAngle");
        ColorField("eyebrowColor");
        ActionButton(
            "Copy eyebrow color to hair",
            () => Change(
                d =>
                {
                    uint eyebrowColor = d.Get("eyebrowColor");
                    d.Set("hairColor", eyebrowColor);
                }));
        FaceThroughHairToggle(FaceThroughHair.Eyebrows);
    }

    private void FaceThroughHairToggle(FaceThroughHair feature)
    {
        var check = new CheckBox { Text = "Show through hair", ButtonPressed = ((Document.Appearance?.VisibleThroughHair ?? FaceThroughHair.None) & feature) != 0 };
        _properties.AddChild(check);
        check.Toggled += SetVisible;

        void SetVisible(bool enabled)
        {
            Change(UpdateAppearance);

            void UpdateAppearance(CreatorDocument document)
            {
                var appearance = document.Appearance ?? new CharacterAppearanceSettings();
                document.Appearance = appearance with { VisibleThroughHair = enabled ? appearance.VisibleThroughHair | feature : appearance.VisibleThroughHair & ~feature };
            }
        }
    }

    private void BuildFaceDetails()
    {
        FacePartField("glasses");
        ColorField("glassesColor");
        if (Document.Gender == 1)
        {
            FacePartField("eyelid");
            FacePartField("upperLash");
            FacePartField("lowerLash");
            var moles = new GridContainer
            {
                Columns = TraitGridColumns,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            moles.AddThemeConstantOverride("h_separation", TraitHorizontalSeparation);
            _properties.AddChild(moles);
            for (int moleIndex = 0; moleIndex < MoleFieldCount; moleIndex++)
            {
                string moleKey = $"mole{moleIndex}";
                var field = CreatorDocument.FieldsByKey[moleKey];
                var check = new CheckBox
                {
                    Text = field.Label,
                    ButtonPressed = Document.Get(moleKey) != 0,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                moles.AddChild(check);
                check.Toggled += enabled => Change(
                    d =>
                    {
                        uint moleFlag = enabled ? 1u : 0u;
                        d.Set(moleKey, moleFlag);
                    });
            }
            FacePartField("lipColor");
            FieldSlider("lipOpacity");
        }
    }

    private void BuildProperties()
    {
        StopDecalPlacement();
        ClearModelRuleTools();
        CloseCreatorPopover(false);
        CloseModuleVariables();
        SavePropertyScroll();
        _history.EndGesture();
        _commitFocusedAauSliderAmount = null;
        _continuousControls.Clear();
        _clothingOptionsRevision++;
        _detailedMeshRows.Clear();
        _meshRegions.Clear();
        _campusMeshDefaults = null;
        _detailedMeshParts = null;
        ClearCatalogThumbnails();
        foreach (Node child in _properties.GetChildren())
        {
            _properties.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var (name, button) in _categories)
        {
            StringName normalStyleName = "normal";
            bool isCurrentCategory = name == _category;
            StyleBox categoryStyle = NavigationStyle(isCurrentCategory);
            button.AddThemeStyleboxOverride(normalStyleName, categoryStyle);
        }

        _properties.AddThemeConstantOverride("separation", PropertiesSeparation);
        BuildSections();
        _propertyScroll.FollowFocus = _category == CreatorCategory.AAU && Section == CreatorSection.Sliders;
        RefreshPreviewStyles();
        RefreshClothingStates();
        switch (_category)
        {
            case CreatorCategory.Identity:
                BuildIdentity();
                break;
            case CreatorCategory.Face:
                BuildFace();
                break;
            case CreatorCategory.Hair:
                BuildHair();
                break;
            case CreatorCategory.Body:
                BuildBody();
                break;
            case CreatorCategory.Clothing:
                BuildClothing();
                break;
            case CreatorCategory.Personality:
                BuildPersonality();
                break;
            case CreatorCategory.AAU:
                BuildOverrides();
                break;
            case CreatorCategory.ModelEdits:
                BuildModelEdits();
                break;
        }
        FitInspector();
        RestorePropertyScroll();
    }

    private void BuildIdentity()
    {
        string genderLabel = Document.BaseGender == 0 ? "Male" : "Female";
        Hint(genderLabel);
        EditName(
            "Name",
            Document.Given,
            (d, givenName) => d.Given = givenName,
            () => CreatorNames.RandomGiven(Document.BaseGender));
        EditName(
            "Surname",
            Document.Family,
            (d, familyName) => d.Family = familyName,
            () => CreatorNames.RandomFamily(Document.BaseGender));
        EditName("Author name", Document.AuthorName, static (document, author) => document.AuthorName = author);
        Text(_properties, "Description");
        var description = new TextEdit
        {
            Text = Document.Description,
            CustomMinimumSize = new(0, DescriptionEditHeight),
            WrapMode = TextEdit.LineWrappingMode.Boundary
        };
        _properties.AddChild(description);
        description.TextChanged += () => Change(
            d => d.Description = description.Text.Length <= CreatorDescriptionMaximumCharacters ? description.Text : description.Text[..CreatorDescriptionMaximumCharacters]);
    }

    private void BuildFace()
    {
        switch (Section)
        {
            case CreatorSection.Shape:
                BuildFaceShape();
                break;
            case CreatorSection.Eyes:
                BuildFaceEyes();
                break;
            case CreatorSection.Brows:
                BuildFaceBrows();
                break;
            case CreatorSection.Details:
                BuildFaceDetails();
                break;
            case CreatorSection.None:
            case CreatorSection.Profile:
            case CreatorSection.Style:
            case CreatorSection.Color:
            case CreatorSection.Figure:
            case CreatorSection.Chest:
            case CreatorSection.Skin:
            case CreatorSection.Outfit:
            case CreatorSection.Colors:
            case CreatorSection.Character:
            case CreatorSection.Traits:
            case CreatorSection.Preferences:
            case CreatorSection.Meshes:
            case CreatorSection.FileOverrides:
            case CreatorSection.Sliders:
            case CreatorSection.Styles:
            case CreatorSection.Modules:
            default:
                return;
        }
    }

    private void BuildBody()
    {
        switch (Section)
        {
            case CreatorSection.Skin:
                ColorField("skinColor");
                BuildAppearance();
                BuildSkinDecals();
                break;
            case CreatorSection.Details:
                BuildBodyDetails();
                break;
            case CreatorSection.Chest:
                BuildBodyChest();
                break;
            case CreatorSection.None:
            case CreatorSection.Profile:
            case CreatorSection.Shape:
            case CreatorSection.Eyes:
            case CreatorSection.Brows:
            case CreatorSection.Style:
            case CreatorSection.Color:
            case CreatorSection.Figure:
            case CreatorSection.Outfit:
            case CreatorSection.Colors:
            case CreatorSection.Character:
            case CreatorSection.Traits:
            case CreatorSection.Preferences:
            case CreatorSection.Meshes:
            case CreatorSection.FileOverrides:
            case CreatorSection.Sliders:
            case CreatorSection.Styles:
            case CreatorSection.Modules:
            default:
                BuildBodyFigure();
                break;
        }
    }

    private void BuildPersonality()
    {
        switch (Section)
        {
            case CreatorSection.Preferences:
                BuildPreferences();
                break;
            case CreatorSection.Character:
                BuildPersonalityCharacter();
                break;
            case CreatorSection.None:
            case CreatorSection.Profile:
            case CreatorSection.Shape:
            case CreatorSection.Eyes:
            case CreatorSection.Brows:
            case CreatorSection.Details:
            case CreatorSection.Style:
            case CreatorSection.Color:
            case CreatorSection.Figure:
            case CreatorSection.Chest:
            case CreatorSection.Skin:
            case CreatorSection.Outfit:
            case CreatorSection.Colors:
            case CreatorSection.Traits:
            case CreatorSection.Meshes:
            case CreatorSection.FileOverrides:
            case CreatorSection.Sliders:
            case CreatorSection.Styles:
            case CreatorSection.Modules:
            default:
                BuildPersonalityTraits();
                break;
        }
    }

    private void ActionButton(string label, Action pressed)
    {
        var button = new Button
        {
            Text = label,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        _properties.AddChild(button);
        button.Pressed += pressed;
    }

    private void GroupTitle(string title)
    {
        var line = new HSeparator();
        _properties.AddChild(line);
        Text(_properties, title, GroupTitleFontSize);
    }

    private void BuildHair()
    {
        HairHighlightField();
        var parts = new HBoxContainer();
        var hairOptions = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        hairOptions.AddThemeConstantOverride("separation", PropertiesSeparation);
        parts.AddThemeConstantOverride("separation", HairPartSeparation);
        _properties.AddChild(parts);
        for (int part = 0; part < HairPartCount; part++)
        {
            int hairKind = part;
            var button = new Button
            {
                Text = HairPartNames[part],
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new(0, HairPartButtonHeight),
                MouseDefaultCursorShape = CursorShape.PointingHand
            };
            StyleTab(button, part == _hairPartIndex);
            parts.AddChild(button);
            button.Pressed += () =>
            {
                if (_hairPartIndex == hairKind)
                {
                    return;
                }
                _hairPartIndex = hairKind;
                CloseCreatorPopover(false);
                foreach (var tab in parts.GetChildren().OfType<Button>())
                    StyleTab(tab, tab == button);
                _continuousControls.RemoveAll(hairOptions.IsAncestorOf);
                foreach (var child in hairOptions.GetChildren())
                {
                    hairOptions.RemoveChild(child);
                    child.QueueFree();
                }
                var propertiesParent = _properties;
                _properties = hairOptions;
                BuildHairOptions();
                _properties = propertiesParent;
            };
        }

        _properties.AddChild(hairOptions);
        var properties = _properties;
        _properties = hairOptions;
        BuildHairOptions();
        _properties = properties;
    }

    private readonly List<bool>[] _foldedHairColors = [[], [], [], []];

    private void BuildHairDye(int part, HBoxContainer toggles)
    {
        var dye = Current();
        bool gradient = dye.Stops.Length > 1;
        var horizontal = new CheckBox { Text = "Horizontal gradient", Disabled = !gradient, ButtonPressed = gradient && dye.Horizontal };
        toggles.AddChild(horizontal);
        horizontal.Toggled += SetHorizontal;
        var folded = _foldedHairColors[part];
        if (folded.Count > dye.Stops.Length)
            folded.RemoveRange(dye.Stops.Length, folded.Count - dye.Stops.Length);
        while (folded.Count < dye.Stops.Length)
            folded.Add(false);
        Action<Color>? displaySolid = null;
        for (int index = 0; index < dye.Stops.Length; index++)
            AddStopControls(index);
        if (dye.Stops.Length <= HairDye.End)
            ActionButton("Add color", AddStop);
        ColorControl("Shared hair color", Document.Get("hairColor"), SetSharedColor);
        ActionButton("Copy shared hair color to eyebrows", CopyToEyebrows);

        HairDye Current()
        {
            return Document.Appearance?.HairDyes.GetValueOrDefault(part) ?? new(false, [new(0, Document.Get("hairColor"))]);
        }

        void SetSharedColor(uint color)
        {
            Change(document => document.Set("hairColor", color));
            if (Document.Appearance?.HairDyes.ContainsKey(part) != true)
                displaySolid?.Invoke(CharacterModel.ReadAppearanceColor(color));
        }

        void CopyToEyebrows()
        {
            uint color = Document.Get("hairColor");
            Change(document => document.Set("eyebrowColor", color));
        }

        void Set(HairDye? updated, bool rebuild = false)
        {
            Change(Apply, rebuild);
            void Apply(CreatorDocument document)
            {
                var appearance = document.Appearance ?? new CharacterAppearanceSettings();
                document.Appearance = appearance with { HairDyes = updated is null ? appearance.HairDyes.Remove(part) : appearance.HairDyes.SetItem(part, updated) };
            }
        }

        void SetHorizontal(bool horizontal)
        {
            Set(Current() with { Horizontal = horizontal });
        }

        void AddStop()
        {
            var current = Current();
            var stops = current.Stops;
            if (stops.Length == 1)
            {
                folded.Add(false);
                Set(current with { Horizontal = false, Stops = stops.Add(new(HairDye.End, 0xffffffff)) }, true);
                return;
            }
            int widest = 1;
            for (int index = 2; index < stops.Length; index++)
                if (stops[index].Position - stops[index - 1].Position > stops[widest].Position - stops[widest - 1].Position)
                    widest = index;
            if (stops[widest].Position - stops[widest - 1].Position == 1)
            {
                if (stops[0].Position > 0)
                {
                    folded.Insert(0, false);
                    Set(current with { Stops = stops.Insert(0, stops[0] with { Position = 0 }) }, true);
                }
                else
                {
                    folded.Add(false);
                    Set(current with { Stops = stops.Add(stops[^1] with { Position = HairDye.End }) }, true);
                }
                return;
            }
            var left = stops[widest - 1];
            var right = stops[widest];
            byte middle = (byte)((left.Position + right.Position) / 2);
            var mixed = CharacterModel.ReadAppearanceColor(left.Color).Lerp(CharacterModel.ReadAppearanceColor(right.Color), (middle - left.Position) / (float)(right.Position - left.Position));
            folded.Insert(widest, false);
            Set(current with { Stops = stops.Insert(widest, new(middle, mixed.ToArgb32())) }, true);
        }

        void AddStopControls(int index)
        {
            string label = dye.Stops.Length == 1 ? "Part color" : $"Color {index + 1}";
            var group = new FoldableContainer { Title = $"Color {index + 1}", Folded = folded[index] };
            _properties.AddChild(group);
            group.FoldingChanged += collapsed => folded[index] = collapsed;
            var fields = new VBoxContainer();
            fields.AddThemeConstantOverride("separation", PropertiesSeparation);
            group.AddChild(fields);
            string removeLabel = gradient ? $"Remove {label}" : "Use shared hair color";
            var remove = new Button { Text = "×", AccessibilityName = removeLabel, TooltipText = removeLabel, Disabled = !gradient && Document.Appearance?.HairDyes.ContainsKey(part) != true };
            var colors = ColorControl(label, dye.Stops[index].Color, SetColor, fields);
            colors.Row.AddChild(remove);
            remove.Pressed += RemoveStop;
            if (!gradient)
                displaySolid = colors.Display;
            if (gradient)
            {
                var row = new HBoxContainer();
                fields.AddChild(row);
                Text(row, "Position");
                var slider = new HSlider
                {
                    MaxValue = HairDye.End,
                    Step = 1,
                    Value = dye.Stops[index].Position,
                    Scrollable = false,
                    AccessibilityName = $"{label} position",
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    CustomMinimumSize = new(SliderWidth, CreatorRowHeight)
                };
                row.AddChild(slider);
                var percent = Text(row, $"{dye.Stops[index].Position}%", ChromeControlFontSize);
                percent.CustomMinimumSize = new(SliderNumberWidth, CreatorRowHeight);
                percent.HorizontalAlignment = HorizontalAlignment.Right;
                percent.VerticalAlignment = VerticalAlignment.Center;
                _continuousControls.Add(slider);
                slider.DragStarted += _history.BeginGesture;
                slider.DragEnded += _ => EndContinuousEdit();
                slider.ValueChanged += MoveStop;

                void MoveStop(double position)
                {
                    var current = Current();
                    var stops = current.Stops;
                    int minimum = index == 0 ? 0 : stops[index - 1].Position + 1;
                    int maximum = index == stops.Length - 1 ? HairDye.End : stops[index + 1].Position - 1;
                    byte clamped = (byte)Math.Clamp((int)position, minimum, maximum);
                    slider.SetValueNoSignal(clamped);
                    if (clamped == stops[index].Position)
                        return;

                    percent.Text = $"{clamped}%";
                    Set(current with { Stops = stops.SetItem(index, stops[index] with { Position = clamped }) });
                }
            }

            void SetColor(uint color)
            {
                var current = Current();
                if (color != current.Stops[index].Color)
                {
                    Set(current with { Stops = current.Stops.SetItem(index, current.Stops[index] with { Color = color }) });
                    remove.Disabled = false;
                }
            }

            void RemoveStop()
            {
                var current = Current();
                if (current.Stops.Length == 1)
                {
                    Set(null, true);
                    return;
                }
                var stops = current.Stops.RemoveAt(index);
                folded.RemoveAt(index);
                if (stops.Length == 1)
                    stops = stops.SetItem(0, stops[0] with { Position = 0 });
                Set(current with { Stops = stops, Horizontal = stops.Length > 1 && current.Horizontal }, true);
            }
        }
    }

    private void BuildHairOptions()
    {
        var styles = CreatorCatalog.Hairs(_hairPartIndex);
        var choices = styles.Select(
            hair => new CreatorCatalog.Choice(hair.Id, hair.Name) { HasHairModel = hair.Model.Length > 0 }).ToList();
        string hairKey = $"hair{_hairPartIndex}";
        CatalogChoices("Hairstyle", hairKey, choices, (int)Document.Get(hairKey), SelectHair);
        string adjustKey = $"hairAdjust{_hairPartIndex}";
        FieldSlider(adjustKey);
        string flipKey = $"hairFlip{_hairPartIndex}";
        var flip = new CheckBox
        {
            Text = "Flip",
            ButtonPressed = Document.Get(flipKey) != 0
        };
        var toggles = new HBoxContainer();
        _properties.AddChild(toggles);
        toggles.AddChild(flip);
        flip.Toggled += enabled =>
        {
            uint flipFlag = enabled ? 1u : 0u;
            Change(
                document => document.Set(flipKey, flipFlag));
        };
        BuildHairDye(_hairPartIndex, toggles);

        void SelectHair(int slot)
        {
            if ((int)Document.Get(hairKey) != slot)
                Change(document => document.Set(hairKey, (uint)slot));
        }
    }

    private VBoxContainer? _clothingOptions;
    private VBoxContainer? _clothingContent;

    private void BuildClothing()
    {
        if (Section == CreatorSection.Accessories)
        {
            BuildAccessories();
            return;
        }

        List<CreatorCatalog.Choice> wardrobeSlots =
        [
            new((int)WardrobeSlot.Uniform, "Uniform"),
            new((int)WardrobeSlot.Sports, "Sports"),
            new((int)WardrobeSlot.Swimsuit, "Swimsuit"),
            new((int)WardrobeSlot.Club, "Club"),
        ];
        var destination = new OptionButton
        {
            AccessibilityName = "Copy outfit to use case",
            FitToLongestItem = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        foreach (var useCase in wardrobeSlots)
        {
            destination.AddItem(useCase.Name, useCase.Id);
        }

        void RefreshDestination()
        {
            for (int itemIndex = 0; itemIndex < destination.ItemCount; itemIndex++)
            {
                destination.SetItemDisabled(itemIndex, destination.GetItemId(itemIndex) == _useCase);
            }
            if (destination.GetSelectedId() == _useCase)
            {
                int nextSlotId = (_useCase + 1) % CharacterAppearanceState.OutfitSlotCount;
                destination.Select(destination.GetItemIndex(nextSlotId));
            }
        }

        void SelectUseCase(int slotId)
        {
            if (_useCase == slotId)
            {
                return;
            }
            _useCase = slotId;
            _outfitGroups.Clear();
            _outfitVisibilityNeedsSync = true;
            RefreshDestination();
            RefreshClothingContent();
            RefreshClothingStates();
            QueuePreview();
        }

        Choice(
            "Use case",
            wardrobeSlots,
            _useCase,
            SelectUseCase);

        var copyRow = new HBoxContainer();
        copyRow.AddThemeConstantOverride("separation", ChoiceRowSeparation);
        _properties.AddChild(copyRow);
        var caption = Text(copyRow, "Copy to", ChromeControlFontSize);
        caption.CustomMinimumSize = new(InlineFieldLabelWidth, 0);
        caption.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        copyRow.AddChild(destination);
        RefreshDestination();
        var copy = new Button
        {
            Text = "Copy",
            TooltipText = "Copy all outfits, colors, patterns and mesh visibility in this use case",
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        copyRow.AddChild(copy);
        copy.Pressed += () =>
        {
            var sourceSlot = (WardrobeSlot)_useCase;
            var destinationSlot = (WardrobeSlot)destination.GetSelectedId();
            Change(
                document => document.CopyOutfit(sourceSlot, destinationSlot));
        };
        _clothingContent = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _clothingContent.AddThemeConstantOverride("separation", PropertiesSeparation);
        _properties.AddChild(_clothingContent);
        RefreshClothingContent();
    }

    private void RefreshClothingContent()
    {
        CloseCreatorPopover(false);
        _continuousControls.RemoveAll(_clothingContent!.IsAncestorOf);
        foreach (var child in _clothingContent.GetChildren())
        {
            _clothingContent.RemoveChild(child);
            child.QueueFree();
        }
        var propertiesParent = _properties;
        _properties = _clothingContent;
        BuildClothingContent();
        _properties = propertiesParent;
    }

    private void BuildClothingContent()
    {
        _clothingOptions = new VBoxContainer
        {
            Name = "ClothingOptions",
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _clothingOptions.AddThemeConstantOverride("separation", PropertiesSeparation);
        _properties.AddChild(_clothingOptions);
        RefreshClothingOptions();
    }

    private void RefreshClothingOptions()
    {
        if (_clothingOptions is null || !IsInstanceValid(_clothingOptions))
        {
            return;
        }
        if (_popoverTrigger is not null && _clothingOptions.IsAncestorOf(_popoverTrigger))
        {
            CloseCreatorPopover(false);
        }

        _continuousControls.RemoveAll(_clothingOptions.IsAncestorOf);
        _clothingOptionsRevision++;
        _detailedMeshRows.Clear();

        foreach (Node child in _clothingOptions.GetChildren())
        {
            _clothingOptions.RemoveChild(child);
            child.QueueFree();
        }
        var propertiesParent = _properties;
        try
        {
            _properties = _clothingOptions;
            BuildClothingOptions();
        }
        finally
        {
            _properties = propertiesParent;
        }
    }

    private void BuildClothingOptions()
    {
        if (Section == CreatorSection.Meshes)
        {
            BuildClothingMeshes();

            return;
        }
        var styles = OriginalWardrobeCatalog.Styles(Document.Gender, Assets.Instance.ReadMember, Assets.Instance.MemberPacks);
        if (Section == CreatorSection.Colors)
        {
            BuildOutfitColors(styles);

            return;
        }
        BuildOutfitManagement(styles);
    }

    private void BuildOutfitPatterns(OriginalWardrobeCatalog.Style style, WardrobeSlot useCase)
    {
        int selected = style.Id;
        var outfit = Document.Wardrobe[(int)useCase];

        foreach (bool skirt in new[]
        {
            true,
            false
        })
        {
            if (skirt ? !style.Skirt : !style.Underwear)
            {
                continue;
            }

            var patterns = WardrobePatterns.List(selected, skirt);
            if (patterns.Count < MinimumSelectablePatternCount)
            {
                continue;
            }

            int pattern = outfit.Pattern(skirt).Id;
            string patternLabel = skirt ? "Skirt texture" : "Underwear texture";
            string patternField = skirt ? "skirtPattern" : "underwearPattern";
            List<CreatorCatalog.Choice> patternChoices = patterns.Select(
                patternChoice => new CreatorCatalog.Choice(patternChoice.Id, patternChoice.Label)).ToList();
            CatalogChoices(
                patternLabel,
                patternField,
                patternChoices,
                pattern,
                patternId => Change(
                    d =>
                    {
                        var selectedOutfit = d.Wardrobe[(int)useCase];
                        var patternSettings = selectedOutfit.Pattern(skirt) with { Id = patternId };
                        d.Wardrobe[(int)useCase] = selectedOutfit.WithPattern(skirt, patternSettings);
                    }),
                selected);
        }
    }

    private static List<CreatorCatalog.Choice> OutfitStyleChoices(List<OriginalWardrobeCatalog.Style> styles)
    {
        return styles.ConvertAll(static style => new CreatorCatalog.Choice(style.Id, $"Outfit {style.Id:00}"));
    }

    private void BuildOutfitManagement(List<OriginalWardrobeCatalog.Style> styles)
    {
        styles.Sort(static (left, right) => left.Id.CompareTo(right.Id));
        var styleChoices = OutfitStyleChoices(styles);
        var slot = (WardrobeSlot)_useCase;
        int revision = _clothingOptionsRevision;
        var add = new Button
        {
            Text = "Add outfit",
            Disabled = styles.Count == 0,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        _properties.AddChild(add);
        var groups = new VBoxContainer();
        groups.AddThemeConstantOverride("separation", PropertiesSeparation);
        _properties.AddChild(groups);
        add.Pressed += OpenStylePicker;
        BuildOutfitGroup(groups, 0, Document.Wardrobe[(int)slot].Style, BuildControls);
        var additions = Document.Appearance?.OutfitsFor(slot) ?? [];
        foreach (var outfit in additions)
            BuildOutfitGroup(groups, groups.GetChildCount(), outfit.Style, BuildControls);

        void OpenStylePicker()
        {
            if (revision == _clothingOptionsRevision)
                OpenCatalog(add, "Add outfit", "outfit", styleChoices, Document.Wardrobe[(int)slot].Style, AddOutfit, 0);
        }

        void AddOutfit(int styleId)
        {
            if (revision != _clothingOptionsRevision || _popoverTrigger != add)
                return;

            var selected = styles.First(style => style.Id == styleId);
            CloseCreatorPopover();
            Change(document => document.AddOutfit(slot, selected));
            BuildOutfitGroup(groups, groups.GetChildCount(), styleId, BuildControls);
        }

        void BuildControls(int outfitIndex, int styleId)
        {
            if (outfitIndex == 0)
            {
                BuildBaseStyle(slot, styles, styleChoices);

                return;
            }

            var style = styles.Find(candidate => candidate.Id == styleId);

            Text(_properties, $"Style {styleId:00}", ChromeControlFontSize);
            var garments = Document.Appearance!.OutfitsFor(slot)[outfitIndex - 1].Garments;
            if (style is null)
                Hint("This outfit is not installed. Its saved settings are preserved.");
            else
                garments ??= OutfitGarments.ForStyle(style);
            if (garments is { } selections)
                BuildGarmentChoices(slot, outfitIndex, selections);

            var remove = new Button
            {
                Text = "Remove",
                AccessibilityName = $"Remove outfit {outfitIndex + 1} (style {styleId:00})",
                CustomMinimumSize = new(0, CreatorControlHeight)
            };
            _properties.AddChild(remove);
            remove.Pressed += RemoveOutfit;

            void RemoveOutfit()
            {
                if (revision != _clothingOptionsRevision || !remove.IsInsideTree())
                    return;

                Change(document => document.RemoveOutfit(slot, outfitIndex));
                _outfitGroups.RemoveAt(outfitIndex);
                _outfitVisibilityNeedsSync = true;
                for (int index = groups.GetChildCount() - 1; index >= outfitIndex; index--)
                {
                    var removed = groups.GetChild(index);
                    groups.RemoveChild(removed);
                    removed.QueueFree();
                }

                var remaining = Document.Appearance!.OutfitsFor(slot);
                for (int index = outfitIndex - 1; index < remaining.Length; index++)
                    BuildOutfitGroup(groups, index + 1, remaining[index].Style, BuildControls);
            }
        }
    }

    private void BuildBaseStyle(WardrobeSlot slot, List<OriginalWardrobeCatalog.Style> styles, List<CreatorCatalog.Choice> choices)
    {
        int styleId = Document.Wardrobe[(int)slot].Style;
        var panel = _properties;
        var options = new VBoxContainer();
        CatalogChoices("Style", "outfit", choices, styleId, SelectBaseStyle);
        panel.AddChild(options);
        BuildBaseChoices(styles.Find(candidate => candidate.Id == styleId));

        void SelectBaseStyle(int selectedId)
        {
            if (!panel.IsInsideTree())
                return;

            var selected = styles.First(candidate => candidate.Id == selectedId);
            Change(document => document.Wardrobe[(int)slot] = document.Wardrobe[(int)slot].SelectStyle(selected));
            panel.GetParent<FoldableContainer>().TooltipText = $"Style {selectedId:00}";
            panel.RemoveChild(options);
            options.QueueFree();
            options = new VBoxContainer();
            panel.AddChild(options);
            BuildBaseChoices(selected);
        }

        void BuildBaseChoices(OriginalWardrobeCatalog.Style? selected)
        {
            var parent = _properties;
            _properties = options;
            try
            {
                BuildGarmentChoices(slot, 0, Document.Wardrobe[(int)slot].Garments);
                if (selected is null)
                    Hint("This outfit is not installed. Its saved settings are preserved.");
                else
                    BuildOutfitPatterns(selected, slot);
            }
            finally
            {
                _properties = parent;
            }
        }
    }

    private void BuildGarmentChoices(WardrobeSlot slot, int outfitIndex, OutfitGarments selections)
    {
        // DEVIATION: the original picker gates socks and skirt length by catalog flags; every Creator outfit exposes both. Reason: replacement meshes can respond to either selection.
        var panel = _properties;
        bool male = Document.Gender == 0;
        var shoes = male ? MaleShoes : FemaleShoes;
        HBoxContainer? opacityRow = null;
        Choice("Socks", male ? MaleSocks : FemaleSocks, selections.Socks, SelectSocks);
        if (!male)
        {
            opacityRow = BuildPantyhoseOpacity(slot, outfitIndex);
            opacityRow.Visible = selections.Socks == OriginalLegSelection.IntegratedSockSelection;
        }
        Choice("Indoor shoes", shoes, selections.IndoorShoes, id => Select(selections with { IndoorShoes = (byte)id }, false));
        Choice("Outdoor shoes", shoes, selections.OutdoorShoes, id => Select(selections with { OutdoorShoes = (byte)id }, true));
        Choice("Skirt length", SkirtLengths, selections.SkirtLength, id => Select(selections with { SkirtLength = (byte)id }));

        void SelectSocks(int id)
        {
            Select(selections with { Socks = (byte)id });
            if (opacityRow is not null)
                opacityRow.Visible = id == OriginalLegSelection.IntegratedSockSelection;
        }

        void Select(OutfitGarments updated, bool? outdoor = null)
        {
            if (!panel.IsInsideTree())
                return;

            if (outdoor.HasValue)
                _previewOutdoorShoes = outdoor.Value;
            selections = updated;
            Change(document => document.SetOutfitGarments(slot, outfitIndex, updated));
        }
    }

    private HBoxContainer BuildPantyhoseOpacity(WardrobeSlot slot, int outfitIndex)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        var caption = Text(row, "Opacity", ChromeControlFontSize);
        caption.CustomMinimumSize = new(InlineFieldLabelWidth, CreatorRowHeight);
        caption.VerticalAlignment = VerticalAlignment.Center;
        var slider = new HSlider
        {
            AccessibilityName = "Pantyhose opacity",
            MaxValue = FullOpacityPercent,
            Step = 1,
            Value = Math.Round(Document.PantyhoseOpacity(slot, outfitIndex) * (double)FullOpacityPercent / byte.MaxValue),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new(SliderWidth, CreatorRowHeight),
            Scrollable = false
        };
        row.AddChild(slider);
        var percent = Text(row, $"{slider.Value:0}%", ChromeControlFontSize);
        percent.CustomMinimumSize = new(SliderNumberWidth, CreatorRowHeight);
        percent.HorizontalAlignment = HorizontalAlignment.Right;
        percent.VerticalAlignment = VerticalAlignment.Center;
        _continuousControls.Add(slider);
        slider.DragStarted += _history.BeginGesture;
        slider.DragEnded += _ => EndContinuousEdit();
        slider.ValueChanged += SetOpacity;

        return row;

        void SetOpacity(double percentage)
        {
            percent.Text = $"{percentage:0}%";
            byte opacity = (byte)Math.Round(percentage * byte.MaxValue / FullOpacityPercent, MidpointRounding.AwayFromZero);
            Change(document => document.SetPantyhoseOpacity(slot, outfitIndex, opacity));
        }
    }

    private void BuildOutfitColors(List<OriginalWardrobeCatalog.Style> styles)
    {
        var useCase = (WardrobeSlot)_useCase;
        int revision = _clothingOptionsRevision;
        BuildOutfitGroups(BuildColors);

        void BuildColors(int outfitIndex, int styleId)
        {
            var style = styles.Find(candidate => candidate.Id == styleId);
            if (style is null)
            {
                Hint("This outfit is not installed. Its saved colors are preserved.");

                return;
            }
            var palette = Document.OutfitPalette(useCase, outfitIndex);
            for (int part = 0; part < PalettePartNames.Length; part++)
            {
                if ((style.EditableParts & (1 << part)) == 0)
                    continue;

                int garmentPart = part;
                ColorControl(PalettePartNames[part], palette[part], SelectColor);

                void SelectColor(uint rgb)
                {
                    if (revision == _clothingOptionsRevision)
                        Change(document => document.SetOutfitColor(useCase, outfitIndex, garmentPart, rgb));
                }
            }
        }
    }

    private void NumberedChoice(string key, int choiceCount)
    {
        var field = CreatorDocument.FieldsByKey[key];
        string fieldLabel = field.Label;
        List<CreatorCatalog.Choice> fieldChoices = Enumerable.Range(0, choiceCount)
                .Select(
                    choiceId =>
                    {
                        string choiceLabel = $"{field.Label} {choiceId + 1}";

                        return new CreatorCatalog.Choice(choiceId, choiceLabel);
                    })
                .ToList();
        int selectedChoiceId = (int)Document.Get(key);
        Choice(
            fieldLabel,
            fieldChoices,
            selectedChoiceId,
            choiceId => Change(
                d =>
                {
                    uint choiceValue = (uint)choiceId;
                    d.Set(key, choiceValue);
                }));
    }

    private void FieldSlider(string key)
    {
        var field = CreatorDocument.FieldsByKey[key];
        var row = new HBoxContainer();
        _properties.AddChild(row);
        string caption = Section == CreatorSection.Chest ? field.Label.Replace("Chest ", "") : field.Label;
        caption = char.ToUpperInvariant(caption[0]) + caption[1..];
        var label = Text(row, caption, ChromeControlFontSize);
        label.CustomMinimumSize = new(SliderLabelWidth, CreatorRowHeight);
        label.VerticalAlignment = VerticalAlignment.Center;
        uint current = Document.Get(key);
        var slider = new HSlider
        {
            MinValue = 0,
            MaxValue = field.Maximum,
            Step = 1,
            Value = current,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new(SliderWidth, CreatorRowHeight)
        };
        var valueInput = new SpinBox
        {
            MinValue = 0,
            MaxValue = field.Maximum,
            Step = 1,
            Value = current,
            CustomMinimumSize = new(SliderNumberWidth, CreatorRowHeight)
        };
        row.AddChild(slider);
        row.AddChild(valueInput);
        valueInput.GetLineEdit().Alignment = HorizontalAlignment.Center;
        _continuousControls.Add(slider);
        _continuousControls.Add(valueInput);
        slider.DragStarted += _history.BeginGesture;
        slider.DragEnded += _ => EndContinuousEdit();
        if (!CreatorDocument.AppliesContinuousPreview(key))
        {
            slider.DragStarted += () => _geometrySliderDragging = true;
            slider.DragEnded += _ =>
            {
                _geometrySliderDragging = false;
                QueuePreview();
            };
            slider.TreeExiting += () => _geometrySliderDragging = false;
        }
        slider.ValueChanged += sliderValue =>
        {
            valueInput.SetValueNoSignal(sliderValue);
            Change(
                d =>
                {
                    uint sliderFieldValue = (uint)sliderValue;
                    d.Set(key, sliderFieldValue);
                });
        };
        valueInput.ValueChanged += inputValue =>
        {
            slider.SetValueNoSignal(inputValue);
            Change(
                d =>
                {
                    uint inputFieldValue = (uint)inputValue;
                    d.Set(key, inputFieldValue);
                });
        };
    }

    private void ColorField(string key)
    {
        string colorLabel = CreatorDocument.FieldsByKey[key].Label;
        uint currentColor = Document.Get(key);
        ColorControl(
            colorLabel,
            currentColor,
            selectedColor => Change(
                d => d.Set(key, selectedColor)));
    }

    private readonly record struct ColorControlRow(HBoxContainer Row, Action<Color> Display);

    private ColorControlRow ColorControl(string label, uint packedColor, Action<uint> changed, VBoxContainer? section = null)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", ChoiceRowSeparation);
        (section ?? _properties).AddChild(row);
        var text = Text(row, section is null ? label : "Color");
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        text.VerticalAlignment = VerticalAlignment.Center;
        var swatch = new Button
        {
            CustomMinimumSize = ColorControlSize,
            ToggleMode = true,
            AccessibilityName = $"Edit {label}",
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        row.AddChild(swatch);
        var hex = new LineEdit
        {
            CustomMinimumSize = ColorHexSize,
            MaxLength = RgbHexInputLength,
            AccessibilityName = $"{label} hex value"
        };
        hex.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
        row.AddChild(hex);
        var color = CharacterModel.ReadAppearanceColor(packedColor);

        void DisplayColor(Color selected)
        {
            color = selected;
            hex.Text = "#" + selected.ToHtml(false).ToUpperInvariant();
            swatch.TooltipText = hex.Text;
            var normal = Box(selected);
            var pressed = Box(selected, Accent);
            swatch.AddThemeStyleboxOverride("normal", normal);
            swatch.AddThemeStyleboxOverride("hover", pressed);
            swatch.AddThemeStyleboxOverride("pressed", pressed);
        }

        void SelectColor(Color selected)
        {
            DisplayColor(selected);
            uint selectedPackedColor = 0xff000000 | (uint)selected.R8 << 16 | (uint)selected.G8 << 8 | (uint)selected.B8;
            changed(selectedPackedColor);
        }

        DisplayColor(color);
        swatch.Pressed += () =>
        {
            var content = OpenCreatorPopover(swatch, new(ColorPopoverWidth, 0), InspectorPopoverTop);
            content.AccessibilityName = label;
            var picker = new ColorPicker
            {
                Color = color,
                EditAlpha = false,
                EditIntensity = false,
                ColorMode = ColorPicker.ColorModeType.Hsv,
                ColorModesVisible = false,
                SamplerVisible = false,
                PresetsVisible = false,
                HexVisible = true
            };
            picker.AddThemeConstantOverride("sv_width", CompactColorWidth);
            picker.AddThemeConstantOverride("sv_height", CompactColorHeight);
            picker.AddThemeConstantOverride("h_width", CompactHueWidth);
            content.AddChild(picker);
            if (_photoPanel is null)
                _continuousControls.Add(picker);
            picker.ColorChanged += SelectColor;
            picker.FindNextValidFocus()?.GrabFocus();
        };
        hex.TextSubmitted += hexText =>
        {
            if (Color.HtmlIsValid(hexText))
            {
                var selected = Color.FromHtml(hexText);
                SelectColor(selected);
            }
            else
            {
                DisplayColor(color);
            }
        };

        return new(row, DisplayColor);
    }

    private void Choice(
        string label,
        List<CreatorCatalog.Choice> options,
        int selected,
        Action<int> changed,
        Action? replay = null)
    {
        var select = new OptionButton
        {
            CustomMinimumSize = new(0, CreatorControlHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            FitToLongestItem = false,
            AccessibilityName = label
        };
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", ChoiceRowSeparation);
        _properties.AddChild(row);
        var caption = Text(row, label, ChromeControlFontSize);
        caption.CustomMinimumSize = new(InlineFieldLabelWidth, 0);
        caption.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        caption.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        caption.TooltipText = label;
        row.AddChild(select);
        if (replay is not null)
        {
            var play = new Button
            {
                Icon = CreatorIcons.Get("play"),
                CustomMinimumSize = VoiceReplaySize,
                AccessibilityName = "Play " + label.ToLowerInvariant() + " preview"
            };
            play.AddThemeConstantOverride("icon_max_width", ToolbarIconSize);
            row.AddChild(play);
            play.Pressed += replay;
        }
        foreach (var (choiceId, name) in options)
        {
            select.AddItem(name, choiceId);
        }

        int at = options.FindIndex(
            choice => choice.Id == selected);
        if (at < 0)
        {
            at = select.ItemCount;
            string unavailableLabel = $"Unavailable ({selected})";
            select.AddItem(unavailableLabel, selected);
            select.SetItemDisabled(at, true);
        }
        select.Select(at);
        select.ItemSelected += itemIndex =>
        {
            int selectedItemIndex = (int)itemIndex;
            int selectedChoiceId = select.GetItemId(selectedItemIndex);
            changed(selectedChoiceId);
        };

    }

    private void Hint(string message)
    {
        var hint = Text(_properties, message, ChromeControlFontSize);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.Modulate = Muted;
    }


    private void BuildBodyDetails()
    {
        var skin = OriginalSkinTextures.Read(Document.Gender == 0, null);
        if (Document.Gender == 1)
        {
            BodyTextureField("nippleType", skin);
            FieldSlider("areolaSize");
        }

        BodyTextureField("nippleColor", skin);
        FieldSlider("nippleOpacity");
        GroupTitle("Body hair");
        BodyTextureField("pubicShape", skin);
        FieldSlider("pubicOpacity");
        ColorField("pubicColor");
        GroupTitle("Body texture");
        BodyTextureField("mosaic", skin);
    }

    private void BuildBodyChest()
    {
        FieldSlider("chestSize");
        NumberedChoice("chestShape", ChestShapeChoiceCount);
        foreach (string key in new[]
        {
        "chestRoundness",
        "chestDirection",
        "chestHeight",
        "chestSpacing",
        "chestDepth"
    }

        )
        {
            FieldSlider(key);
        }

        List<CreatorCatalog.Choice> softnessChoices = [new(0, "Soft"), new(1, "Medium"), new(2, "Hard")];
        int selectedSoftness = (int)Document.Get("chestSoftness");
        Choice(
            "Softness",
            softnessChoices,
            selectedSoftness,
            softnessId => Change(
                d =>
        {
            uint softnessValue = (uint)softnessId;
            d.Set("chestSoftness", softnessValue);
        }));
    }

    private void BuildBodyFigure()
    {
        string height = Document.Gender == 0 ? "maleHeight" : "height";
        string heightLabel = Document.Gender == 0 ? "Body type" : "Height";
        List<CreatorCatalog.Choice> heightChoices = Document.Gender == 0 ? [new(0, "Delicate"), new(1, "Normal"), new(2, "Tall"), new(3, "Large build")] : [new(0, "Lowest"), new(1, "Normal"), new(2, "Highest")];
        int selectedHeight = (int)Document.Get(height);
        Choice(
            heightLabel,
            heightChoices,
            selectedHeight,
            heightId => Change(
                d =>
        {
            uint heightValue = (uint)heightId;
            d.Set(height, heightValue);
        }));
        if (Document.Gender == 1)
        {
            List<CreatorCatalog.Choice> figureChoices = [new(0, "Thin"), new(1, "Normal"), new(2, "Chubby")];
            int selectedFigure = (int)Document.Get("figure");
            Choice(
                "Build",
                figureChoices,
                selectedFigure,
                figureId => Change(
                    d =>
            {
                uint figureValue = (uint)figureId;
                d.Set("figure", figureValue);
            }));
        }

        if (Document.Gender == 1)
        {
            FieldSlider("waist");
        }
    }

    private void BuildVoiceControls()
    {
        List<CreatorCatalog.Choice> personalityChoices = CreatorCatalog.Personalities(Document.BaseGender);
        int selectedPersonalityId = (int)Document.Get("personality");
        Choice(
            "Personality",
            personalityChoices,
            selectedPersonalityId,
            personalityId =>
        {
            Change(
                d =>
            {
                uint personalityValue = (uint)personalityId;
                d.Set("personality", personalityValue);
            });
            PlayVoicePreview();
        },
            PlayVoicePreview);
        List<CreatorCatalog.Choice> pitchChoices = [new(0, "Lowest"), new(1, "Low"), new(2, "Normal"), new(3, "High"), new(4, "Highest")];
        int selectedPitch = (int)Document.Get("voicePitch");
        Choice(
            "Voice pitch",
            pitchChoices,
            selectedPitch,
            pitchId =>
        {
            Change(
                d =>
            {
                uint pitchValue = (uint)pitchId;
                d.Set("voicePitch", pitchValue);
            });
            PlayVoicePreview();
        },
            PlayVoicePreview);
    }

    private void BuildPersonalityCharacter()
    {
        BuildVoiceControls();
        AddPropertyDivider();

        foreach (string key in new[]
        {
        "intelligence",
        "strength"
    }

        )
        {
            string statisticLabel = CreatorDocument.FieldsByKey[key].Label;
            List<CreatorCatalog.Choice> statisticTierChoices = [new(0, "Very low"), new(1, "Low"), new(2, "Average"), new(3, "High"), new(4, "Very high")];
            int selectedStatisticTier = (int)Document.Get(key);
            Choice(
                statisticLabel,
                statisticTierChoices,
                selectedStatisticTier,
                statisticTier => Change(
                    d => d.SetStatistic(key, statisticTier)));
        }

        List<CreatorCatalog.Choice> sociabilityChoices = [new(0, "Very low"), new(1, "Low"), new(2, "Average"), new(3, "High"), new(4, "Very high")];
        int selectedSociability = (int)Document.Get("sociability");
        Choice(
            "Sociability",
            sociabilityChoices,
            selectedSociability,
            sociabilityId => Change(
                d =>
        {
            uint sociabilityValue = (uint)sociabilityId;
            d.Set("sociability", sociabilityValue);
        }));
        List<CreatorCatalog.Choice> fightingStyleChoices = [new(0, "All-out"), new(1, "One blow"), new(2, "Exotic")];
        int selectedFightingStyle = (int)Document.Get("fightingStyle");
        Choice(
            "Fighting style",
            fightingStyleChoices,
            selectedFightingStyle,
            fightingStyleId => Change(
                d =>
        {
            uint fightingStyleValue = (uint)fightingStyleId;
            d.Set("fightingStyle", fightingStyleValue);
        }));
        List<CreatorCatalog.Choice> virtueChoices = [new(0, "Lowest"), new(1, "Low"), new(2, "Normal"), new(3, "High"), new(4, "Highest")];
        int selectedVirtue = (int)Document.Get("virtue");
        Choice(
            "Virtue",
            virtueChoices,
            selectedVirtue,
            virtueId => Change(
                d =>
        {
            uint virtueValue = (uint)virtueId;
            d.Set("virtue", virtueValue);
        }));
        List<CreatorCatalog.Choice> orientationChoices = [new(0, "Straight"), new(1, "Leans straight"), new(2, "Bisexual"), new(3, "Leans gay"), new(4, "Gay")];
        int selectedOrientation = (int)Document.Get("orientation");
        Choice(
            "Orientation",
            orientationChoices,
            selectedOrientation,
            orientationId => Change(
                d =>
        {
            uint orientationValue = (uint)orientationId;
            d.Set("orientation", orientationValue);
        }));

        AddPropertyDivider();
        var rainbow = new CheckBox
        {
            Text = "Rainbow Card",
            ButtonPressed = Document.Get("rainbowCard") != 0,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };

        void SetRainbow(bool enabled)
        {
            uint rainbowFlag = enabled ? 1u : 0u;
            Change(document => document.Set("rainbowCard", rainbowFlag));
        }

        rainbow.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
        rainbow.Toggled += SetRainbow;
        _properties.AddChild(rainbow);
    }

    private void BuildPersonalityTraits()
    {
        var grid = new GridContainer
        {
            Columns = TraitGridColumns
        };
        grid.AddThemeConstantOverride("h_separation", CatalogGridSeparation);
        grid.AddThemeConstantOverride("v_separation", TraitVerticalSeparation);
        _properties.AddChild(grid);
        var checks = new List<(Button Button, string Key)>();
        foreach (var trait in CreatorDocument.Traits)
        {
            int traitIndex = trait.Index;
            string traitKey = $"trait{traitIndex}";
            var button = new Button
            {
                Text = trait.Label,
                ToggleMode = true,
                ButtonPressed = Document.Get(traitKey) != 0,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = TraitButtonSize
            };
            button.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
            grid.AddChild(button);
            checks.Add((button, traitKey));
            button.Toggled += enabled =>
            {
                Change(
                    d => d.SetTrait(traitIndex, enabled));
                foreach (var traitControl in checks)
                {
                    Button traitButton = traitControl.Button;
                    bool traitEnabled = Document.Get(traitControl.Key) != 0;
                    traitButton.SetPressedNoSignal(traitEnabled);
                }
            };
        }
    }
}
