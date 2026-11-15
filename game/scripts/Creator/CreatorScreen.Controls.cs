using System.Buffers.Binary;
using Godot;

public partial class CreatorScreen
{
    private const int GroupTitleFontSize = 16;
    private const int IrisShapeChoiceCount = 4;
    private const int EyeTextureChoiceCount = 7;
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
    private const int MosaicChoiceCount = 6;
    private const int ChestShapeChoiceCount = 4;
    private const int DescriptionEditHeight = 170;
    private const int CreatorDescriptionMaximumCharacters = 4096;
    private const int CreatorControlHeight = 34;
    private const int ColorPickerHeight = 300;
    private const int HairPartCount = 4;
    private const int HairPropertiesSeparation = 10;
    private const int HairPartSeparation = 6;
    private const int HairPartButtonHeight = 30;
    private const int HairSearchHeight = 28;
    private const int HairTileSize = 96;
    private const int HairCaptionLeft = -25;
    private const int HairCaptionTop = -17;
    private const int CreatorSocksOffset = 5;
    private const int CreatorIndoorShoesOffset = 6;
    private const int CreatorOutdoorShoesOffset = 7;
    private const int CreatorSkirtLengthOffset = 4;
    private const int CreatorPaletteOffset = 8;
    private const int CreatorSkirtFlagExemptStyle = 3;
    private const int MaleShoeChoiceCount = 4;
    private const int FemaleShoeChoiceCount = 5;
    private const int MinimumSelectablePatternCount = 2;
    private const int SliderLabelWidth = 88;
    private const int SliderWidth = 90;
    private const int SliderNumberWidth = 54;
    private const int CreatorRowHeight = 30;
    private const int ChoiceRowSeparation = 8;
    private const int RgbHexInputLength = 7;
    private const int TraitGridColumns = 2;
    private const int TraitHorizontalSeparation = 6;
    private const int TraitVerticalSeparation = 8;
    private static readonly Vector2 ColorControlInitialSize = new(82, 32);
    private static readonly Vector2 ColorControlSize = new(46, 30);
    private static readonly Vector2 ColorHexSize = new(78, 30);
    private static readonly Vector2 VoiceReplaySize = new(34, 34);
    private static readonly Vector2 TraitButtonSize = new(145, 34);

    private void BuildFaceShape()
    {
        global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions = CreatorCatalog.Faces(Document.Gender);
        int computedSelected = (int)Document.Get("face");
        CatalogChoices(
            "Face type",
            "face",
            computedOptions,
            computedSelected,
            id => Change(
                d =>
            {
                global::CreatorDocument receiverD2 = d;
                uint computedFace2 = (uint)id;
                receiverD2.Set("face", computedFace2);
            }));
        GroupTitle("Eye proportions");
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
    }

