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
    private const int EyeHighlightChoiceCount = 7;
    private const int MoleFieldCount = 4;
    private const int ChestShapeChoiceCount = 4;
    private const int DescriptionEditHeight = 170;
    private const int CreatorDescriptionMaximumCharacters = 4096;
    internal const int CreatorControlHeight = 26;
    private const int CompactColorWidth = 160;
    private const int CompactColorHeight = 120;
    private const int CompactHueWidth = 14;
    internal const int ColorPopoverWidth = 250;
    private const int HairPartCount = 4;
    private const int HairPartSeparation = 6;
    private const int HairPartButtonHeight = 24;
    private const int CatalogSearchHeight = 24;
    private const int MinimumSelectablePatternCount = 2;
    private const int SliderLabelWidth = 80;
    private const int SliderWidth = 72;
    private const int SliderNumberWidth = 48;
    private const int FullOpacityPercent = 100;
    internal const int CreatorRowHeight = 24;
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
        ClearModelRuleTools();
        CloseCreatorPopover(false);
        CloseModuleVariables();
        SavePropertyScroll();
        _history.EndGesture();
        _commitFocusedAauSliderAmount = null;
        _continuousControls.Clear();
        _clothingOptionsRevision++;
        ClearCatalogThumbnails();
        foreach (Node child in _properties.GetChildren())
        {
            _properties.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var (name, button) in _categories)
            button.ThemeTypeVariation = name == _category ? ActiveNavigationTheme : InactiveNavigationTheme;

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
        _inspectorPanel.Fit();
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
            case CreatorSection.Figure:
            case CreatorSection.Chest:
            case CreatorSection.Skin:
            case CreatorSection.Outfit:
            case CreatorSection.Colors:
            case CreatorSection.Character:
            case CreatorSection.Traits:
            case CreatorSection.Preferences:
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
            case CreatorSection.Figure:
            case CreatorSection.Outfit:
            case CreatorSection.Colors:
            case CreatorSection.Character:
            case CreatorSection.Traits:
            case CreatorSection.Preferences:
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
            case CreatorSection.Figure:
            case CreatorSection.Chest:
            case CreatorSection.Skin:
            case CreatorSection.Outfit:
            case CreatorSection.Colors:
            case CreatorSection.Traits:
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
        Text(_properties, title);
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
                RefreshHairOptions(hairOptions);
            };
        }

        _properties.AddChild(hairOptions);
        RefreshHairOptions(hairOptions);
    }

    private VBoxContainer? _clothingOptions;
    private int _clothingOptionsRevision;
    private VBoxContainer? _clothingContent;

    private void BuildClothing()
    {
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
        var caption = Text(copyRow, "Copy to");
        caption.CustomMinimumSize = new(InlineFieldLabelWidth, 0);
        caption.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        copyRow.AddChild(destination);
        RefreshDestination();
        var copy = new Button
        {
            Text = "Copy",
            TooltipText = "Copy the outfit, colors and patterns in this use case",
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
        var slot = (WardrobeSlot)_useCase;
        var choices = OutfitStyleChoices(styles);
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
                BuildGarmentChoices(slot, Document.Wardrobe[(int)slot].Garments);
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

    private void BuildGarmentChoices(WardrobeSlot slot, OutfitGarments selections)
    {
        // DEVIATION: the original picker gates socks and skirt length by catalog flags; every Creator outfit exposes both. Reason: replacement meshes can respond to either selection.
        var panel = _properties;
        bool male = Document.Gender == 0;
        var shoes = male ? MaleShoes : FemaleShoes;
        HBoxContainer? opacityRow = null;
        Choice("Socks", male ? MaleSocks : FemaleSocks, selections.Socks, SelectSocks);
        if (!male)
        {
            opacityRow = BuildPantyhoseOpacity(slot);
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
            Change(document => document.SetOutfitGarments(slot, updated));
        }
    }

    private HBoxContainer BuildPantyhoseOpacity(WardrobeSlot slot)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        var caption = Text(row, "Opacity");
        caption.CustomMinimumSize = new(InlineFieldLabelWidth, CreatorRowHeight);
        caption.VerticalAlignment = VerticalAlignment.Center;
        var slider = new HSlider
        {
            AccessibilityName = "Pantyhose opacity",
            MaxValue = FullOpacityPercent,
            Step = 1,
            Value = Math.Round(Document.PantyhoseOpacity(slot) * (double)FullOpacityPercent / byte.MaxValue),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new(SliderWidth, CreatorRowHeight),
            Scrollable = false
        };
        row.AddChild(slider);
        var percent = Text(row, $"{slider.Value:0}%");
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
            Change(document => document.SetPantyhoseOpacity(slot, opacity));
        }
    }

    private void BuildOutfitColors(List<OriginalWardrobeCatalog.Style> styles)
    {
        var useCase = (WardrobeSlot)_useCase;
        int revision = _clothingOptionsRevision;
        int styleId = Document.Wardrobe[(int)useCase].Style;
        var style = styles.Find(candidate => candidate.Id == styleId);
        if (style is null)
        {
            Hint("This outfit is not installed. Its saved colors are preserved.");

            return;
        }
        var palette = Document.OutfitPalette(useCase);
        for (int part = 0; part < PalettePartNames.Length; part++)
        {
            if ((style.EditableParts & (1 << part)) == 0)
                continue;

            int garmentPart = part;
            ColorControl(PalettePartNames[part], palette[part], SelectColor);

            void SelectColor(uint rgb)
            {
                if (revision == _clothingOptionsRevision)
                    Change(document => document.SetOutfitColor(useCase, garmentPart, rgb));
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

    private void FieldSlider(string key, uint? initial = null, Action<uint>? apply = null, int? maximum = null)
    {
        var field = CreatorDocument.FieldsByKey[key];
        var row = new HBoxContainer();
        _properties.AddChild(row);
        string caption = Section == CreatorSection.Chest ? field.Label.Replace("Chest ", "") : field.Label;
        caption = char.ToUpperInvariant(caption[0]) + caption[1..];
        var label = Text(row, caption);
        label.CustomMinimumSize = new(SliderLabelWidth, CreatorRowHeight);
        label.VerticalAlignment = VerticalAlignment.Center;
        uint current = initial ?? Document.Get(key);
        var slider = new HSlider
        {
            MinValue = 0,
            MaxValue = maximum ?? field.Maximum,
            Step = 1,
            Value = current,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new(SliderWidth, CreatorRowHeight)
        };
        var valueInput = new SpinBox
        {
            MinValue = 0,
            MaxValue = maximum ?? field.Maximum,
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
            SetAmount((uint)sliderValue);
        };
        valueInput.ValueChanged += inputValue =>
        {
            slider.SetValueNoSignal(inputValue);
            SetAmount((uint)inputValue);
        };

        void SetAmount(uint amount)
        {
            if (apply is null)
                Change(document => document.Set(key, amount));
            else
                apply(amount);
        }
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

    internal readonly record struct ColorControlRow(HBoxContainer Row, Action<Color> Display);
    internal readonly record struct ColorFieldBinding(string Label, Color Initial, Action<Color> Changed);

    private ColorControlRow ColorControl(string label, uint packedColor, Action<uint> changed, VBoxContainer? section = null)
    {
        return BuildColorField(section ?? _properties, section is null ? label : "Color", new(label, CharacterModel.ReadAppearanceColor(packedColor), SetColor), Open);

        void SetColor(Color selected)
        {
            changed(0xff000000 | (uint)selected.R8 << 16 | (uint)selected.G8 << 8 | (uint)selected.B8);
        }

        void Open(Button swatch, ColorPicker picker)
        {
            var content = OpenCreatorPopover(swatch, new(ColorPopoverWidth, 0), InspectorPopoverTop);
            content.AccessibilityName = label;
            content.AddChild(picker);
            if (_photoPanel is null)
                _continuousControls.Add(picker);
        }
    }

    internal static ColorControlRow BuildColorField(VBoxContainer parent, string caption, ColorFieldBinding field, Action<Button, ColorPicker> open)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", ChoiceRowSeparation);
        parent.AddChild(row);
        var text = Text(row, caption);
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        text.VerticalAlignment = VerticalAlignment.Center;
        var swatch = new Button
        {
            CustomMinimumSize = ColorControlSize,
            ToggleMode = true,
            AccessibilityName = $"Edit {field.Label}",
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        row.AddChild(swatch);
        var hex = new LineEdit
        {
            CustomMinimumSize = ColorHexSize,
            MaxLength = RgbHexInputLength,
            AccessibilityName = $"{field.Label} hex value"
        };
        row.AddChild(hex);
        var color = field.Initial;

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
            swatch.AddThemeStyleboxOverride("hover_pressed", pressed);
        }

        void SelectColor(Color selected)
        {
            DisplayColor(selected);
            field.Changed(selected with { A = 1 });
        }

        DisplayColor(color);
        swatch.Pressed += () =>
        {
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
            open(swatch, picker);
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
        var caption = Text(row, label);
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
        var hint = Text(_properties, message);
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
