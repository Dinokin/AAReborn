using System.Globalization;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Storage.Presets;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private static readonly Vector2I OutfitPresetDialogSize = new(360, 0);

    private void BuildOutfitPresets(List<OriginalWardrobeCatalog.Style> styles)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);

        var load = new Button
        {
            Text = "Load preset",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, CreatorControlHeight)
        };

        var save = new Button
        {
            Text = "Save preset",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, CreatorControlHeight)
        };

        row.AddChild(load);
        row.AddChild(save);
        load.Pressed += () => LoadOutfitPreset(styles);
        save.Pressed += SaveOutfitPreset;
    }

    private void LoadOutfitPreset(List<OriginalWardrobeCatalog.Style> styles)
    {
        List<ClothingPresetFile.Preset> presets;

        try
        {
            presets = ClothingPresetFile.Catalog((byte)Document.Gender);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowError("Could not list saved presets.");

            return;
        }

        if (presets.Count == 0)
        {
            ShowError("No saved presets for this character.");

            return;
        }

        presets.Sort(static (left, right) => right.ModifiedAt.CompareTo(left.ModifiedAt));
        CardSheet sheet = OpenCardSheet("Load outfit preset", OutfitPresetDialogSize);

        var choices = new OptionButton
        {
            AccessibilityName = "Outfit preset",
            FitToLongestItem = false,
            CustomMinimumSize = new Vector2(0, CreatorControlHeight)
        };

        sheet.Content.AddChild(choices);

        foreach (ClothingPresetFile.Preset preset in presets)
            choices.AddItem($"{preset.Name}    {preset.ModifiedAt:d}");

        choices.Select(0);
        DialogAction(sheet, "Load preset").Pressed += LoadSelected;
        choices.GrabFocus();

        void LoadSelected()
        {
            WardrobeOutfit? outfit;

            try
            {
                outfit = ClothingPresetFile.Read(presets[choices.Selected].FileName, (byte)Document.Gender);

                if (outfit is null || !styles.Exists(style => style.Id == outfit.Style))
                {
                    sheet.ShowError("This outfit is unavailable.");

                    return;
                }

                outfit = WardrobePatterns.MatchAvailablePatterns(outfit.ApplyPresetCompatibility(Document.Gender));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                sheet.ShowError("Could not load the preset.");

                return;
            }

            sheet.Close();
            Change(document => document.Wardrobe[_useCase] = outfit, true);
        }
    }

    private void SaveOutfitPreset()
    {
        CardSheet sheet = OpenCardSheet("Save outfit preset", OutfitPresetDialogSize);

        var name = new LineEdit
        {
            AccessibilityName = "Preset name",
            PlaceholderText = "Preset name (blank for timestamp)",
            CustomMinimumSize = new Vector2(0, CreatorControlHeight)
        };

        sheet.Content.AddChild(name);
        DialogAction(sheet, "Save preset").Pressed += SaveNamedPreset;
        name.TextSubmitted += _ => SaveNamedPreset();
        name.GrabFocus();

        void SaveNamedPreset()
        {
            string stem = name.Text.Trim();

            if (stem.Length == 0)
                stem = DateTime.Now.ToString("yyyy_MM_dd_HH_mm_ss", CultureInfo.InvariantCulture);

            if (ClothingPresetFile.FileName(stem) is not { } file)
            {
                sheet.ShowError("Enter a valid preset name.");

                return;
            }

            try
            {
                if (ClothingPresetFile.Exists(file))
                {
                    sheet.Close();
                    Confirm(OpenCardSheet("Overwrite preset?", OutfitPresetDialogSize), file, "Overwrite", () => Write(true));
                }
                else
                {
                    Write(false);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                sheet.ShowError("Could not check saved presets.");
            }

            void Write(bool overwrite)
            {
                try
                {
                    ClothingPresetFile.Save(file, Document.Wardrobe[_useCase], (byte)Document.Gender, overwrite);

                    if (!overwrite)
                        sheet.Close();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    ShowError("Could not save the preset.");
                }
            }
        }
    }
}