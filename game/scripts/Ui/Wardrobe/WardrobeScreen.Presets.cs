using System.Globalization;
using AAReborn.Characters.Appearance;
using AAReborn.Storage.Presets;
using Godot;

namespace AAReborn.Ui.Wardrobe;

public partial class WardrobeScreen
{
    private void OpenPresetSave()
    {
        NameDialog(W("save", "Save preset"), ClothingPresetStore.MaximumFileStemCharacters, Save);

        void Save(string name, Label error)
        {
            if (name.Length == 0)
                name = DateTime.Now.ToString("yyyy_MM_dd_HH_mm_ss", CultureInfo.InvariantCulture);

            if (ClothingPresetStore.FileName(name) is not { } file)
            {
                error.Text = W("invalid", "Enter a valid preset name.");

                return;
            }

            try
            {
                if (ClothingPresetStore.Exists(file))
                {
                    Confirm(W("overwrite", "Overwrite preset?"), name, () => Write(true));
                }
                else
                {
                    Dismiss();
                    Write(false);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Message(W("checkFailed", "Could not check saved presets."));
            }

            void Write(bool overwrite)
            {
                try
                {
                    ClothingPresetStore.Save(file, CurrentOutfit, (byte)_gender, overwrite);
                    PresetCue?.Invoke(MenuSound.Confirm);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Message(W("saveFailed", "Could not save the preset."));
                }
            }
        }
    }

    private void OpenPresetLoad()
    {
        List<ClothingPresetStore.Preset> presets;

        try
        {
            presets = ClothingPresetStore.Catalog((byte)_gender);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Message(W("listFailed", "Could not list saved presets."));

            return;
        }

        ShowPresets(presets);
    }

    private void ShowPresets(List<ClothingPresetStore.Preset> presets)
    {
        if (presets.Count == 0)
        {
            Message(W("empty", "No saved presets for this character."));

            return;
        }

        VBoxContainer list = ChoiceList(W("load", "Load preset"), presets.Count);
        Panel panel = _modal!.GetNode<Panel>("Dialog");
        Button sort = Command(panel, "Sort", W("date", "Date"), new Rect2(131, panel.Size.Y - 54, 106, ChoiceHeight));
        Button delete = Command(panel, "Delete", W("delete", "Delete"), new Rect2(246, panel.Size.Y - 54, 106, ChoiceHeight));
        sort.ToggleMode = true;
        delete.ToggleMode = true;
        var rows = new Dictionary<string, Button>(presets.Count, StringComparer.Ordinal);
        sort.Pressed += Populate;
        Populate();

        void Populate()
        {
            sort.Text = sort.ButtonPressed ? W("name", "Name") : W("date", "Date");

            if (sort.ButtonPressed)
                presets.Sort(static (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name));
            else
                presets.Sort(static (left, right) => right.ModifiedAt.CompareTo(left.ModifiedAt));

            for (var index = 0; index < presets.Count; index++)
            {
                ClothingPresetStore.Preset preset = presets[index];

                if (rows.TryGetValue(preset.FileName, out Button? row))
                {
                    list.MoveChild(row, index);

                    continue;
                }

                row = ListButton(list, $"{preset.Name}    {preset.ModifiedAt:d}", false);
                rows.Add(preset.FileName, row);
                row.Pressed += Select;

                void Select()
                {
                    if (delete.ButtonPressed)
                        Confirm(W("deletePrompt", "Delete preset?"), preset.Name, Delete);
                    else
                        Load();

                    void Delete()
                    {
                        try
                        {
                            ClothingPresetStore.Delete(preset.FileName);
                            presets.Remove(preset);
                            ShowPresets(presets);
                        }
                        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                        {
                            Message(W("deleteFailed", "Could not delete the preset."));
                        }
                    }

                    void Load()
                    {
                        try
                        {
                            WardrobeOutfit? outfit = ClothingPresetStore.Read(preset.FileName, (byte)_gender)?.CompatiblePreset(_gender, _catalog);

                            if (outfit is null)
                            {
                                Message(W("unavailable", "This outfit is unavailable."));

                                return;
                            }

                            CurrentOutfit = outfit;
                            Dismiss();
                            RefreshOutfit();
                            PresetCue?.Invoke(MenuSound.Confirm);
                        }
                        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                        {
                            Message(W("loadFailed", "Could not load the preset."));
                        }
                    }
                }
            }
        }
    }
}