    private void BuildFaceEyes()
    {
        CatalogField("irisShape", IrisShapeChoiceCount);
        CatalogField("eyeTexture", EyeTextureChoiceCount);
        CatalogField("eyeHighlight", EyeHighlightChoiceCount);
        GroupTitle("Eye color");
        ColorField("leftEyeColor");
        ColorField("rightEyeColor");
        ActionButton(
            "Copy left eye color to both eyes",
            () => Change(
                d =>
                {
                    global::CreatorDocument receiverD3 = d;
                    uint computedRightEyeColor = d.Get("leftEyeColor");
                    receiverD3.Set("rightEyeColor", computedRightEyeColor);
                },
                true));
        GroupTitle("Iris proportions");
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
                    global::CreatorDocument receiverD4 = d;
                    uint computedHairColor = d.Get("eyebrowColor");
                    receiverD4.Set("hairColor", computedHairColor);
                }));
    }

    private void BuildFaceDetails()
    {
        NumberedChoice("glasses", GlassesChoiceCount);
        ColorField("glassesColor");
        if (Document.Gender == 1)
        {
            GroupTitle("Eyelids and lashes");
            NumberedChoice("eyelid", EyelidChoiceCount);
            NumberedChoice("upperLash", LashChoiceCount);
            NumberedChoice("lowerLash", LashChoiceCount);
            GroupTitle("Moles");
            for (int i = 0; i < MoleFieldCount; i++)
            {
                string key = $"mole{i}";
                var field = CreatorDocument.Fields.First(
                    f => f.Key == key);
                var check = new CheckBox
                {
                    Text = field.Label,
                    ButtonPressed = Document.Get(key) != 0
                };
                _properties.AddChild(check);
                check.Toggled += enabled => Change(
                    d =>
                    {
                        global::CreatorDocument receiverD5 = d;
                        string computedKey10 = key;
                        uint computedValue14 = enabled ? 1u : 0u;
                        receiverD5.Set(computedKey10, computedValue14);
                    });
            }
            GroupTitle("Lips");
            NumberedChoice("lipColor", LipColorChoiceCount);
            FieldSlider("lipOpacity");
        }
    }
    private bool _outdoorShoes;

    private void BuildProperties()
    {
        SavePropertyScroll();
        _history.EndGesture();
        _continuousControls.Clear();
        ClearCatalogThumbnails();
        _hairButtons.Clear();
        _hairScroll = null;
        foreach (Node child in _properties.GetChildren())
        {
            _properties.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var (name, button) in _categories)
        {
            global::Godot.Button receiverButton = button;
            global::Godot.StringName computedName = "normal";
            bool computedSelected17 = name == _category;
            global::Godot.StyleBox computedStylebox = NavigationStyle(computedSelected17);
            receiverButton.AddThemeStyleboxOverride(computedName, computedStylebox);
        }

        _properties.AddThemeConstantOverride("separation", PropertiesSeparation);
        BuildSections();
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
        }
        RestorePropertyScroll();
    }

    private void BuildIdentity()
    {
        string computedMessage = Document.Gender == 0 ? "Male" : "Female";
        Hint(computedMessage);
        EditName(
            "Family name",
            Document.Family,
            (d, s) => d.Family = s,
            () => CreatorNames.RandomFamily(Document.Gender));
        EditName(
            "Given name",
            Document.Given,
            (d, s) => d.Given = s,
            () => CreatorNames.RandomGiven(Document.Gender));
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
        Hint("Save writes an AAReborn card. Imported original cards are kept unchanged.");
    }

    private void EditText(string label, string value, Action<CreatorDocument, string> changed)
    {
        Text(_properties, label);
        var edit = new LineEdit
        {
            Text = value,
            MaxLength = CatalogMaximumNameCharacters,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        _properties.AddChild(edit);
        edit.TextChanged += text =>
        {
            _history.Change(
                d => changed(d, text));
            RefreshHistory();
        };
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
            default:
                return;
        }
    }

    private void BuildBody()
    {
        switch (Section)
        {
            case CreatorSection.Skin:
                ExpandedColor("skinColor");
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
            default:
                BuildPersonalityTraits();
                break;
        }
    }

    private void ActionButton(string label, Action action)
    {
        var button = new Button
        {
            Text = label,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        _properties.AddChild(button);
        button.Pressed += action;
    }

    private void GroupTitle(string title)
    {
        var line = new HSeparator();
        _properties.AddChild(line);
        Text(_properties, title, GroupTitleFontSize);
    }

    private void ExpandedColor(string key)
    {
        string computedTitle = CreatorDocument.Fields.First(
            f => f.Key == key).Label;
        GroupTitle(
            computedTitle);
        var picker = new ColorPicker();
        byte red = (byte)(Document.Get(key) >> 16);
        byte green = (byte)(Document.Get(key) >> 8);
        byte blue = (byte)Document.Get(key);
        picker.Color = Color.Color8(red, green, blue);
        picker.EditAlpha = false;
        picker.ColorModesVisible = false;
        picker.PresetsVisible = true;
        picker.CanAddSwatches = true;
        picker.CustomMinimumSize = new(0, ColorPickerHeight);
        picker.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _properties.AddChild(picker);
        _continuousControls.Add(picker);
        picker.ColorChanged += c => Change(
            d =>
            {
                global::CreatorDocument receiverD6 = d;
                string computedKey11 = key;
                uint computedValue15 = 0xff000000 | (uint)c.R8 << 16 | (uint)c.G8 << 8 | (uint)c.B8;
                receiverD6.Set(computedKey11, computedValue15);
            });
    }

    private void BuildHair()
    {
        if (Section == CreatorSection.Color)
        {
            ExpandedColor("hairColor");
            ActionButton(
                "Copy hair color to eyebrows",
                () => Change(
                    d =>
                    {
                        global::CreatorDocument receiverD7 = d;
                        uint computedEyebrowColor = d.Get("hairColor");
                        receiverD7.Set("eyebrowColor", computedEyebrowColor);
                    }));

            return;
        }
        _properties.AddThemeConstantOverride("separation", HairPropertiesSeparation);
        var parts = new HBoxContainer();
        parts.AddThemeConstantOverride("separation", HairPartSeparation);
        _properties.AddChild(parts);
        string[] partNames = ["Front", "Sides", "Back", "Extra"];
        for (int part = 0; part < HairPartCount; part++)
        {
            int kind = part;
            var button = new Button
            {
                Text = partNames[part],
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new(0, HairPartButtonHeight)
            };
            global::Godot.Button receiverButton2 = button;
            global::Godot.StringName computedName2 = "normal";
            global::Godot.Color computedColor4 = part == _hairKind ? new Color("3c414d") : new Color("292c34");
            global::Godot.Color? computedBorder3 = part == _hairKind ? Accent : new Color("4c505a");
            global::Godot.StyleBox computedStylebox2 = Box(computedColor4, computedBorder3);
            receiverButton2.AddThemeStyleboxOverride(computedName2, computedStylebox2);
            parts.AddChild(button);
            button.Pressed += () =>
            {
                _hairKind = kind;
                _hairSearch = "";
                BuildProperties();
            };
        }
        var search = new LineEdit
        {
            PlaceholderText = "Search hairstyles",
            Text = _hairSearch,
            ClearButtonEnabled = true,
            CustomMinimumSize = new(0, HairSearchHeight)
        };
        _properties.AddChild(search);
        search.TextSubmitted += value =>
        {
            _hairSearch = value.Trim();
            BuildProperties();
        };
        var styles = CreatorCatalog.Hairs(_hairKind)
            .Where(
                h => _hairSearch.Length == 0 || h.Name.Contains(_hairSearch, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var hairScroll = new ScrollContainer
        {
            Name = "HairStylesScroll"
        };
        float availableHairHeight = Size.Y - HairScrollReservedHeight;
        float hairHeight = Mathf.Max(MinimumHairScrollHeight, availableHairHeight);
        hairScroll.CustomMinimumSize = new(0, hairHeight);
        hairScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        hairScroll.VerticalScrollMode = ScrollContainer.ScrollMode.Auto;
        _hairScroll = hairScroll;
        _properties.AddChild(_hairScroll);
        var grid = new GridContainer
        {
            Columns = CatalogGridColumns
        };
        grid.AddThemeConstantOverride("h_separation", CatalogGridSeparation);
        grid.AddThemeConstantOverride("v_separation", CatalogGridSeparation);
        _hairScroll.AddChild(grid);
        foreach (var hair in styles)
        {
            int id = hair.Id, kind = _hairKind;
            var column = new VBoxContainer
            {
                CustomMinimumSize = new(HairTileSize, 0)
            };
            grid.AddChild(column);
            var button = new Button
            {
                Name = $"Hair{kind}_{id}",
                CustomMinimumSize = new(HairTileSize, HairTileSize),
                ExpandIcon = true,
                Text = hair.Model.Length == 0 ? "None" : "...",
                AccessibilityName = hair.Name
            };
            column.AddChild(button);
            _hairButtons.Add((button, hair, kind));
            if (hair.Model.Length != 0)
            {
                global::Godot.Button computedButton = button;
                string computedField = $"hair{kind}";
                RegisterCatalogThumbnail(
                    computedButton,
                    computedField,
                    id,
                    1,
                    _hairScroll);
            }

            global::Godot.Node computedParent = button;
            string computedText = hair.Id.ToString("00");
            var caption = Text(computedParent, computedText, CatalogCaptionFontSize);
            caption.MouseFilter = MouseFilterEnum.Ignore;
            caption.Modulate = new Color("e0e1e5");
            caption.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
            caption.OffsetLeft = HairCaptionLeft;
            caption.OffsetTop = HairCaptionTop;
            caption.OffsetRight = CatalogCaptionRight;
            caption.OffsetBottom = CatalogCaptionBottom;
            caption.HorizontalAlignment = HorizontalAlignment.Right;
            button.Pressed += () => PreserveCatalogSelection(
                () =>
                {
                    Change(
                        d =>
                        {
                            global::CreatorDocument receiverD8 = d;
                            string computedKey12 = $"hair{kind}";
                            uint computedValue16 = (uint)id;
                            receiverD8.Set(computedKey12, computedValue16);
                        });
                    RefreshHairSelection();
                });
        }
        RefreshHairSelection();
        _hairScroll.GetVScrollBar().ValueChanged += _ => ScheduleCatalogThumbnails();
        string computedKey = $"hairAdjust{_hairKind}";
        FieldSlider(computedKey);
        var flip = new CheckBox
        {
            Text = "Flip"
        };
        string flipKey = $"hairFlip{_hairKind}";
        flip.ButtonPressed = Document.Get(flipKey) != 0;
        _properties.AddChild(flip);
        flip.Toggled += enabled => Change(
            d =>
            {
                global::CreatorDocument receiverD9 = d;
                string computedKey13 = $"hairFlip{_hairKind}";
                uint computedValue17 = enabled ? 1u : 0u;
                receiverD9.Set(computedKey13, computedValue17);
            });
        _thumbnailDelay = ThumbnailLoadDelaySeconds;
    }

    private void RefreshHairSelection()
    {
        foreach (var item in _hairButtons)
        {
            global::Godot.Button receiverButton3 = item.Button;
            global::Godot.StringName computedName3 = "normal";
            string hairKey = $"hair{item.Kind}";
            global::Godot.StyleBox computedStylebox3 = Document.Get(hairKey) == item.Hair.Id
                ? ThumbnailStyle(true) : ThumbnailStyle(false);
            receiverButton3.AddThemeStyleboxOverride(computedName3, computedStylebox3);
        }
    }
    private VBoxContainer? _clothingOptions;

    private void BuildClothing()
    {
        List<CreatorCatalog.Choice> useCases =
        [
            new((int)WardrobeSlot.Uniform, "Uniform"),
            new((int)WardrobeSlot.Sports, "Sports"),
            new((int)WardrobeSlot.Swimsuit, "Swimsuit"),
            new((int)WardrobeSlot.Club, "Club"),
        ];

        void SelectUseCase(int id)
        {
            _useCase = id;
            BuildProperties();
            QueuePreview();
        }

        Choice(
            "Use case",
            useCases,
            _useCase,
            SelectUseCase);

        var member = Document.ToMember();
        var styles = WardrobeFile.Styles(member)
            .OrderBy(
                style => style.Id)
            .ToList();
        int selected = WardrobeFile.StyleId(Document.Wardrobe, _useCase);
        if (Section == CreatorSection.Outfit)
        {
            global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions2 = styles.Select(
                style =>
                    {
                        int computedId5 = style.Id;
                        string computedName22 = $"Outfit {style.Id:00}";

                        return new CreatorCatalog.Choice(computedId5, computedName22);
                    }).ToList();
            CatalogChoices(
                "Outfit",
                "outfit",
                computedOptions2,
                selected,
                id =>
            {
                Change(
                    d =>
                    {
                        byte[] wardrobe = d.Wardrobe;
                        int recordOffset = _useCase * WardrobeFile.RecordSize;
                        var record = wardrobe.AsSpan(recordOffset, WardrobeFile.RecordSize);
                        var selectedStyle = styles.First(
                            style => style.Id == id);
                        WardrobeFile.SetStyle(record, selectedStyle);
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

        foreach (Node child in _clothingOptions.GetChildren())
        {
            _clothingOptions.RemoveChild(child);
            child.QueueFree();
        }
        var parent = _properties;
        try
        {
            _properties = _clothingOptions;
            BuildClothingOptions();
        }
        finally
        {
            _properties = parent;
        }
    }

    private void BuildClothingOptions()
    {
        if (Section == CreatorSection.Meshes)
        {
            BuildClothingMeshes();

            return;
        }
        global::RosterMember computedMember = Document.ToMember();
        var styles = WardrobeFile.Styles(computedMember);
        int selected = WardrobeFile.StyleId(Document.Wardrobe, _useCase);
        var style = styles.FirstOrDefault(
            s => s.Id == selected);
        if (style is null)
        {
            Hint("This outfit is not installed. Its saved settings are preserved.");

            return;
        }
        int offset = _useCase * WardrobeFile.RecordSize;
        if (Section == CreatorSection.Outfit)
        {
            if (style.SelectableSocks)
            {
                global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions3 = (Document.Gender == 0 ? new[]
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
                        (s, i) => new CreatorCatalog.Choice(i, s)).ToList();
                int computedSelected2 = Document.Wardrobe[offset + CreatorSocksOffset];
                Choice(
                    "Socks",
                    computedOptions3,
                    computedSelected2,
                    id => Change(
                        d => d.Wardrobe[offset + CreatorSocksOffset] = (byte)id));
            }
            else
            {
                Hint("Socks are fixed by this outfit. Choose another outfit to change them.");
            }
            // These IDs match CharacterModel.LegFrame; the native wardrobe stores both
            // choices independently. Unknown imported IDs remain visible via Choice.
            int shoeChoiceCount = Document.Gender == 0 ? MaleShoeChoiceCount : FemaleShoeChoiceCount;
            var shoes = Enumerable.Range(0, shoeChoiceCount)
                .Select(
                    id =>
                    {
                        int computedId6 = id;
                        string computedName23 = id == 0 ? "None" : $"Shoes {id}";

                        return new CreatorCatalog.Choice(computedId6, computedName23);
                    })
                .ToList();
            global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions4 = shoes;
            int computedSelected3 = Document.Wardrobe[offset + CreatorIndoorShoesOffset];
            Choice(
                "Indoor shoes",
                computedOptions4,
                computedSelected3,
                id => Change(
                    d => d.Wardrobe[offset + CreatorIndoorShoesOffset] = (byte)id));
            global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions5 = shoes;
            int computedSelected4 = Document.Wardrobe[offset + CreatorOutdoorShoesOffset];
            Choice(
                "Outdoor shoes",
                computedOptions5,
                computedSelected4,
                id => Change(
                    d => d.Wardrobe[offset + CreatorOutdoorShoesOffset] = (byte)id));
        }
        if (Section == CreatorSection.Outfit && style.Skirt && selected != CreatorSkirtFlagExemptStyle)
        {
            global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions6 = [new(0, "Long"), new(1, "Short")];
            int computedSelected5 = Document.Wardrobe[offset + CreatorSkirtLengthOffset];
            Choice(
                "Skirt length",
                computedOptions6,
                computedSelected5,
                id => Change(
                    d => d.Wardrobe[offset + CreatorSkirtLengthOffset] = (byte)id));
        }

        string[] parts = ["Top 1", "Top 2", "Top 3", "Top 4", "Bottom 1", "Bottom 2", "Underwear", "Socks", "Indoor shoes", "Outdoor shoes"];
        for (int i = 0; Section == CreatorSection.Colors && i < parts.Length; i++)
        {
            if ((style.EditableParts & (1 << i)) == 0)
            {
                continue;
            }

            int part = i;
            int at = offset + CreatorPaletteOffset + part * sizeof(uint);
            string computedLabel = parts[i];
            var partBytes = Document.Wardrobe.AsSpan(at);
            uint computedValue = BinaryPrimitives.ReadUInt32LittleEndian(partBytes);
            ColorControl(
                computedLabel,
                computedValue,
                rgb => Change(
                    d =>
                    {
                        var target = d.Wardrobe.AsSpan(at);
                        BinaryPrimitives.WriteUInt32LittleEndian(target, rgb);
                    }));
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

            var patternRecord = Document.Wardrobe.AsSpan(offset, WardrobeFile.RecordSize);
            int pattern = WardrobePatterns.Read(patternRecord, skirt).Id;
            string computedLabel2 = skirt ? "Skirt texture" : "Underwear texture";
            string field = skirt ? "skirtPattern" : "underwearPattern";
            global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions7 = patterns.Select(
                p => new CreatorCatalog.Choice(p.Id, p.Label)).ToList();
            CatalogChoices(
                computedLabel2,
                field,
                computedOptions7,
                pattern,
                id => Change(
                    d =>
                    {
                        var record = d.Wardrobe.AsSpan(offset, WardrobeFile.RecordSize);
                        var settings = WardrobePatterns.Read(record, skirt) with
                        {
                            Id = id
                        };
                        WardrobePatterns.Write(record, skirt, settings);
                    }),
                selected);
        }
    }

    private void NumberedChoice(string key, int count)
    {
        var field = CreatorDocument.Fields.First(
            f => f.Key == key);
        string computedLabel3 = field.Label;
        global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions8 = Enumerable.Range(0, count)
                .Select(
                    id =>
                    {
                        int computedId7 = id;
                        string computedName24 = key == "glasses" && id == 0 ? "None" : $"{field.Label} {id + 1}";

                        return new CreatorCatalog.Choice(computedId7, computedName24);
                    })
                .ToList();
        int computedSelected6 = (int)Document.Get(key);
        Choice(
            computedLabel3,
            computedOptions8,
            computedSelected6,
            id => Change(
                d =>
                {
                    global::CreatorDocument receiverD10 = d;
                    string computedKey14 = key;
                    uint computedValue18 = (uint)id;
                    receiverD10.Set(computedKey14, computedValue18);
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
        var number = new SpinBox
        {
            MinValue = 0,
            MaxValue = field.Maximum,
            Step = 1,
            Value = Document.Get(key),
            CustomMinimumSize = new(SliderNumberWidth, CreatorRowHeight)
        };
        row.AddChild(slider);
        row.AddChild(number);
        number.GetLineEdit().Alignment = HorizontalAlignment.Center;
        _continuousControls.Add(slider);
        _continuousControls.Add(number);
        slider.DragStarted += _history.BeginGesture;
        slider.DragEnded += _ => EndContinuousEdit();
        if (!PaletteFields.Contains(key))
        {
            slider.DragStarted += () => _geometrySliderDragging = true;
            slider.DragEnded += _ =>
            {
                _geometrySliderDragging = false;
                QueuePreview();
            };
            slider.TreeExiting += () => _geometrySliderDragging = false;
        }
        slider.ValueChanged += value =>
        {
            number.SetValueNoSignal(value);
            Change(
                d =>
                {
                    global::CreatorDocument receiverD11 = d;
                    string computedKey15 = key;
                    uint computedValue19 = (uint)value;
                    receiverD11.Set(computedKey15, computedValue19);
                });
        };
        number.ValueChanged += value =>
        {
            slider.SetValueNoSignal(value);
            Change(
                d =>
                {
                    global::CreatorDocument receiverD12 = d;
                    string computedKey16 = key;
                    uint computedValue20 = (uint)value;
                    receiverD12.Set(computedKey16, computedValue20);
                });
        };
    }

    private void ColorField(string key)
    {
        string computedLabel4 = CreatorDocument.Fields.First(
            f => f.Key == key).Label;
        uint computedValue2 = Document.Get(key);
        ColorControl(
            computedLabel4,
            computedValue2,
            value => Change(
                d => d.Set(key, value)));
    }

    private void ColorControl(string label, uint value, Action<uint> changed)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        var text = Text(row, label);
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var color = new ColorPickerButton();
        byte red = (byte)(value >> 16);
        byte green = (byte)(value >> 8);
        byte blue = (byte)value;
        color.Color = Color.Color8(red, green, blue);
        color.EditAlpha = false;
        color.CustomMinimumSize = ColorControlInitialSize;
        color.CustomMinimumSize = ColorControlSize;
        row.AddChild(color);
        var hex = new LineEdit
        {
            Text = $"#{value & 0xffffff:X6}",
            CustomMinimumSize = ColorHexSize,
            MaxLength = RgbHexInputLength
        };
        hex.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
        row.AddChild(hex);
        global::System.Collections.Generic.List<global::Godot.Control> receiverContinuousControls = _continuousControls;
        global::Godot.Control computedItem = color.GetPicker();
        receiverContinuousControls.Add(computedItem);
        // Popup controls receive input through their own Window/Viewport.
        color.GetPopup().WindowInput += input =>
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } pointer)
            {
                if (pointer.Pressed)
                {
                    _history.BeginGesture();
                }
                else
                {
                    Callable.From(
                        EndContinuousEdit).CallDeferred();
                }
            }
            else if (input is InputEventKey { Keycode: Key.Left or Key.Right or Key.Up or Key.Down } key)
            {
                if (key.Pressed)
                {
                    _history.BeginGesture();
                }
                else
                {
                    Callable.From(
                        EndContinuousEdit).CallDeferred();
                }
            }
        };
        color.PopupClosed += EndContinuousEdit;
        color.ColorChanged += c =>
        {
            hex.Text = "#" + c.ToHtml(false).ToUpperInvariant();
            global::System.Action<uint> callbackChanged = changed;
            uint computedObj = 0xff000000 | (uint)c.R8 << 16 | (uint)c.G8 << 8 | (uint)c.B8;
            callbackChanged(computedObj);
        };
        hex.TextSubmitted += text =>
        {
            if (Color.HtmlIsValid(text))
            {
                var c = Color.FromHtml(text);
                color.Color = c;
                global::System.Action<uint> callbackChanged2 = changed;
                uint computedObj2 = 0xff000000 | (uint)c.R8 << 16 | (uint)c.G8 << 8 | (uint)c.B8;
                callbackChanged2(computedObj2);
            }
            else
            {
                hex.Text = "#" + color.Color.ToHtml(false).ToUpperInvariant();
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
        Text(_properties, label);
        var select = new OptionButton
        {
            CustomMinimumSize = new(0, CreatorControlHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            FitToLongestItem = false
        };
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", ChoiceRowSeparation);
        _properties.AddChild(row);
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
        foreach (var (id, name) in options)
        {
            select.AddItem(name, id);
        }

        int at = options.FindIndex(
            p => p.Id == selected);
        if (at < 0)
        {
            at = select.ItemCount;
            global::Godot.OptionButton receiverSelect = select;
            string computedLabel5 = $"Unavailable ({selected})";
            receiverSelect.AddItem(computedLabel5, selected);
            select.SetItemDisabled(at, true);
        }
        select.Select(at);
        select.ItemSelected += index =>
        {
            global::System.Action<int> callbackChanged3 = changed;
            global::Godot.OptionButton receiverSelect2 = select;
            int computedIdx2 = (int)index;
            int computedObj3 = receiverSelect2.GetItemId(computedIdx2);
            callbackChanged3(computedObj3);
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

        global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions9 = [new(0, "Soft"), new(1, "Medium"), new(2, "Hard")];
        int computedSelected7 = (int)Document.Get("chestSoftness");
        Choice(
            "Softness",
            computedOptions9,
            computedSelected7,
            id => Change(
                d =>
        {
            global::CreatorDocument receiverD13 = d;
            uint computedChestSoftness = (uint)id;
            receiverD13.Set("chestSoftness", computedChestSoftness);
        }));
    }

    private void BuildBodyFigure()
    {
        string height = Document.Gender == 0 ? "maleHeight" : "height";
        string computedLabel6 = Document.Gender == 0 ? "Body type" : "Height";
        global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions10 = Document.Gender == 0 ? [new(0, "Delicate"), new(1, "Normal"), new(2, "Tall"), new(3, "Large build")] : [new(0, "Lowest"), new(1, "Normal"), new(2, "Highest")];
        int computedSelected8 = (int)Document.Get(height);
        Choice(
            computedLabel6,
            computedOptions10,
            computedSelected8,
            id => Change(
                d =>
        {
            global::CreatorDocument receiverD14 = d;
            string computedKey17 = height;
            uint computedValue21 = (uint)id;
            receiverD14.Set(computedKey17, computedValue21);
        }));
        if (Document.Gender == 1)
        {
            global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions11 = [new(0, "Thin"), new(1, "Normal"), new(2, "Chubby")];
            int computedSelected9 = (int)Document.Get("figure");
            Choice(
                "Build",
                computedOptions11,
                computedSelected9,
                id => Change(
                    d =>
            {
                global::CreatorDocument receiverD15 = d;
                uint computedFigure = (uint)id;
                receiverD15.Set("figure", computedFigure);
            }));
        }

        GroupTitle("Proportions");
        FieldSlider("headSize");
        FieldSlider("headLength");
        if (Document.Gender == 1)
        {
            FieldSlider("waist");
        }
    }

    private void BuildPersonalityVoice()
    {
        global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions12 = CreatorCatalog.Personalities(Document.Gender);
        int computedSelected10 = (int)Document.Get("personality");
        Choice(
            "Personality",
            computedOptions12,
            computedSelected10,
            id =>
        {
            Change(
                d =>
            {
                global::CreatorDocument receiverD16 = d;
                uint computedPersonality2 = (uint)id;
                receiverD16.Set("personality", computedPersonality2);
            });
            PlayVoicePreview();
        },
            PlayVoicePreview);
        global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions13 = [new(0, "Lowest"), new(1, "Low"), new(2, "Normal"), new(3, "High"), new(4, "Highest")];
        int computedSelected11 = (int)Document.Get("voicePitch");
        Choice(
            "Voice pitch",
            computedOptions13,
            computedSelected11,
            id =>
        {
            Change(
                d =>
            {
                global::CreatorDocument receiverD17 = d;
                uint computedVoicePitch = (uint)id;
                receiverD17.Set("voicePitch", computedVoicePitch);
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
            string computedLabel7 = CreatorDocument.Fields.First(
                f => f.Key == key).Label;
            global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions14 = [new(0, "Very low"), new(1, "Low"), new(2, "Average"), new(3, "High"), new(4, "Very high")];
            int computedSelected12 = (int)Document.Get(key);
            Choice(
                computedLabel7,
                computedOptions14,
                computedSelected12,
                id => Change(
                    d => d.SetStatistic(key, id)));
        }

        global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions15 = [new(0, "Very low"), new(1, "Low"), new(2, "Average"), new(3, "High"), new(4, "Very high")];
        int computedSelected13 = (int)Document.Get("sociability");
        Choice(
            "Sociability",
            computedOptions15,
            computedSelected13,
            id => Change(
                d =>
        {
            global::CreatorDocument receiverD18 = d;
            uint computedSociability = (uint)id;
            receiverD18.Set("sociability", computedSociability);
        }));
        global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions16 = [new(0, "All-out"), new(1, "One blow"), new(2, "Exotic")];
        int computedSelected14 = (int)Document.Get("fightingStyle");
        Choice(
            "Fighting style",
            computedOptions16,
            computedSelected14,
            id => Change(
                d =>
        {
            global::CreatorDocument receiverD19 = d;
            uint computedFightingStyle = (uint)id;
            receiverD19.Set("fightingStyle", computedFightingStyle);
        }));
        global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions17 = [new(0, "Lowest"), new(1, "Low"), new(2, "Normal"), new(3, "High"), new(4, "Highest")];
        int computedSelected15 = (int)Document.Get("virtue");
        Choice(
            "Virtue",
            computedOptions17,
            computedSelected15,
            id => Change(
                d =>
        {
            global::CreatorDocument receiverD20 = d;
            uint computedVirtue = (uint)id;
            receiverD20.Set("virtue", computedVirtue);
        }));
        global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions18 = [new(0, "Straight"), new(1, "Leans straight"), new(2, "Bisexual"), new(3, "Leans gay"), new(4, "Gay")];
        int computedSelected16 = (int)Document.Get("orientation");
        Choice(
            "Orientation",
            computedOptions18,
            computedSelected16,
            id => Change(
                d =>
        {
            global::CreatorDocument receiverD21 = d;
            uint computedOrientation = (uint)id;
            receiverD21.Set("orientation", computedOrientation);
        }));
    }

    private void BuildPersonalityTraits()
    {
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
            int index = trait.Index;
            string key = $"trait{index}";
            var button = new Button
            {
                Text = trait.Label,
                ToggleMode = true,
                ButtonPressed = Document.Get(key) != 0,
                CustomMinimumSize = TraitButtonSize
            };
            button.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
            grid.AddChild(button);
            checks.Add((button, key));
            button.Toggled += enabled =>
            {
                Change(
                    d => d.SetTrait(index, enabled));
                foreach (var item in checks)
                {
                    global::Godot.Button receiverButton4 = item.Button;
                    bool computedPressed = Document.Get(item.Key) != 0;
                    receiverButton4.SetPressedNoSignal(computedPressed);
                }
            };
        }
    }
}
