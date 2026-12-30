using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Formats.Original.Cards;
using AAReborn.Rendering.Characters;
using AAReborn.Ui.Editors;
using Godot;
using static AAReborn.Ui.Editors.EditorColorControls;
using static AAReborn.Ui.Editors.EditorTheme;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int MoleFieldCount = 4;
    private const int ChestShapeChoiceCount = 4;
    private const int DescriptionEditHeight = 170;
    private const int CreatorDescriptionMaximumCharacters = 4096;
    private const int HairPartCount = 4;
    private const int HairPartSeparation = 6;
    private const int HairPartButtonHeight = 24;
    private const int CatalogSearchHeight = 24;
    private const int SliderLabelWidth = 80;
    private const int SliderWidth = 72;
    private const int SliderNumberWidth = 48;
    private const int FullOpacityPercent = 100;
    private const int InlineFieldLabelWidth = 70;

    private static readonly string[] HairPartNames =
    [
        "Front",
        "Sides",
        "Back",
        "Extra"
    ];

    private static readonly Vector2 VoiceReplaySize = new(26, 26);


    private void BuildFaceShape()
    {
        List<CreatorCatalog.Choice> faceChoices = CreatorCatalog.Faces(Document.Gender);
        var selectedFaceId = (int)Document.Get("face");

        CatalogChoices("Face type", "face", faceChoices, selectedFaceId, faceId => Change(d =>
        {
            var faceValue = (uint)faceId;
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
            FieldSlider(key);

        FacePartField("irisShape");
        CatalogIrisFields();
        EyeHighlightField();
        ColorField("leftEyeColor");
        ColorField("rightEyeColor");

        ActionButton("Copy left eye color to both eyes", () => Change(d =>
        {
            uint leftEyeColor = d.Get("leftEyeColor");
            d.Set("rightEyeColor", leftEyeColor);
        }, true));

        foreach (string key in new[]
        {
            "irisWidth",
            "irisHeight",
            "irisPosition"
        })
            FieldSlider(key);
    }

    private void BuildFaceBrows()
    {
        FacePartField("eyebrow");
        FieldSlider("eyebrowAngle");
        ColorField("eyebrowColor");

        ActionButton("Copy eyebrow color to hair", () => Change(d =>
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

            for (var moleIndex = 0; moleIndex < MoleFieldCount; moleIndex++)
            {
                var moleKey = $"mole{moleIndex}";
                RosterCard.CreatorCardField field = CreatorDocument.FieldsByKey[moleKey];

                var check = new CheckBox
                {
                    Text = field.Label,
                    ButtonPressed = Document.Get(moleKey) != 0,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };

                moles.AddChild(check);

                check.Toggled += enabled => Change(d =>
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

        foreach ((CreatorCategory name, Button button) in _categories)
            button.ThemeTypeVariation = name == _category ? ActiveNavigationTheme : InactiveNavigationTheme;

        _properties.AddThemeConstantOverride("separation", Mobile ? TouchRowGap : PropertiesSeparation);
        BuildSections();
        bool sliders = Section == CreatorSection.Sliders;
        _propertyScroll.FollowFocus = Mobile || sliders;
        RefreshPreviewStyles();
        RefreshClothingStates();

        if (sliders)
            BuildSliders();
        else
            BuildCategoryProperties();

        _inspectorPanel.Fit();
        RestorePropertyScroll();
    }

    private void BuildCategoryProperties()
    {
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
            default:
                throw new ArgumentOutOfRangeException(nameof(_category));
        }
    }

    private void BuildIdentity()
    {
        string genderLabel = Document.BaseGender == 0 ? "Male" : "Female";
        Hint(genderLabel);
        EditName("Name", Document.Given, (d, givenName) => d.Given = givenName, () => CreatorNames.RandomGiven(Document.BaseGender));
        EditName("Surname", Document.Family, (d, familyName) => d.Family = familyName, () => CreatorNames.RandomFamily(Document.BaseGender));
        Text(_properties, "Description");

        var description = new TextEdit
        {
            Text = Document.Description,
            CustomMinimumSize = new Vector2(0, DescriptionEditHeight),
            WrapMode = TextEdit.LineWrappingMode.Boundary
        };

        _properties.AddChild(description);
        description.TextChanged += StoreDescription;

        void StoreDescription()
        {
            string text = description.Text;
            _history.Change(document => document.Description = text.Length <= CreatorDescriptionMaximumCharacters ? text : text[..CreatorDescriptionMaximumCharacters]);
            RefreshHistory();
        }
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
            CustomMinimumSize = new Vector2(0, EditorControlHeight)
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

        for (var part = 0; part < HairPartCount; part++)
        {
            int hairKind = part;

            var button = new Button
            {
                Text = HairPartNames[part],
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0, HairPartButtonHeight),
                MouseDefaultCursorShape = CursorShape.PointingHand
            };

            StyleTab(button, part == _hairPartIndex);
            parts.AddChild(button);

            button.Pressed += () =>
            {
                if (_hairPartIndex == hairKind)
                    return;

                _hairPartIndex = hairKind;
                CloseCreatorPopover(false);

                foreach (Button tab in parts.GetChildren().OfType<Button>())
                    StyleTab(tab, tab == button);

                RefreshHairOptions(hairOptions);
            };
        }

        _properties.AddChild(hairOptions);
        RefreshHairOptions(hairOptions);
    }

    private void NumberedChoice(string key, int choiceCount)
    {
        RosterCard.CreatorCardField field = CreatorDocument.FieldsByKey[key];
        string fieldLabel = field.Label;

        var fieldChoices = Enumerable.Range(0, choiceCount).Select(choiceId =>
        {
            var choiceLabel = $"{field.Label} {choiceId + 1}";

            return new CreatorCatalog.Choice(choiceId, choiceLabel);
        }).ToList();

        var selectedChoiceId = (int)Document.Get(key);

        Choice(fieldLabel, fieldChoices, selectedChoiceId, choiceId => Change(d =>
        {
            var choiceValue = (uint)choiceId;
            d.Set(key, choiceValue);
        }));
    }

    private void FieldSlider(string key, uint? initial = null, Action<uint>? apply = null, int? maximum = null)
    {
        RosterCard.CreatorCardField field = CreatorDocument.FieldsByKey[key];
        var row = new HBoxContainer();
        _properties.AddChild(row);
        string caption = Section == CreatorSection.Chest ? field.Label.Replace("Chest ", "") : field.Label;
        caption = char.ToUpperInvariant(caption[0]) + caption[1..];
        Label label = Text(row, caption);
        label.CustomMinimumSize = new Vector2(SliderLabelWidth, EditorRowHeight);
        label.VerticalAlignment = VerticalAlignment.Center;
        uint current = initial ?? Document.Get(key);

        var slider = new HSlider
        {
            MinValue = 0,
            MaxValue = maximum ?? field.Maximum,
            Step = 1,
            Value = current,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(SliderWidth, EditorRowHeight)
        };

        var valueInput = new SpinBox
        {
            MinValue = 0,
            MaxValue = maximum ?? field.Maximum,
            Step = 1,
            Value = current,
            CustomMinimumSize = new Vector2(SliderNumberWidth, EditorRowHeight)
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
        ColorControl(colorLabel, currentColor, selectedColor => Change(d => d.Set(key, selectedColor)));
    }

    private ColorControlRow ColorControl(string label, uint packedColor, Action<uint> changed, VBoxContainer? section = null)
    {
        return BuildColorField(section ?? _properties, section is null ? label : "Color", new ColorFieldBinding(label, CharacterModel.ReadAppearanceColor(packedColor), SetColor), Open);

        void SetColor(Color selected)
        {
            changed(0xff000000 | ((uint)selected.R8 << 16) | ((uint)selected.G8 << 8) | (uint)selected.B8);
        }

        void Open(Button swatch, ColorPicker picker)
        {
            VBoxContainer content = OpenCreatorPopover(swatch, new Vector2(ColorPopoverWidth, 0), InspectorPopoverTop);
            content.AccessibilityName = label;
            content.AddChild(picker);

            if (_photoPanel is null)
                _continuousControls.Add(picker);
        }
    }

    private void Choice(string label, List<CreatorCatalog.Choice> options, int selected, Action<int> changed, Action? replay = null)
    {
        var select = new OptionButton
        {
            CustomMinimumSize = new Vector2(0, EditorControlHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            FitToLongestItem = false,
            AccessibilityName = label
        };

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", ChoiceRowSeparation);
        _properties.AddChild(row);
        Label caption = Text(row, label);
        const int choiceLabelWidth = 88;
        caption.CustomMinimumSize = new Vector2(choiceLabelWidth, 0);
        caption.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        caption.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        caption.TooltipText = label;
        row.AddChild(select);

        if (replay is not null)
        {
            var play = new Button
            {
                Icon = EditorIcons.Get("play"),
                CustomMinimumSize = VoiceReplaySize,
                AccessibilityName = "Play " + label.ToLowerInvariant() + " preview"
            };

            play.AddThemeConstantOverride("icon_max_width", ToolbarIconSize);
            row.AddChild(play);
            play.Pressed += replay;
        }

        foreach ((int choiceId, string name) in options)
            select.AddItem(name, choiceId);

        int at = options.FindIndex(choice => choice.Id == selected);

        if (at < 0)
        {
            at = select.ItemCount;
            var unavailableLabel = $"Unavailable ({selected})";
            select.AddItem(unavailableLabel, selected);
            select.SetItemDisabled(at, true);
        }

        select.Select(at);

        select.ItemSelected += itemIndex =>
        {
            var selectedItemIndex = (int)itemIndex;
            int selectedChoiceId = select.GetItemId(selectedItemIndex);
            changed(selectedChoiceId);
        };
    }

    private void Hint(string message)
    {
        Label hint = Text(_properties, message);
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
        })
            FieldSlider(key);

        List<CreatorCatalog.Choice> softnessChoices =
        [
            new(0, "Soft"),
            new(1, "Medium"),
            new(2, "Hard")
        ];

        var selectedSoftness = (int)Document.Get("chestSoftness");

        Choice("Softness", softnessChoices, selectedSoftness, softnessId => Change(d =>
        {
            var softnessValue = (uint)softnessId;
            d.Set("chestSoftness", softnessValue);
        }));
    }

    private void BuildBodyFigure()
    {
        string height = Document.Gender == 0 ? "maleHeight" : "height";
        string heightLabel = Document.Gender == 0 ? "Body type" : "Height";

        List<CreatorCatalog.Choice> heightChoices = Document.Gender == 0
            ?
            [
                new CreatorCatalog.Choice(0, "Delicate"),
                new CreatorCatalog.Choice(1, "Normal"),
                new CreatorCatalog.Choice(2, "Tall"),
                new CreatorCatalog.Choice(3, "Large build")
            ]
            :
            [
                new CreatorCatalog.Choice(0, "Lowest"),
                new CreatorCatalog.Choice(1, "Normal"),
                new CreatorCatalog.Choice(2, "Highest")
            ];

        var selectedHeight = (int)Document.Get(height);

        Choice(heightLabel, heightChoices, selectedHeight, heightId => Change(d =>
        {
            var heightValue = (uint)heightId;
            d.Set(height, heightValue);
        }));

        if (Document.Gender == 1)
        {
            List<CreatorCatalog.Choice> figureChoices =
            [
                new(0, "Thin"),
                new(1, "Normal"),
                new(2, "Chubby")
            ];

            var selectedFigure = (int)Document.Get("figure");

            Choice("Build", figureChoices, selectedFigure, figureId => Change(d =>
            {
                var figureValue = (uint)figureId;
                d.Set("figure", figureValue);
            }));
        }

        if (Document.Gender == 1)
            FieldSlider("waist");
    }
}