using System.Buffers.Binary;
using Godot;

public partial class CreatorScreen
{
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
            button.AddThemeStyleboxOverride("normal", NavigationStyle(name == _category));
        }

        _properties.AddThemeConstantOverride("separation", 14);
        BuildSections();
        RefreshClothingStates();
        switch (_category)
        {
            case "Identity":
                BuildIdentity();
                break;
            case "Face":
                BuildFace();
                break;
            case "Hair":
                BuildHair();
                break;
            case "Body":
                BuildBody();
                break;
            case "Clothing":
                BuildClothing();
                break;
            case "Personality":
                BuildPersonality();
                break;
        }
        RestorePropertyScroll();
    }

    private void BuildIdentity()
    {
        Hint(Document.Gender == 0 ? "Male" : "Female");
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
            CustomMinimumSize = new(0, 170),
            WrapMode = TextEdit.LineWrappingMode.Boundary
        };
        _properties.AddChild(description);
        description.TextChanged += () => Change(
            d => d.Description = description.Text.Length <= 4096 ? description.Text : description.Text[..4096]);
        Hint("Save writes an AAReborn card. Imported original cards are kept unchanged.");
    }

    private void EditText(string label, string value, Action<CreatorDocument, string> changed)
    {
        Text(_properties, label);
        var edit = new LineEdit
        {
            Text = value,
            MaxLength = 64,
            CustomMinimumSize = new(0, 34)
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
            case "Shape":
                CatalogChoices(
                    "Face type",
                    "face",
                    CreatorCatalog.Faces(Document.Gender),
                    (int)Document.Get("face"),
                    id => Change(
                        d => d.Set("face", (uint)id)));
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

                break;
            case "Eyes":
                CatalogField("irisShape", 4);
                CatalogField("eyeTexture", 7);
                CatalogField("eyeHighlight", 7);
                GroupTitle("Eye color");
                ColorField("leftEyeColor");
                ColorField("rightEyeColor");
                ActionButton(
                    "Copy left eye color to both eyes",
                    () => Change(
                        d => d.Set("rightEyeColor", d.Get("leftEyeColor")),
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

                break;
            case "Brows":
                CatalogField("eyebrow", 20);
                FieldSlider("eyebrowAngle");
                ColorField("eyebrowColor");
                ActionButton(
                    "Copy eyebrow color to hair",
                    () => Change(
                        d => d.Set("hairColor", d.Get("eyebrowColor"))));
                break;
            case "Details":
                NumberedChoice("glasses", 5);
                ColorField("glassesColor");
                if (Document.Gender == 1)
                {
                    GroupTitle("Eyelids and lashes");
                    NumberedChoice("eyelid", 8);
                    NumberedChoice("upperLash", 8);
                    NumberedChoice("lowerLash", 8);
                    GroupTitle("Moles");
                    for (int i = 0; i < 4; i++)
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
                            d => d.Set(key, enabled ? 1u : 0u));
                    }
                    GroupTitle("Lips");
                    NumberedChoice("lipColor", 8);
                    FieldSlider("lipOpacity");
                }
                break;

        }
    }

    private void BuildBody()
    {
        if (Section == "Skin")
        {
            ExpandedColor("skinColor");

            return;
        }
        if (Section == "Details")
        {
            GroupTitle("Body details");
            if (Document.Gender == 1)
            {
                NumberedChoice("nippleType", 4);
                FieldSlider("areolaSize");
            }
            NumberedChoice("nippleColor", 8);
            FieldSlider("nippleOpacity");
            GroupTitle("Body hair");
            NumberedChoice("pubicShape", 4);
            FieldSlider("pubicOpacity");
            ColorField("pubicColor");
            GroupTitle("Body texture");
            NumberedChoice("mosaic", 6);

            return;
        }
        if (Section == "Chest")
        {
            GroupTitle("Shape and proportions");
            FieldSlider("chestSize");
            NumberedChoice("chestShape", 4);
            foreach (string key in new[]
            {
                "chestRoundness",
                "chestDirection",
                "chestHeight",
                "chestSpacing",
                "chestDepth"
            })
            {
                FieldSlider(key);
            }

            Choice(
                "Softness",
                [(0, "Soft"), (1, "Medium"), (2, "Hard")],
                (int)Document.Get("chestSoftness"),
                id => Change(
                    d => d.Set("chestSoftness", (uint)id)));

            return;
        }
        string height = Document.Gender == 0 ? "maleHeight" : "height";
        Choice(
            Document.Gender == 0 ? "Body type" : "Height",
            Document.Gender == 0 ? [(0, "Delicate"), (1, "Normal"), (2, "Tall"), (3, "Large build")] : [(0, "Lowest"), (1, "Normal"), (2, "Highest")],
            (int)Document.Get(height),
            id => Change(
                d => d.Set(height, (uint)id)));
        if (Document.Gender == 1)
        {
            Choice(
                "Build",
                [(0, "Thin"), (1, "Normal"), (2, "Chubby")],
                (int)Document.Get("figure"),
                id => Change(
                    d => d.Set("figure", (uint)id)));
        }

        GroupTitle("Proportions");
        FieldSlider("headSize");
        FieldSlider("headLength");
        if (Document.Gender == 1)
        {
            FieldSlider("waist");
        }
    }

    private void BuildPersonality()
    {
        if (Section == "Preferences")
        {
            BuildPreferences();

            return;
        }

        if (Section == "Voice")
        {
            Choice(
                "Personality",
                CreatorCatalog.Personalities(Document.Gender),
                (int)Document.Get("personality"),
                id =>
                {
                    Change(
                        d => d.Set("personality", (uint)id));
                    PlayVoicePreview();
                },
                PlayVoicePreview);
            Choice(
                "Voice pitch",
                [(0, "Lowest"), (1, "Low"), (2, "Normal"), (3, "High"), (4, "Highest")],
                (int)Document.Get("voicePitch"),
                id =>
                {
                    Change(
                        d => d.Set("voicePitch", (uint)id));
                    PlayVoicePreview();
                },
                PlayVoicePreview);

            return;
        }
        if (Section == "Character")
        {
            foreach (string key in new[]
            {
                "intelligence",
                "strength"
            })
            {
                Choice(
                    CreatorDocument.Fields.First(
                        f => f.Key == key).Label,
                    [(0, "Very low"), (1, "Low"), (2, "Average"), (3, "High"), (4, "Very high")],
                    (int)Document.Get(key),
                    id => Change(
                        d => d.SetStatistic(key, id)));
            }

            Choice(
                "Sociability",
                [(0, "Very low"), (1, "Low"), (2, "Average"), (3, "High"), (4, "Very high")],
                (int)Document.Get("sociability"),
                id => Change(
                    d => d.Set("sociability", (uint)id)));
            Choice(
                "Fighting style",
                [(0, "All-out"), (1, "One blow"), (2, "Exotic")],
                (int)Document.Get("fightingStyle"),
                id => Change(
                    d => d.Set("fightingStyle", (uint)id)));
            Choice(
                "Virtue",
                [(0, "Lowest"), (1, "Low"), (2, "Normal"), (3, "High"), (4, "Highest")],
                (int)Document.Get("virtue"),
                id => Change(
                    d => d.Set("virtue", (uint)id)));
            Choice(
                "Orientation",
                [(0, "Straight"), (1, "Leans straight"), (2, "Bisexual"), (3, "Leans gay"), (4, "Gay")],
                (int)Document.Get("orientation"),
                id => Change(
                    d => d.Set("orientation", (uint)id)));

            return;
        }
        Hint("Choose any number of traits.");
        var grid = new GridContainer
        {
            Columns = 2
        };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 8);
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
                CustomMinimumSize = new(145, 34)
            };
            button.AddThemeFontSizeOverride("font_size", 12);
            grid.AddChild(button);
            checks.Add((button, key));
            button.Toggled += enabled =>
            {
                Change(
                    d => d.SetTrait(index, enabled));
                foreach (var item in checks)
                {
                    item.Button.SetPressedNoSignal(Document.Get(item.Key) != 0);
                }
            };
        }
    }

    private void ActionButton(string label, Action action)
    {
        var button = new Button
        {
            Text = label,
            CustomMinimumSize = new(0, 34)
        };
        _properties.AddChild(button);
        button.Pressed += action;
    }

    private void GroupTitle(string title)
    {
        var line = new HSeparator();
        _properties.AddChild(line);
        Text(_properties, title, 16);
    }

    private void ExpandedColor(string key)
    {
        GroupTitle(
            CreatorDocument.Fields.First(
                f => f.Key == key).Label);
        var picker = new ColorPicker
        {
            Color = Color.Color8((byte)(Document.Get(key) >> 16), (byte)(Document.Get(key) >> 8), (byte)Document.Get(key)),
            EditAlpha = false,
            ColorModesVisible = false,
            PresetsVisible = true,
            CanAddSwatches = true
        };
        picker.CustomMinimumSize = new(0, 300);
        picker.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _properties.AddChild(picker);
        _continuousControls.Add(picker);
        picker.ColorChanged += c => Change(
            d => d.Set(key, 0xff000000 | (uint)c.R8 << 16 | (uint)c.G8 << 8 | (uint)c.B8));
    }

    private void BuildHair()
    {
        if (Section == "Color")
        {
            ExpandedColor("hairColor");
            ActionButton(
                "Copy hair color to eyebrows",
                () => Change(
                    d => d.Set("eyebrowColor", d.Get("hairColor"))));

            return;
        }
        _properties.AddThemeConstantOverride("separation", 10);
        var parts = new HBoxContainer();
        parts.AddThemeConstantOverride("separation", 6);
        _properties.AddChild(parts);
        string[] partNames = ["Front", "Sides", "Back", "Extra"];
        for (int part = 0; part < 4; part++)
        {
            int kind = part;
            var button = new Button
            {
                Text = partNames[part],
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new(0, 30)
            };
            button.AddThemeStyleboxOverride("normal", Box(part == _hairKind ? new Color("3c414d") : new Color("292c34"), part == _hairKind ? Accent : new Color("4c505a")));
            parts.AddChild(button);
            button.Pressed += () => { _hairKind = kind; _hairSearch = ""; BuildProperties(); };
        }
        var search = new LineEdit
        {
            PlaceholderText = "Search hairstyles",
            Text = _hairSearch,
            ClearButtonEnabled = true,
            CustomMinimumSize = new(0, 28)
        };
        _properties.AddChild(search);
        search.TextSubmitted += value => { _hairSearch = value.Trim(); BuildProperties(); };
        var styles = CreatorCatalog.Hairs(_hairKind)
            .Where(
                h => _hairSearch.Length == 0 || h.Name.Contains(_hairSearch, StringComparison.OrdinalIgnoreCase))
            .ToList();
        _hairScroll = new ScrollContainer
        {
            Name = "HairStylesScroll",
            CustomMinimumSize = new(0, Mathf.Max(214, Size.Y - 385)),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto
        };
        _properties.AddChild(_hairScroll);
        var grid = new GridContainer
        {
            Columns = 3
        };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);
        _hairScroll.AddChild(grid);
        foreach (var hair in styles)
        {
            int id = hair.Id, kind = _hairKind;
            var column = new VBoxContainer
            {
                CustomMinimumSize = new(96, 0)
            };
            grid.AddChild(column);
            var button = new Button
            {
                Name = $"Hair{kind}_{id}",
                CustomMinimumSize = new(96, 96),
                ExpandIcon = true,
                Text = hair.Model.Length == 0 ? "None" : "...",
                AccessibilityName = hair.Name
            };
            column.AddChild(button);
            _hairButtons.Add((button, hair, kind));
            if (hair.Model.Length != 0)
            {
                RegisterCatalogThumbnail(
                    button,
                    $"hair{kind}",
                    id,
                    1,
                    _hairScroll);
            }

            var caption = Text(button, hair.Id.ToString("00"), 10);
            caption.MouseFilter = MouseFilterEnum.Ignore;
            caption.Modulate = new Color("e0e1e5");
            caption.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
            caption.OffsetLeft = -25;
            caption.OffsetTop = -17;
            caption.OffsetRight = -4;
            caption.OffsetBottom = -2;
            caption.HorizontalAlignment = HorizontalAlignment.Right;
            button.Pressed += () => PreserveCatalogSelection(
                () =>
                {
                    Change(
                        d => d.Set($"hair{kind}", (uint)id));
                    RefreshHairSelection();
                });
        }
        RefreshHairSelection();
        _hairScroll.GetVScrollBar().ValueChanged += _ => ScheduleCatalogThumbnails();
        FieldSlider($"hairAdjust{_hairKind}");
        var flip = new CheckBox
        {
            Text = "Flip",
            ButtonPressed = Document.Get($"hairFlip{_hairKind}") != 0
        };
        _properties.AddChild(flip);
        flip.Toggled += enabled => Change(
            d => d.Set($"hairFlip{_hairKind}", enabled ? 1u : 0u));
        _thumbnailDelay = 0.15;
    }

    private void RefreshHairSelection()
    {
        foreach (var item in _hairButtons)
        {
            item.Button.AddThemeStyleboxOverride("normal", Document.Get($"hair{item.Kind}") == item.Hair.Id
                ? ThumbnailStyle(true) : ThumbnailStyle(false));
        }
    }
    private VBoxContainer? _clothingOptions;

    private void BuildClothing()
    {
        List<(int Id, string Name)> useCases =
        [
            ((int)WardrobeSlot.Uniform, "Uniform"),
            ((int)WardrobeSlot.Sports, "Sports"),
            ((int)WardrobeSlot.Swimsuit, "Swimsuit"),
            ((int)WardrobeSlot.Club, "Club"),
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

        var styles = WardrobeFile.Styles(Document.ToMember())
            .OrderBy(
                style => style.Id)
            .ToList();
        int selected = WardrobeFile.StyleId(Document.Wardrobe, _useCase);
        if (Section == "Outfit")
        {
            CatalogChoices(
                "Outfit",
                "outfit",
                styles.Select(
                    style => (style.Id, $"Outfit {style.Id:00}")).ToList(),
                selected,
                id =>
            {
                Change(
                    d => WardrobeFile.SetStyle(
                        d.Wardrobe.AsSpan(_useCase * WardrobeFile.RecordSize, WardrobeFile.RecordSize),
                        styles.First(
                            style => style.Id == id)));
                RefreshClothingOptions();
            });
        }

        _clothingOptions = new VBoxContainer
        {
            Name = "ClothingOptions",
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _clothingOptions.AddThemeConstantOverride("separation", 14);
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
        finally { _properties = parent; }
    }

    private void BuildClothingOptions()
    {
        var styles = WardrobeFile.Styles(Document.ToMember());
        int selected = WardrobeFile.StyleId(Document.Wardrobe, _useCase);
        var style = styles.FirstOrDefault(
            s => s.Id == selected);
        if (style is null)
        {
            Hint("This outfit is not installed. Its saved settings are preserved.");

            return;
        }
        int offset = _useCase * WardrobeFile.RecordSize;
        if (Section == "Outfit")
        {
            if (style.SelectableSocks)
            {
                Choice(
                    "Socks",
                    (Document.Gender == 0 ? new[]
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
                        (s, i) => (i, s)).ToList(),
                    Document.Wardrobe[offset + 5],
                    id => Change(
                        d => d.Wardrobe[offset + 5] = (byte)id));
            }
            else
            {
                Hint("Socks are fixed by this outfit. Choose another outfit to change them.");
            }
            // These IDs match CharacterModel.LegFrame; the native wardrobe stores both
            // choices independently. Unknown imported IDs remain visible via Choice.
            var shoes = Enumerable.Range(0, Document.Gender == 0 ? 4 : 5)
                .Select(
                    id => (id, id == 0 ? "None" : $"Shoes {id}"))
                .ToList();
            Choice(
                "Indoor shoes",
                shoes,
                Document.Wardrobe[offset + 6],
                id => Change(
                    d => d.Wardrobe[offset + 6] = (byte)id));
            Choice(
                "Outdoor shoes",
                shoes,
                Document.Wardrobe[offset + 7],
                id => Change(
                    d => d.Wardrobe[offset + 7] = (byte)id));
        }
        if (Section == "Outfit" && style.Skirt && selected != 3)
        {
            Choice(
                "Skirt length",
                [(0, "Long"), (1, "Short")],
                Document.Wardrobe[offset + 4],
                id => Change(
                    d => d.Wardrobe[offset + 4] = (byte)id));
        }

        string[] parts = ["Top 1", "Top 2", "Top 3", "Top 4", "Bottom 1", "Bottom 2", "Underwear", "Socks", "Indoor shoes", "Outdoor shoes"];
        for (int i = 0; Section == "Colors" && i < parts.Length; i++)
        {
            if ((style.EditableParts & (1 << i)) == 0)
            {
                continue;
            }

            int part = i, at = offset + 8 + part * 4;
            ColorControl(
                parts[i],
                BinaryPrimitives.ReadUInt32LittleEndian(Document.Wardrobe.AsSpan(at)),
                rgb => Change(
                    d => BinaryPrimitives.WriteUInt32LittleEndian(d.Wardrobe.AsSpan(at), rgb)));
        }
        if (Section != "Outfit")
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
            if (patterns.Count < 2)
            {
                continue;
            }

            int pattern = WardrobePatterns.Read(Document.Wardrobe.AsSpan(offset, WardrobeFile.RecordSize), skirt).Id;
            Choice(
                skirt ? "Skirt texture" : "Underwear texture",
                patterns.Select(
                    p => (p.Id, p.Label)).ToList(),
                pattern,
                id => Change(
                    d =>
                    {
                        var record = d.Wardrobe.AsSpan(offset, WardrobeFile.RecordSize);
                        WardrobePatterns.Write(record, skirt, WardrobePatterns.Read(record, skirt) with
                        {
                            Id = id
                        });
                    }));
        }
    }

    private void NumberedChoice(string key, int count)
    {
        var field = CreatorDocument.Fields.First(
            f => f.Key == key);
        Choice(
            field.Label,
            Enumerable.Range(0, count)
                .Select(
                    id => (id, key == "glasses" && id == 0 ? "None" : $"{field.Label} {id + 1}"))
                .ToList(),
            (int)Document.Get(key),
            id => Change(
                d => d.Set(key, (uint)id)));
    }

    private void FieldSlider(string key)
    {
        var field = CreatorDocument.Fields.First(
            f => f.Key == key);
        var row = new HBoxContainer();
        _properties.AddChild(row);
        string caption = Section == "Chest" ? field.Label.Replace("Chest ", "") : field.Label;
        caption = char.ToUpperInvariant(caption[0]) + caption[1..];
        var label = Text(row, caption, 12);
        label.CustomMinimumSize = new(88, 30);
        label.VerticalAlignment = VerticalAlignment.Center;
        var slider = new HSlider
        {
            MinValue = 0,
            MaxValue = field.Maximum,
            Step = 1,
            Value = Document.Get(key),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new(90, 30)
        };
        var number = new SpinBox
        {
            MinValue = 0,
            MaxValue = field.Maximum,
            Step = 1,
            Value = Document.Get(key),
            CustomMinimumSize = new(54, 30)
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
            slider.DragEnded += _ => { _geometrySliderDragging = false; QueuePreview(); };
            slider.TreeExiting += () => _geometrySliderDragging = false;
        }
        slider.ValueChanged += value =>
        {
            number.SetValueNoSignal(value);
            Change(
                d => d.Set(key, (uint)value));
        };
        number.ValueChanged += value =>
        {
            slider.SetValueNoSignal(value);
            Change(
                d => d.Set(key, (uint)value));
        };
    }

    private void ColorField(string key)
    {
        ColorControl(
            CreatorDocument.Fields.First(
                f => f.Key == key).Label,
            Document.Get(key),
            value => Change(
                d => d.Set(key, value)));
    }

    private void ColorControl(string label, uint value, Action<uint> changed)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        var text = Text(row, label);
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var color = new ColorPickerButton
        {
            Color = Color.Color8((byte)(value >> 16), (byte)(value >> 8), (byte)value),
            EditAlpha = false,
            CustomMinimumSize = new(82, 32)
        };
        color.CustomMinimumSize = new(46, 30);
        row.AddChild(color);
        var hex = new LineEdit
        {
            Text = $"#{value & 0xffffff:X6}",
            CustomMinimumSize = new(78, 30),
            MaxLength = 7
        };
        hex.AddThemeFontSizeOverride("font_size", 12);
        row.AddChild(hex);
        _continuousControls.Add(color.GetPicker());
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
                    Callable.From(EndContinuousEdit).CallDeferred();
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
                    Callable.From(EndContinuousEdit).CallDeferred();
                }
            }
        };
        color.PopupClosed += EndContinuousEdit;
        color.ColorChanged += c => { hex.Text = "#" + c.ToHtml(false).ToUpperInvariant(); changed(0xff000000 | (uint)c.R8 << 16 | (uint)c.G8 << 8 | (uint)c.B8); };
        hex.TextSubmitted += text => { if (Color.HtmlIsValid(text)) { var c = Color.FromHtml(text); color.Color = c; changed(0xff000000 | (uint)c.R8 << 16 | (uint)c.G8 << 8 | (uint)c.B8); } else { hex.Text = "#" + color.Color.ToHtml(false).ToUpperInvariant(); } };
    }

    private void Choice(
        string label,
        List<(int Id, string Name)> options,
        int selected,
        Action<int> changed,
        Action? replay = null)
    {
        Text(_properties, label);
        var select = new OptionButton
        {
            CustomMinimumSize = new(0, 34),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            FitToLongestItem = false
        };
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        _properties.AddChild(row);
        row.AddChild(select);
        if (replay is not null)
        {
            var play = new Button
            {
                Icon = CreatorIcons.Get("play"),
                CustomMinimumSize = new(34, 34),
                AccessibilityName = "Play " + label.ToLowerInvariant() + " preview"
            };
            play.AddThemeConstantOverride("icon_max_width", 18);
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
            select.AddItem($"Unavailable ({selected})", selected);
            select.SetItemDisabled(at, true);
        }
        select.Select(at);
        select.ItemSelected += index => changed(select.GetItemId((int)index));
    }

    private void Hint(string message)
    {
        var hint = Text(_properties, message, 12);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.Modulate = Muted;
    }
}
