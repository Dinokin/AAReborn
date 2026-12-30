using System.Collections.Immutable;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Ui.Editors;
using Godot;
using static AAReborn.Ui.Editors.EditorTheme;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int MinimumSelectablePatternCount = 2;

    private static readonly string[] PalettePartNames =
    [
        "Top 1",
        "Top 2",
        "Top 3",
        "Top 4",
        "Bottom 1",
        "Bottom 2",
        "Underwear",
        "Socks",
        "Indoor shoes",
        "Outdoor shoes"
    ];

    private VBoxContainer? _clothingContent;
    private VBoxContainer? _clothingOptions;
    private int _clothingOptionsRevision;

    private void BuildClothing()
    {
        List<CreatorCatalog.Choice> wardrobeSlots =
        [
            new((int)WardrobeSlot.Uniform, "Uniform"),
            new((int)WardrobeSlot.Sports, "Sports"),
            new((int)WardrobeSlot.Swimsuit, "Swimsuit"),
            new((int)WardrobeSlot.Club, "Club")
        ];

        var destination = new OptionButton
        {
            AccessibilityName = "Copy outfit to use case",
            FitToLongestItem = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, EditorControlHeight)
        };

        foreach (CreatorCatalog.Choice useCase in wardrobeSlots)
            destination.AddItem(useCase.Name, useCase.Id);

        void RefreshDestination()
        {
            for (var itemIndex = 0; itemIndex < destination.ItemCount; itemIndex++)
                destination.SetItemDisabled(itemIndex, destination.GetItemId(itemIndex) == _useCase);

            if (destination.GetSelectedId() == _useCase)
            {
                int nextSlotId = (_useCase + 1) % CharacterAppearanceState.OutfitSlotCount;
                destination.Select(destination.GetItemIndex(nextSlotId));
            }
        }

        void SelectUseCase(int slotId)
        {
            if (_useCase == slotId)
                return;

            _useCase = slotId;
            RefreshDestination();
            RefreshClothingContent();
            RefreshClothingStates();
            QueuePreview();
        }

        Choice("Use case", wardrobeSlots, _useCase, SelectUseCase);

        var copyRow = new HBoxContainer();
        copyRow.AddThemeConstantOverride("separation", ChoiceRowSeparation);
        _properties.AddChild(copyRow);
        Label caption = Text(copyRow, "Copy to");
        caption.CustomMinimumSize = new Vector2(InlineFieldLabelWidth, 0);
        caption.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        copyRow.AddChild(destination);
        RefreshDestination();

        var copy = new Button
        {
            Text = "Copy",
            TooltipText = "Copy the outfit, colors and patterns in this use case",
            CustomMinimumSize = new Vector2(0, EditorControlHeight)
        };

        copyRow.AddChild(copy);

        copy.Pressed += () =>
        {
            var sourceSlot = (WardrobeSlot)_useCase;
            var destinationSlot = (WardrobeSlot)destination.GetSelectedId();
            Change(document => document.CopyOutfit(sourceSlot, destinationSlot));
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
        _continuousControls.RemoveWhere(_clothingContent!.IsAncestorOf);

        foreach (Node child in _clothingContent.GetChildren())
        {
            _clothingContent.RemoveChild(child);
            child.QueueFree();
        }

        VBoxContainer propertiesParent = _properties;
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
            return;

        if (_popoverTrigger is not null && _clothingOptions.IsAncestorOf(_popoverTrigger))
            CloseCreatorPopover(false);

        _continuousControls.RemoveWhere(_clothingOptions.IsAncestorOf);
        _clothingOptionsRevision++;

        foreach (Node child in _clothingOptions.GetChildren())
        {
            _clothingOptions.RemoveChild(child);
            child.QueueFree();
        }

        VBoxContainer propertiesParent = _properties;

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
        List<OriginalWardrobeCatalog.Style> styles = CreatorCatalog.OutfitStyles(Document.Gender);

        BuildOutfitPresets(styles);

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
        WardrobeOutfit outfit = Document.Wardrobe[(int)useCase];

        foreach (bool skirt in new[]
        {
            true,
            false
        })
        {
            if (skirt ? !style.Skirt : !style.Underwear)
                continue;

            IReadOnlyList<WardrobePatterns.Choice> patterns = WardrobePatterns.List(selected, skirt);

            if (patterns.Count < MinimumSelectablePatternCount)
                continue;

            WardrobePattern pattern = outfit.Pattern(skirt);
            string patternLabel = skirt ? "Skirt texture" : "Underwear texture";
            string patternField = skirt ? "skirtPattern" : "underwearPattern";
            var patternChoices = new List<CreatorCatalog.Choice>(patterns.Count);
            var available = false;

            foreach (WardrobePatterns.Choice choice in patterns)
            {
                patternChoices.Add(new CreatorCatalog.Choice(choice.Id, choice.Label));
                available |= choice.Id == pattern.Id;
            }

            const int adjustmentColumns = 3;

            var adjustments = new GridContainer
            {
                Columns = adjustmentColumns
            };

            CatalogChoices(patternLabel, patternField, patternChoices, pattern.Id, SelectPattern, selected);
            _properties.AddChild(adjustments);
            ShowAdjustments(available && pattern.Id != 0);

            void SelectPattern(int patternId)
            {
                Update(pattern with
                {
                    Id = patternId
                });

                ShowAdjustments(patternId != 0);
            }

            void ShowAdjustments(bool visible)
            {
                adjustments.Visible = visible;

                if (!visible || adjustments.GetChildCount() != 0)
                    return;

                AddSlider("Hue", WardrobePattern.MinHue, WardrobePattern.MaxHue, pattern.Hue).ValueChanged += hue => Update(pattern with
                {
                    Hue = (int)hue
                });

                AddSlider("Lightness", WardrobePattern.MinLightness, WardrobePattern.MaxLightness, pattern.Lightness).ValueChanged += lightness => Update(pattern with
                {
                    Lightness = (int)lightness
                });

                AddSlider("Shadow hue", WardrobePattern.MinHue, WardrobePattern.MaxHue, pattern.ShadowHue).ValueChanged += hue => Update(pattern with
                {
                    ShadowHue = (int)hue
                });

                AddSlider("Shadow lightness", WardrobePattern.MinLightness, WardrobePattern.MaxLightness, pattern.ShadowLightness).ValueChanged += lightness => Update(pattern with
                {
                    ShadowLightness = (int)lightness
                });
            }

            HSlider AddSlider(string title, int minimum, int maximum, int initial)
            {
                Text(adjustments, title).VerticalAlignment = VerticalAlignment.Center;

                var slider = new HSlider
                {
                    AccessibilityName = $"{patternLabel} {title}",
                    MinValue = minimum,
                    MaxValue = maximum,
                    Step = 1,
                    Value = initial,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    Scrollable = false
                };

                adjustments.AddChild(slider);
                Label amount = Text(adjustments, initial.ToString());
                amount.CustomMinimumSize = new Vector2(SliderNumberWidth, EditorRowHeight);
                amount.HorizontalAlignment = HorizontalAlignment.Right;
                amount.VerticalAlignment = VerticalAlignment.Center;
                _continuousControls.Add(slider);
                slider.DragStarted += _history.BeginGesture;
                slider.DragEnded += _ => EndContinuousEdit();
                slider.ValueChanged += position => amount.Text = position.ToString("0");

                return slider;
            }

            void Update(WardrobePattern edited)
            {
                pattern = edited;
                Change(ApplyPattern);
            }

            void ApplyPattern(CreatorDocument document)
            {
                document.SetOutfitPattern(useCase, skirt, pattern);
            }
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
        List<CreatorCatalog.Choice> choices = OutfitStyleChoices(styles);
        int styleId = Document.Wardrobe[(int)slot].Style;
        VBoxContainer panel = _properties;
        var options = new VBoxContainer();
        CatalogChoices("Style", "outfit", choices, styleId, SelectBaseStyle);
        panel.AddChild(options);
        BuildBaseChoices(styles.Find(candidate => candidate.Id == styleId));

        void SelectBaseStyle(int selectedId)
        {
            if (!panel.IsInsideTree())
                return;

            OriginalWardrobeCatalog.Style selected = styles.First(candidate => candidate.Id == selectedId);
            Change(document => document.SelectOutfitStyle(slot, selected));
            _continuousControls.RemoveWhere(options.IsAncestorOf);
            panel.RemoveChild(options);
            options.QueueFree();
            options = new VBoxContainer();
            panel.AddChild(options);
            BuildBaseChoices(selected);
        }

        void BuildBaseChoices(OriginalWardrobeCatalog.Style? selected)
        {
            VBoxContainer parent = _properties;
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
        VBoxContainer panel = _properties;
        bool male = Document.Gender == 0;
        List<CreatorCatalog.Choice> shoes = male ? CreatorCatalog.MaleShoes : CreatorCatalog.FemaleShoes;
        HBoxContainer? opacityRow = null;
        Choice("Socks", male ? CreatorCatalog.MaleSocks : CreatorCatalog.FemaleSocks, selections.Socks, SelectSocks);

        if (!male)
        {
            opacityRow = BuildPantyhoseOpacity(slot);
            opacityRow.Visible = selections.Socks == OriginalLegSelection.IntegratedSockSelection;
        }

        Choice("Indoor shoes", shoes, selections.IndoorShoes, id => Select(selections with
        {
            IndoorShoes = (byte)id
        }, false));

        Choice("Outdoor shoes", shoes, selections.OutdoorShoes, id => Select(selections with
        {
            OutdoorShoes = (byte)id
        }, true));

        Choice("Skirt length", CreatorCatalog.SkirtLengths, selections.SkirtLength, id => Select(selections with
        {
            SkirtLength = (byte)id
        }));

        void SelectSocks(int id)
        {
            Select(selections with
            {
                Socks = (byte)id
            });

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
        Label caption = Text(row, "Opacity");
        caption.CustomMinimumSize = new Vector2(InlineFieldLabelWidth, EditorRowHeight);
        caption.VerticalAlignment = VerticalAlignment.Center;

        var slider = new HSlider
        {
            AccessibilityName = "Pantyhose opacity",
            MaxValue = FullOpacityPercent,
            Step = 1,
            Value = Math.Round(Document.PantyhoseOpacity(slot) * (double)FullOpacityPercent / byte.MaxValue),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(SliderWidth, EditorRowHeight),
            Scrollable = false
        };

        row.AddChild(slider);
        Label percent = Text(row, $"{slider.Value:0}%");
        percent.CustomMinimumSize = new Vector2(SliderNumberWidth, EditorRowHeight);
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
            var opacity = (byte)Math.Round(percentage * byte.MaxValue / FullOpacityPercent, MidpointRounding.AwayFromZero);
            Change(document => document.SetPantyhoseOpacity(slot, opacity));
        }
    }

    private void BuildOutfitColors(List<OriginalWardrobeCatalog.Style> styles)
    {
        var useCase = (WardrobeSlot)_useCase;
        int revision = _clothingOptionsRevision;
        int styleId = Document.Wardrobe[(int)useCase].Style;
        OriginalWardrobeCatalog.Style? style = styles.Find(candidate => candidate.Id == styleId);

        if (style is null)
        {
            Hint("This outfit is not installed. Its saved colors are preserved.");

            return;
        }

        ImmutableArray<uint> palette = Document.OutfitPalette(useCase);

        for (var part = 0; part < PalettePartNames.Length; part++)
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
}