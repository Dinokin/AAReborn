using AAReborn.Characters.Creator;
using AAReborn.Characters.Personalities;
using Godot;
using static AAReborn.Ui.Editors.EditorTheme;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int TraitGridColumns = 2;
    private const int TraitHorizontalSeparation = 6;
    private const int TraitVerticalSeparation = 8;
    private const int PreferenceColumns = 2;
    private const int PreferenceHorizontalSeparation = 6;
    private const int PreferenceVerticalSeparation = 8;
    private static readonly Vector2 TraitButtonSize = new(124, 26);
    private static readonly Vector2 PreferenceButtonMinimumSize = new(124, 26);
    private static readonly Vector2 ItemEditMinimumSize = new(0, 26);
    private static readonly Vector2 RandomItemMinimumSize = new(60, 26);

    private void AddPropertyDivider()
    {
        AddPropertyDivider(_properties);
    }

    private static void AddPropertyDivider(Container parent)
    {
        var divider = new HSeparator();
        divider.AddThemeConstantOverride("separation", PanelBorderWidth);
        parent.AddChild(divider);
    }

    private void BuildPreferences()
    {
        var grid = new GridContainer
        {
            Columns = PreferenceColumns
        };

        grid.AddThemeConstantOverride("h_separation", PreferenceHorizontalSeparation);
        grid.AddThemeConstantOverride("v_separation", PreferenceVerticalSeparation);
        _properties.AddChild(grid);

        foreach ((CreatorPreference Preference, string Label) preference in CreatorPersonality.Preferences)
        {
            string preferenceKey = CreatorPersonality.PreferenceKey(preference.Preference);

            var preferenceButton = new Button
            {
                Name = $"Preference{(int)preference.Preference}",
                Text = preference.Label,
                ToggleMode = true,
                MouseDefaultCursorShape = CursorShape.PointingHand,
                ButtonPressed = Document.Get(preferenceKey) != 0,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = PreferenceButtonMinimumSize
            };

            void OnToggled(bool enabled)
            {
                uint preferenceFlag = enabled ? 1u : 0u;
                Change(document => document.Set(preferenceKey, preferenceFlag));
            }

            preferenceButton.Toggled += OnToggled;
            grid.AddChild(preferenceButton);
        }

        AddPropertyDivider();

        foreach ((CreatorItem Item, string Label) item in CreatorPersonality.Items)
            BuildItem(item.Item, item.Label);
    }

    private void BuildItem(CreatorItem item, string label)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", ChoiceRowSeparation);
        _properties.AddChild(row);
        Label caption = Text(row, label);
        caption.CustomMinimumSize = new Vector2(InlineFieldLabelWidth, 0);
        caption.SizeFlagsVertical = SizeFlags.ShrinkCenter;

        var edit = new LineEdit
        {
            Name = $"{item}Item",
            Text = Document.GetItem(item),
            AccessibilityName = label,
            MaxLength = CreatorDocument.MaximumItemCharacters,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = ItemEditMinimumSize
        };

        var random = new Button
        {
            Name = $"Random{item}Item",
            Text = "Random",
            AccessibilityName = $"Random {label}",
            MouseDefaultCursorShape = CursorShape.PointingHand,
            CustomMinimumSize = RandomItemMinimumSize
        };

        void OnTextChanged(string itemText)
        {
            Change(document => document.SetItem(item, itemText));
        }

        void OnRandom()
        {
            try
            {
                string randomItemText = Document.CreateRandomItem(item);
                Change(document => document.SetItem(item, randomItemText));
                edit.Text = randomItemText;
            }
            catch (Exception error) when (error is IOException or InvalidDataException)
            {
                ShowError(error.Message);
            }
        }

        edit.TextChanged += OnTextChanged;
        random.Pressed += OnRandom;
        row.AddChild(edit);
        row.AddChild(random);
    }

    private void BuildVoiceControls()
    {
        List<CreatorCatalog.Choice> personalityChoices = CreatorCatalog.Personalities(Document.BaseGender);
        var selectedPersonalityId = (int)Document.Get("personality");

        Choice("Personality", personalityChoices, selectedPersonalityId, personalityId =>
        {
            Change(d =>
            {
                var personalityValue = (uint)personalityId;
                d.Set("personality", personalityValue);
            });

            PlayVoicePreview();
        }, PlayVoicePreview);

        List<CreatorCatalog.Choice> pitchChoices =
        [
            new(0, "Lowest"),
            new(1, "Low"),
            new(2, "Normal"),
            new(3, "High"),
            new(4, "Highest")
        ];

        var selectedPitch = (int)Document.Get("voicePitch");

        Choice("Voice pitch", pitchChoices, selectedPitch, pitchId =>
        {
            Change(d =>
            {
                var pitchValue = (uint)pitchId;
                d.Set("voicePitch", pitchValue);
            });

            PlayVoicePreview();
        }, PlayVoicePreview);
    }

    private void BuildPersonalityCharacter()
    {
        BuildVoiceControls();
        AddPropertyDivider();

        foreach (string key in new[]
        {
            "intelligence",
            "strength"
        })
        {
            string statisticLabel = CreatorDocument.FieldsByKey[key].Label;

            List<CreatorCatalog.Choice> statisticTierChoices =
            [
                new(0, "Very low"),
                new(1, "Low"),
                new(2, "Average"),
                new(3, "High"),
                new(4, "Very high")
            ];

            var selectedStatisticTier = (int)Document.Get(key);
            Choice(statisticLabel, statisticTierChoices, selectedStatisticTier, statisticTier => Change(d => d.SetStatistic(key, statisticTier)));
        }

        List<CreatorCatalog.Choice> sociabilityChoices =
        [
            new(0, "Very low"),
            new(1, "Low"),
            new(2, "Average"),
            new(3, "High"),
            new(4, "Very high")
        ];

        var selectedSociability = (int)Document.Get("sociability");

        Choice("Sociability", sociabilityChoices, selectedSociability, sociabilityId => Change(d =>
        {
            var sociabilityValue = (uint)sociabilityId;
            d.Set("sociability", sociabilityValue);
        }));

        List<CreatorCatalog.Choice> fightingStyleChoices =
        [
            new(0, "All-out"),
            new(1, "One blow"),
            new(2, "Exotic")
        ];

        var selectedFightingStyle = (int)Document.Get("fightingStyle");

        Choice("Fighting style", fightingStyleChoices, selectedFightingStyle, fightingStyleId => Change(d =>
        {
            var fightingStyleValue = (uint)fightingStyleId;
            d.Set("fightingStyle", fightingStyleValue);
        }));

        List<CreatorCatalog.Choice> virtueChoices =
        [
            new(0, "Lowest"),
            new(1, "Low"),
            new(2, "Normal"),
            new(3, "High"),
            new(4, "Highest")
        ];

        var selectedVirtue = (int)Document.Get("virtue");

        Choice("Virtue", virtueChoices, selectedVirtue, virtueId => Change(d =>
        {
            var virtueValue = (uint)virtueId;
            d.Set("virtue", virtueValue);
        }));

        List<CreatorCatalog.Choice> orientationChoices =
        [
            new(0, "Straight"),
            new(1, "Leans straight"),
            new(2, "Bisexual"),
            new(3, "Leans gay"),
            new(4, "Gay")
        ];

        var selectedOrientation = (int)Document.Get("orientation");

        Choice("Orientation", orientationChoices, selectedOrientation, orientationId => Change(d =>
        {
            var orientationValue = (uint)orientationId;
            d.Set("orientation", orientationValue);
        }));

        AddPropertyDivider();

        var rainbow = new CheckBox
        {
            Text = "Rainbow Card",
            ButtonPressed = Document.Get("rainbowCard") != 0,
            CustomMinimumSize = new Vector2(0, EditorControlHeight)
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

        foreach ((int Index, string Label) trait in CreatorDocument.Traits)
        {
            int traitIndex = trait.Index;
            var traitKey = $"trait{traitIndex}";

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
                Change(d => d.SetTrait(traitIndex, enabled));

                foreach ((Button Button, string Key) traitControl in checks)
                {
                    Button traitButton = traitControl.Button;
                    bool traitEnabled = Document.Get(traitControl.Key) != 0;
                    traitButton.SetPressedNoSignal(traitEnabled);
                }
            };
        }
    }
}