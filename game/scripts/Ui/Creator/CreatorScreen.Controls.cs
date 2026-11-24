using AAReborn.AssetLoading;
using Godot;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int GroupTitleFontSize = 12;
    private const int IrisShapeChoiceCount = 4;
    private const int EyeHighlightChoiceCount = 7;
    private const int EyebrowChoiceCount = 20;
    private const int GlassesChoiceCount = 5;
    private const int EyelidChoiceCount = 8;
    private const int LashChoiceCount = 8;
    private const int LipColorChoiceCount = 8;
    private const int MoleFieldCount = 4;
    private const int NippleTypeChoiceCount = 4;
    private const int NippleColorChoiceCount = 8;
    private const int PubicShapeChoiceCount = 4;
    private const int MosaicChoiceCount = OriginalCardFields.LastStockMosaicSlot + 1;
    private const int ChestShapeChoiceCount = 4;
    private const int DescriptionEditHeight = 170;
    private const int CreatorDescriptionMaximumCharacters = 4096;
    private const int CreatorControlHeight = 26;
    private const int CompactColorWidth = 160;
    private const int CompactColorHeight = 120;
    private const int CompactHueWidth = 14;
    private static readonly Vector2 ColorPopoverSize = new(230, 195);
    private const int HairPartCount = 4;
    private const int HairPartSeparation = 6;
    private const int HairPartButtonHeight = 24;
    private const int HairSearchHeight = 24;
    private const int MaleShoeChoiceCount = 4;
    private const int FemaleShoeChoiceCount = 5;
    private const int MinimumSelectablePatternCount = 2;
    private const int SliderLabelWidth = 80;
    private const int SliderWidth = 72;
    private const int SliderNumberWidth = 48;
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
        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> faceChoices = CreatorCatalog.Faces(Document.Gender);
        int selectedFaceId = (int)Document.Get("face");
        CatalogChoices(
            "Face type",
            "face",
            faceChoices,
            selectedFaceId,
            faceId => Change(
                d =>
            {
                global::AAReborn.Characters.Creator.CreatorDocument faceDocument = d;
                uint faceValue = (uint)faceId;
                faceDocument.Set("face", faceValue);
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
        CatalogField("irisShape", IrisShapeChoiceCount);
        CatalogIrisFields();
        CatalogField("eyeHighlight", EyeHighlightChoiceCount);
        ColorField("leftEyeColor");
        ColorField("rightEyeColor");
        ActionButton(
            "Copy left eye color to both eyes",
            () => Change(
                d =>
                {
                    global::AAReborn.Characters.Creator.CreatorDocument eyeColorDocument = d;
                    uint leftEyeColor = d.Get("leftEyeColor");
                    eyeColorDocument.Set("rightEyeColor", leftEyeColor);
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
        CatalogField("eyebrow", EyebrowChoiceCount);
        FieldSlider("eyebrowAngle");
        ColorField("eyebrowColor");
        ActionButton(
            "Copy eyebrow color to hair",
            () => Change(
                d =>
                {
                    global::AAReborn.Characters.Creator.CreatorDocument hairColorDocument = d;
                    uint eyebrowColor = d.Get("eyebrowColor");
                    hairColorDocument.Set("hairColor", eyebrowColor);
                }));
    }

    private void BuildFaceDetails()
    {
        NumberedChoice("glasses", GlassesChoiceCount);
        ColorField("glassesColor");
        if (Document.Gender == 1)
        {
            NumberedChoice("eyelid", EyelidChoiceCount);
            NumberedChoice("upperLash", LashChoiceCount);
            NumberedChoice("lowerLash", LashChoiceCount);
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
                var field = CreatorDocument.Fields.First(
                    f => f.Key == moleKey);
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
                        global::AAReborn.Characters.Creator.CreatorDocument moleDocument = d;
                        string moleFieldKey = moleKey;
                        uint moleFlag = enabled ? 1u : 0u;
                        moleDocument.Set(moleFieldKey, moleFlag);
                    });
            }
            NumberedChoice("lipColor", LipColorChoiceCount);
            FieldSlider("lipOpacity");
        }
    }
    private bool _outdoorShoes;

    private void BuildProperties()
    {
        CloseCreatorPopover(false);
        CloseModuleVariables();
        _moduleVariableDrafts.Clear();
        SavePropertyScroll();
        _history.EndGesture();
        _commitFocusedAauSliderAmount = null;
        _continuousControls.Clear();
        _meshToggles.Clear();
        ClearCatalogThumbnails();
        foreach (Node child in _properties.GetChildren())
        {
            _properties.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var (name, button) in _categories)
        {
            global::Godot.Button categoryButton = button;
            global::Godot.StringName normalStyleName = "normal";
            bool isCurrentCategory = name == _category;
            global::Godot.StyleBox categoryStyle = NavigationStyle(isCurrentCategory);
            categoryButton.AddThemeStyleboxOverride(normalStyleName, categoryStyle);
        }

        _properties.AddThemeConstantOverride("separation", PropertiesSeparation);
        BuildSections();
        _propertyScroll.FollowFocus = _category == CreatorCategory.Overrides && Section == CreatorSection.Sliders;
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
            case CreatorCategory.Overrides:
                BuildOverrides();
                break;
        }
        RestorePropertyScroll();
    }

    private void BuildIdentity()
    {
        string genderLabel = Document.Gender == 0 ? "Male" : "Female";
        Hint(genderLabel);
        EditName(
            "Name",
            Document.Given,
            (d, givenName) => d.Given = givenName,
            () => CreatorNames.RandomGiven(Document.Gender));
        EditName(
            "Surname",
            Document.Family,
            (d, familyName) => d.Family = familyName,
            () => CreatorNames.RandomFamily(Document.Gender));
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
            case CreatorSection.Voice:
            case CreatorSection.Traits:
            case CreatorSection.Preferences:
            case CreatorSection.Meshes:
            case CreatorSection.FileOverrides:
            case CreatorSection.Styles:
            case CreatorSection.Sliders:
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
            case CreatorSection.Color:
            case CreatorSection.Figure:
            case CreatorSection.Outfit:
            case CreatorSection.Colors:
            case CreatorSection.Character:
            case CreatorSection.Voice:
            case CreatorSection.Traits:
            case CreatorSection.Preferences:
            case CreatorSection.Meshes:
            case CreatorSection.FileOverrides:
            case CreatorSection.Styles:
            case CreatorSection.Sliders:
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
            case CreatorSection.Voice:
                BuildPersonalityVoice();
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
            case CreatorSection.Styles:
            case CreatorSection.Sliders:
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
        if (Section == CreatorSection.Color)
        {
            ColorField("hairColor");
            ActionButton(
                "Copy hair color to eyebrows",
                () =>
                {
                    uint color = Document.Get("hairColor");
                    Change(
                        document => document.Set("eyebrowColor", color));
                });

            return;
        }

        var parts = new HBoxContainer();
        var hairOptions = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        hairOptions.AddThemeConstantOverride("separation", PropertiesSeparation);
        parts.AddThemeConstantOverride("separation", HairPartSeparation);
        _properties.AddChild(parts);
        string[] partNames = ["Front", "Sides", "Back", "Extra"];
        for (int part = 0; part < HairPartCount; part++)
        {
            int hairKind = part;
            var button = new Button
            {
                Text = partNames[part],
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new(0, HairPartButtonHeight),
                MouseDefaultCursorShape = CursorShape.PointingHand
            };
            bool selected = part == _hairPartIndex;
            var style = NavigationStyle(selected);
            button.AddThemeStyleboxOverride("normal", style);
            parts.AddChild(button);
            button.Pressed += () =>
            {
                if (_hairPartIndex == hairKind)
                {
                    return;
                }
                _hairPartIndex = hairKind;
                _hairSearch = "";
                CloseCreatorPopover(false);
                foreach (var tab in parts.GetChildren().OfType<Button>())
                {
                    var tabStyle = NavigationStyle(tab == button);
                    tab.AddThemeStyleboxOverride("normal", tabStyle);
                }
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

    private void BuildHairOptions()
    {
        var styles = CreatorCatalog.Hairs(_hairPartIndex);
        var choices = styles.Select(
            hair => new CreatorCatalog.Choice(hair.Id, hair.Name)).ToList();
        string hairKey = $"hair{_hairPartIndex}";
        int selectedHairId = (int)Document.Get(hairKey);
        CatalogChoices(
            "Hairstyle",
            hairKey,
            choices,
            selectedHairId,
            hairId =>
            {
                uint hairValue = (uint)hairId;
                Change(
                    document => document.Set(hairKey, hairValue));
            });
        string adjustKey = $"hairAdjust{_hairPartIndex}";
        FieldSlider(adjustKey);
        string flipKey = $"hairFlip{_hairPartIndex}";
        var flip = new CheckBox
        {
            Text = "Flip",
            ButtonPressed = Document.Get(flipKey) != 0
        };
        _properties.AddChild(flip);
        flip.Toggled += enabled =>
        {
            uint flipFlag = enabled ? 1u : 0u;
            Change(
                document => document.Set(flipKey, flipFlag));
        };
    }

    private VBoxContainer? _clothingOptions;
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
        var caption = Text(copyRow, "Copy to", ChromeControlFontSize);
        caption.CustomMinimumSize = new(InlineFieldLabelWidth, 0);
        caption.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        copyRow.AddChild(destination);
        RefreshDestination();
        var copy = new Button
        {
            Text = "Copy",
            TooltipText = "Copy this use case’s outfit, colors, patterns and mesh visibility",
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
        var member = Document.ToMember();
        var styles = OriginalWardrobeCatalog.Styles(member, Assets.Instance.ReadMember, Assets.Instance.MemberPacks)
            .OrderBy(
                style => style.Id)
            .ToList();
        int selected = Document.Wardrobe[_useCase].Style;
        if (Section == CreatorSection.Outfit)
        {
            global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> outfitChoices = styles.Select(
                style =>
                    {
                        int outfitId = style.Id;
                        string outfitLabel = $"Outfit {style.Id:00}";

                        return new CreatorCatalog.Choice(outfitId, outfitLabel);
                    }).ToList();
            CatalogChoices(
                "Outfit",
                "outfit",
                outfitChoices,
                selected,
                outfitId =>
            {
                Change(
                    d =>
                    {
                        var selectedStyle = styles.First(
                            style => style.Id == outfitId);
                        d.Wardrobe[_useCase] = d.Wardrobe[_useCase].SelectStyle(selectedStyle);
                    });
                RefreshClothingOptions();
            });
        }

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
        global::AAReborn.Characters.RosterMember member = Document.ToMember();
        var styles = OriginalWardrobeCatalog.Styles(member, Assets.Instance.ReadMember, Assets.Instance.MemberPacks);
        int selected = Document.Wardrobe[_useCase].Style;
        var style = styles.FirstOrDefault(
            candidateStyle => candidateStyle.Id == selected);
        if (style is null)
        {
            Hint("This outfit is not installed. Its saved settings are preserved.");

            return;
        }
        var useCase = (WardrobeSlot)_useCase;
        var outfit = Document.Wardrobe[(int)useCase];
        if (Section == CreatorSection.Outfit)
        {
            if (style.SelectableSocks)
            {
                global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> sockChoices = (Document.Gender == 0 ? new[]
                    {
                        "None",
                        "Socks"
                    } : new[]
                    {
                        "None",
                        "Knee socks",
                        "Short socks",
                        "Loose socks",
                        "Ankle socks"
                    }).Select(
                        (sockLabel, socksId) => new CreatorCatalog.Choice(socksId, sockLabel)).ToList();
                int selectedSocksId = outfit.Socks;
                Choice(
                    "Socks",
                    sockChoices,
                    selectedSocksId,
                    socksId => Change(
                        d => d.Wardrobe[(int)useCase] = d.Wardrobe[(int)useCase] with { Socks = (byte)socksId }));
            }
            else
            {
                Hint("Socks are fixed by this outfit. Choose another outfit to change them.");
            }
            // The native wardrobe stores indoor and outdoor shoe
            // choices independently. Unknown imported IDs remain visible via Choice.
            int shoeChoiceCount = Document.Gender == 0 ? MaleShoeChoiceCount : FemaleShoeChoiceCount;
            var shoes = Enumerable.Range(0, shoeChoiceCount)
                .Select(
                    shoeId =>
                    {
                        int shoeChoiceId = shoeId;
                        string shoeLabel = shoeId == 0 ? "None" : $"Shoes {shoeId}";

                        return new CreatorCatalog.Choice(shoeChoiceId, shoeLabel);
                    })
                .ToList();
            global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> indoorShoeChoices = shoes;
            int selectedIndoorShoesId = outfit.IndoorShoes;
            Choice(
                "Indoor shoes",
                indoorShoeChoices,
                selectedIndoorShoesId,
                indoorShoesId => Change(
                    d => d.Wardrobe[(int)useCase] = d.Wardrobe[(int)useCase] with { IndoorShoes = (byte)indoorShoesId }));
            global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> outdoorShoeChoices = shoes;
            int selectedOutdoorShoesId = outfit.OutdoorShoes;
            Choice(
                "Outdoor shoes",
                outdoorShoeChoices,
                selectedOutdoorShoesId,
                outdoorShoesId => Change(
                    d => d.Wardrobe[(int)useCase] = d.Wardrobe[(int)useCase] with { OutdoorShoes = (byte)outdoorShoesId }));
        }
        if (Section == CreatorSection.Outfit && style.Skirt && selected != WardrobeOutfit.SkirtFlagExemptStyle)
        {
            global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> skirtLengthChoices = [new(0, "Long"), new(1, "Short")];
            int selectedSkirtLength = outfit.SkirtLength;
            Choice(
                "Skirt length",
                skirtLengthChoices,
                selectedSkirtLength,
                skirtLength => Change(
                    d => d.Wardrobe[(int)useCase] = d.Wardrobe[(int)useCase] with { SkirtLength = (byte)skirtLength }));
        }

        string[] parts = ["Top 1", "Top 2", "Top 3", "Top 4", "Bottom 1", "Bottom 2", "Underwear", "Socks", "Indoor shoes", "Outdoor shoes"];
        for (int palettePartIndex = 0; Section == CreatorSection.Colors && palettePartIndex < parts.Length; palettePartIndex++)
        {
            if ((style.EditableParts & (1 << palettePartIndex)) == 0)
            {
                continue;
            }

            int part = palettePartIndex;
            ColorControl(
                parts[palettePartIndex],
                outfit.Palette[part],
                rgb => Change(
                    d => d.Wardrobe[(int)useCase] = d.Wardrobe[(int)useCase].WithColor(part, rgb)));
        }
        if (Section != CreatorSection.Outfit)
        {
            return;
        }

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
            global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> patternChoices = patterns.Select(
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

    private void NumberedChoice(string key, int choiceCount)
    {
        var field = CreatorDocument.Fields.First(
            f => f.Key == key);
        string fieldLabel = field.Label;
        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> fieldChoices = Enumerable.Range(0, choiceCount)
                .Select(
                    choiceId =>
                    {
                        int catalogChoiceId = choiceId;
                        string choiceLabel = key == "glasses" && choiceId == 0 ? "None" : $"{field.Label} {choiceId + 1}";

                        return new CreatorCatalog.Choice(catalogChoiceId, choiceLabel);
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
                    global::AAReborn.Characters.Creator.CreatorDocument choiceDocument = d;
                    string fieldKey = key;
                    uint choiceValue = (uint)choiceId;
                    choiceDocument.Set(fieldKey, choiceValue);
                }));
    }

    private void FieldSlider(string key)
    {
        var field = CreatorDocument.Fields.First(
            f => f.Key == key);
        var row = new HBoxContainer();
        _properties.AddChild(row);
        string caption = Section == CreatorSection.Chest ? field.Label.Replace("Chest ", "") : field.Label;
        caption = char.ToUpperInvariant(caption[0]) + caption[1..];
        var label = Text(row, caption, ChromeControlFontSize);
        label.CustomMinimumSize = new(SliderLabelWidth, CreatorRowHeight);
        label.VerticalAlignment = VerticalAlignment.Center;
        var slider = new HSlider
        {
            MinValue = 0,
            MaxValue = field.Maximum,
            Step = 1,
            Value = Document.Get(key),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new(SliderWidth, CreatorRowHeight)
        };
        var valueInput = new SpinBox
        {
            MinValue = 0,
            MaxValue = field.Maximum,
            Step = 1,
            Value = Document.Get(key),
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
                    global::AAReborn.Characters.Creator.CreatorDocument sliderDocument = d;
                    string sliderFieldKey = key;
                    uint sliderFieldValue = (uint)sliderValue;
                    sliderDocument.Set(sliderFieldKey, sliderFieldValue);
                });
        };
        valueInput.ValueChanged += inputValue =>
        {
            slider.SetValueNoSignal(inputValue);
            Change(
                d =>
                {
                    global::AAReborn.Characters.Creator.CreatorDocument inputDocument = d;
                    string inputFieldKey = key;
                    uint inputFieldValue = (uint)inputValue;
                    inputDocument.Set(inputFieldKey, inputFieldValue);
                });
        };
    }

    private void ColorField(string key)
    {
        string colorLabel = CreatorDocument.Fields.First(
            f => f.Key == key).Label;
        uint currentColor = Document.Get(key);
        ColorControl(
            colorLabel,
            currentColor,
            selectedColor => Change(
                d => d.Set(key, selectedColor)));
    }

    private void ColorControl(string label, uint packedColor, Action<uint> changed)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", ChoiceRowSeparation);
        _properties.AddChild(row);
        var text = Text(row, label);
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
        byte red = (byte)(packedColor >> 16);
        byte green = (byte)(packedColor >> 8);
        byte blue = (byte)packedColor;
        var color = Color.Color8(red, green, blue);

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
            var content = OpenCreatorPopover(swatch, ColorPopoverSize);
            content.AccessibilityName = label;
            var picker = new ColorPicker
            {
                Color = color,
                EditAlpha = false,
                ColorModesVisible = false,
                SlidersVisible = false,
                SamplerVisible = false,
                PresetsVisible = false,
                HexVisible = true
            };
            picker.AddThemeConstantOverride("sv_width", CompactColorWidth);
            picker.AddThemeConstantOverride("sv_height", CompactColorHeight);
            picker.AddThemeConstantOverride("h_width", CompactHueWidth);
            content.AddChild(picker);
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
            global::Godot.OptionButton choicePicker = select;
            string unavailableLabel = $"Unavailable ({selected})";
            choicePicker.AddItem(unavailableLabel, selected);
            select.SetItemDisabled(at, true);
        }
        select.Select(at);
        select.ItemSelected += itemIndex =>
        {
            global::System.Action<int> selectionChanged = changed;
            global::Godot.OptionButton choicePicker = select;
            int selectedItemIndex = (int)itemIndex;
            int selectedChoiceId = choicePicker.GetItemId(selectedItemIndex);
            selectionChanged(selectedChoiceId);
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
        GroupTitle("Body details");
        if (Document.Gender == 1)
        {
            NumberedChoice("nippleType", NippleTypeChoiceCount);
            FieldSlider("areolaSize");
        }

        NumberedChoice("nippleColor", NippleColorChoiceCount);
        FieldSlider("nippleOpacity");
        GroupTitle("Body hair");
        NumberedChoice("pubicShape", PubicShapeChoiceCount);
        FieldSlider("pubicOpacity");
        ColorField("pubicColor");
        GroupTitle("Body texture");
        NumberedChoice("mosaic", MosaicChoiceCount);
    }

    private void BuildBodyChest()
    {
        GroupTitle("Shape and proportions");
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

        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> softnessChoices = [new(0, "Soft"), new(1, "Medium"), new(2, "Hard")];
        int selectedSoftness = (int)Document.Get("chestSoftness");
        Choice(
            "Softness",
            softnessChoices,
            selectedSoftness,
            softnessId => Change(
                d =>
        {
            global::AAReborn.Characters.Creator.CreatorDocument softnessDocument = d;
            uint softnessValue = (uint)softnessId;
            softnessDocument.Set("chestSoftness", softnessValue);
        }));
    }

    private void BuildBodyFigure()
    {
        string height = Document.Gender == 0 ? "maleHeight" : "height";
        string heightLabel = Document.Gender == 0 ? "Body type" : "Height";
        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> heightChoices = Document.Gender == 0 ? [new(0, "Delicate"), new(1, "Normal"), new(2, "Tall"), new(3, "Large build")] : [new(0, "Lowest"), new(1, "Normal"), new(2, "Highest")];
        int selectedHeight = (int)Document.Get(height);
        Choice(
            heightLabel,
            heightChoices,
            selectedHeight,
            heightId => Change(
                d =>
        {
            global::AAReborn.Characters.Creator.CreatorDocument heightDocument = d;
            string heightFieldKey = height;
            uint heightValue = (uint)heightId;
            heightDocument.Set(heightFieldKey, heightValue);
        }));
        if (Document.Gender == 1)
        {
            global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> figureChoices = [new(0, "Thin"), new(1, "Normal"), new(2, "Chubby")];
            int selectedFigure = (int)Document.Get("figure");
            Choice(
                "Build",
                figureChoices,
                selectedFigure,
                figureId => Change(
                    d =>
            {
                global::AAReborn.Characters.Creator.CreatorDocument figureDocument = d;
                uint figureValue = (uint)figureId;
                figureDocument.Set("figure", figureValue);
            }));
        }

        if (Document.Gender == 1)
        {
            FieldSlider("waist");
        }
    }

    private void BuildPersonalityVoice()
    {
        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> personalityChoices = CreatorCatalog.Personalities(Document.Gender);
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
                global::AAReborn.Characters.Creator.CreatorDocument personalityDocument = d;
                uint personalityValue = (uint)personalityId;
                personalityDocument.Set("personality", personalityValue);
            });
            PlayVoicePreview();
        },
            PlayVoicePreview);
        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> pitchChoices = [new(0, "Lowest"), new(1, "Low"), new(2, "Normal"), new(3, "High"), new(4, "Highest")];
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
                global::AAReborn.Characters.Creator.CreatorDocument pitchDocument = d;
                uint pitchValue = (uint)pitchId;
                pitchDocument.Set("voicePitch", pitchValue);
            });
            PlayVoicePreview();
        },
            PlayVoicePreview);
    }

    private void BuildPersonalityCharacter()
    {
        foreach (string key in new[]
        {
        "intelligence",
        "strength"
    }

        )
        {
            string statisticLabel = CreatorDocument.Fields.First(
                f => f.Key == key).Label;
            global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> statisticTierChoices = [new(0, "Very low"), new(1, "Low"), new(2, "Average"), new(3, "High"), new(4, "Very high")];
            int selectedStatisticTier = (int)Document.Get(key);
            Choice(
                statisticLabel,
                statisticTierChoices,
                selectedStatisticTier,
                statisticTier => Change(
                    d => d.SetStatistic(key, statisticTier)));
        }

        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> sociabilityChoices = [new(0, "Very low"), new(1, "Low"), new(2, "Average"), new(3, "High"), new(4, "Very high")];
        int selectedSociability = (int)Document.Get("sociability");
        Choice(
            "Sociability",
            sociabilityChoices,
            selectedSociability,
            sociabilityId => Change(
                d =>
        {
            global::AAReborn.Characters.Creator.CreatorDocument sociabilityDocument = d;
            uint sociabilityValue = (uint)sociabilityId;
            sociabilityDocument.Set("sociability", sociabilityValue);
        }));
        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> fightingStyleChoices = [new(0, "All-out"), new(1, "One blow"), new(2, "Exotic")];
        int selectedFightingStyle = (int)Document.Get("fightingStyle");
        Choice(
            "Fighting style",
            fightingStyleChoices,
            selectedFightingStyle,
            fightingStyleId => Change(
                d =>
        {
            global::AAReborn.Characters.Creator.CreatorDocument fightingStyleDocument = d;
            uint fightingStyleValue = (uint)fightingStyleId;
            fightingStyleDocument.Set("fightingStyle", fightingStyleValue);
        }));
        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> virtueChoices = [new(0, "Lowest"), new(1, "Low"), new(2, "Normal"), new(3, "High"), new(4, "Highest")];
        int selectedVirtue = (int)Document.Get("virtue");
        Choice(
            "Virtue",
            virtueChoices,
            selectedVirtue,
            virtueId => Change(
                d =>
        {
            global::AAReborn.Characters.Creator.CreatorDocument virtueDocument = d;
            uint virtueValue = (uint)virtueId;
            virtueDocument.Set("virtue", virtueValue);
        }));
        global::System.Collections.Generic.List<global::AAReborn.Characters.Creator.CreatorCatalog.Choice> orientationChoices = [new(0, "Straight"), new(1, "Leans straight"), new(2, "Bisexual"), new(3, "Leans gay"), new(4, "Gay")];
        int selectedOrientation = (int)Document.Get("orientation");
        Choice(
            "Orientation",
            orientationChoices,
            selectedOrientation,
            orientationId => Change(
                d =>
        {
            global::AAReborn.Characters.Creator.CreatorDocument orientationDocument = d;
            uint orientationValue = (uint)orientationId;
            orientationDocument.Set("orientation", orientationValue);
        }));
    }

    private void BuildPersonalityTraits()
    {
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
        _properties.AddChild(new HSeparator());
        _properties.AddChild(rainbow);
        _properties.AddChild(new HSeparator());

        Hint("Choose any number of traits.");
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
                    global::Godot.Button traitButton = traitControl.Button;
                    bool traitEnabled = Document.Get(traitControl.Key) != 0;
                    traitButton.SetPressedNoSignal(traitEnabled);
                }
            };
        }
    }
}
