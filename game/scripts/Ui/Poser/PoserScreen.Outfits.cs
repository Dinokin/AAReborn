using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Poser;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Storage.Poser;
using AAReborn.Storage.Presets;
using AAReborn.Ui.Editors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private void OutfitFields(SceneEntry entry, PoserCharacter actor, Action<PoserItem> apply)
    {
        var actions = new HBoxContainer();
        _properties.AddChild(actions);
        Command(actions, $"Import {ClothingPresetStore.Extension}…", Browse);
        Command(actions, "Reset clothing", Reset);
        OutfitEdits edits = entry.Item.CurrentOutfit;
        OutfitGarments garments = actor.Outfit.Garments;
        bool male = actor.Document.Gender == 0;

        if (actor.Outfit.HasSkirt(actor.Document.Gender))
            Choice("Skirt length", CreatorCatalog.SkirtLengths, garments.SkirtLength, length => SetGarments(garments with
            {
                SkirtLength = length
            }));

        Choice("Socks", male ? CreatorCatalog.MaleSocks : CreatorCatalog.FemaleSocks, garments.Socks, socks => SetGarments(garments with
        {
            Socks = socks
        }));

        Choice("Shoes", male ? CreatorCatalog.MaleShoes : CreatorCatalog.FemaleShoes, edits.Outdoor ? garments.OutdoorShoes : garments.IndoorShoes, ChangeShoes);

        ToggleField("Outdoor shoes", edits.Outdoor, outdoor => Update(entry.Item.CurrentOutfit with
        {
            Outdoor = outdoor
        }));

        if (actor.OutfitMeshes.Count != 0)
            VisibilityPicker("Clothing meshes", actor.OutfitMeshes.Keys, new VisibilityActions(IsMeshVisible, ChangeVisibility));

        bool IsMeshVisible(string name) => edits.Meshes.TryGetValue(name, out bool visible) ? visible : actor.OutfitMeshes[name].InitiallyVisible;

        void ChangeVisibility(string name, bool visible)
        {
            OutfitEdits current = entry.Item.CurrentOutfit;

            Update(current with
            {
                Meshes = visible == actor.OutfitMeshes[name].InitiallyVisible ? current.Meshes.Remove(name) : current.Meshes.SetItem(name, visible)
            });
        }

        void Browse()
        {
            PickFile("Import outfit", [$"*{ClothingPresetStore.Extension} ; Clothing preset"], Import);
        }

        void Import(string path)
        {
            PoserOutfit preset = PoserOutfitFile.Read(path, (byte)actor.Document.Gender);
            int slot = _scene.Outfits.Count;
            _scene.Outfits.Add(preset);

            try
            {
                ReplaceCharacter(entry, entry.Item with
                {
                    Outfit = WardrobeSlot.Uniform,
                    CustomSlot = slot,
                    Clothing = ClothingPreviewState.Dressed
                }, actor.Document, preset);
            }
            catch
            {
                _scene.Outfits.RemoveAt(slot);

                throw;
            }
        }

        void Choice(string label, List<CreatorCatalog.Choice> choices, byte current, Action<byte> change)
        {
            HBoxContainer row = EditorToolbar.PhotoRow(_properties, label);

            var picker = new OptionButton
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            row.AddChild(picker);

            foreach (CreatorCatalog.Choice choice in choices)
                picker.AddItem(choice.Name, choice.Id);

            int selected = picker.GetItemIndex(current);

            if (selected < 0)
            {
                selected = choices.Count;
                picker.AddItem(current.ToString(), current);
            }

            picker.Select(selected);
            picker.ItemSelected += Pick;

            void Pick(long index)
            {
                change((byte)picker.GetItemId((int)index));
            }
        }

        void ChangeShoes(byte shoes)
        {
            SetGarments(edits.Outdoor
                ? garments with
                {
                    OutdoorShoes = shoes
                }
                : garments with
                {
                    IndoorShoes = shoes
                });
        }

        void SetGarments(OutfitGarments selection)
        {
            Update(entry.Item.CurrentOutfit with
            {
                Garments = selection
            });
        }

        void Update(OutfitEdits next)
        {
            PoserItem item = entry.Item with
            {
                OutfitChanges = entry.Item.OutfitChanges.SetItem(entry.Item.OutfitKey, next)
            };

            if (entry.Item.RequiresWardrobeChange(item))
                apply(item);
            else
                EditItem(item);
        }

        void Reset()
        {
            apply(entry.Item with
            {
                OutfitChanges = entry.Item.OutfitChanges.Remove(entry.Item.OutfitKey),
                Clothing = ClothingPreviewState.Dressed
            });
        }
    }

    private sealed record ImportedOutfitEdit(int Index, PoserItem Previous, PoserItem Current, PoserOutfit Preset) : SceneEdit(Index, Previous, Current);
}