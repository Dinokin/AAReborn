using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Reborn;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private sealed record ImportedOutfitEdit(int Index, PoserItem Previous, PoserItem Current, PoserOutfit Preset) : SceneEdit(Index, Previous, Current);

    private bool _showOutfitMeshes;
    private bool _showRegions;

    private void OutfitFields(SceneEntry entry, PoserCharacter actor, Action<PoserItem> apply)
    {
        var actions = new HBoxContainer();
        _properties.AddChild(actions);
        Command(actions, "Import .cloth…", Browse);
        Command(actions, "Reset clothing", Reset);
        OutfitEdits edits = entry.Item.CurrentOutfit;
        OutfitGarments garments = actor.Outfit.Garments;
        bool male = actor.Document.Gender == 0;

        if (actor.Outfit.HasSkirt(actor.Document.Gender))
            Choice("Skirt length", CreatorScreen.SkirtLengths, garments.SkirtLength, length => SetGarments(garments with { SkirtLength = length }));

        Choice("Socks", male ? CreatorScreen.MaleSocks : CreatorScreen.FemaleSocks, garments.Socks, socks => SetGarments(garments with { Socks = socks }));
        Choice("Shoes", male ? CreatorScreen.MaleShoes : CreatorScreen.FemaleShoes, edits.Outdoor ? garments.OutdoorShoes : garments.IndoorShoes, ChangeShoes);
        ToggleField("Outdoor shoes", edits.Outdoor, outdoor => Update(entry.Item.CurrentOutfit with { Outdoor = outdoor }));

        var fold = new FoldableContainer { Title = "Clothing meshes", Folded = !_showOutfitMeshes };
        _properties.AddChild(fold);
        fold.FoldingChanged += Expand;

        if (_showOutfitMeshes)
            Expand(false);

        void Expand(bool folded)
        {
            _showOutfitMeshes = !folded;
            if (folded || fold.GetChildCount() != 0)
                return;

            var rows = new VBoxContainer();
            fold.AddChild(rows);

            foreach ((string name, PoserCharacter.GarmentMesh mesh) in actor.OutfitMeshes)
            {
                var toggle = new CheckBox { Text = name, ButtonPressed = mesh.Node.Visible, ClipText = true, TooltipText = name };
                rows.AddChild(toggle);
                toggle.Toggled += ChangeVisibility;

                void ChangeVisibility(bool visible)
                {
                    OutfitEdits current = entry.Item.CurrentOutfit;
                    Update(current with { Meshes = visible == mesh.InitiallyVisible ? current.Meshes.Remove(name) : current.Meshes.SetItem(name, visible) });
                }
            }
        }

        void Browse()
        {
            PickFile("Import outfit", ["*.cloth ; Clothing preset"], Import);
        }

        void Import(string path)
        {
            using var asset = new PoserAssetSource(path);
            using Stream stream = asset.OpenRead();
            Span<byte> packed = stackalloc byte[ClothingPresetFormat.FileSize];
            stream.ReadExactly(packed);
            byte gender = (byte)actor.Document.Gender;

            if (stream.ReadByte() != -1 || ClothingPresetFormat.Decode(packed, gender) is not { } outfit)
                throw new InvalidDataException("Choose a compatible clothing preset for this character.");

            if (!OriginalWardrobeCatalog.Styles(gender, Assets.Instance.ReadMember, Assets.Instance.MemberPacks).Exists(style => style.Id == outfit.Style))
                throw new InvalidDataException("This clothing style is not installed.");

            var preset = new PoserOutfit(Path.GetFileNameWithoutExtension(asset.Name), gender, WardrobePatterns.MatchAvailablePatterns(outfit.ApplyPresetCompatibility(gender)));
            int slot = _outfits.Count;
            _outfits.Add(preset);

            try
            {
                ReplaceCharacter(entry, entry.Item with { Outfit = WardrobeSlot.Uniform, CustomSlot = slot, Clothing = ClothingPreviewState.Dressed }, actor.Document, preset);
            }
            catch
            {
                _outfits.RemoveAt(slot);
                throw;
            }
        }

        void Choice(string label, List<CreatorCatalog.Choice> choices, byte current, Action<byte> change)
        {
            HBoxContainer row = CreatorScreen.PhotoRow(_properties, label);
            var picker = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddChild(picker);

            foreach (CreatorCatalog.Choice choice in choices)
                picker.AddItem(choice.Name, choice.Id);

            if (picker.GetItemIndex(current) < 0)
                picker.AddItem(current.ToString(), current);

            picker.Select(picker.GetItemIndex(current));
            picker.ItemSelected += Pick;

            void Pick(long index)
            {
                change((byte)picker.GetItemId((int)index));
            }
        }

        void ChangeShoes(byte shoes)
        {
            SetGarments(edits.Outdoor ? garments with { OutdoorShoes = shoes } : garments with { IndoorShoes = shoes });
        }

        void SetGarments(OutfitGarments selection)
        {
            Update(entry.Item.CurrentOutfit with { Garments = selection });
        }

        void Update(OutfitEdits next)
        {
            PoserItem item = entry.Item with { OutfitChanges = entry.Item.OutfitChanges.SetItem(entry.Item.OutfitKey, next) };

            if (entry.Item.RequiresWardrobeChange(item))
                apply(item);
            else
                EditItem(item);
        }

        void Reset()
        {
            apply(entry.Item with { OutfitChanges = entry.Item.OutfitChanges.Remove(entry.Item.OutfitKey), Clothing = ClothingPreviewState.Dressed });
        }
    }

    private void RegionalEffects(SceneEntry entry, Action<PoserBodyEffects> apply)
    {
        PoserBodyEffects initial = entry.Item.BodyEffects;
        const int regions = (int)CharacterLiquidRegion.Head + 1;
        var sliders = new HSlider[regions + 1];
        var labels = new Label[sliders.Length];
        Add(_properties, "Body liquid overlay", null, initial.Coverage);
        var fold = new FoldableContainer { Title = "Regions", Folded = !_showRegions };
        _properties.AddChild(fold);
        fold.FoldingChanged += folded => _showRegions = !folded;
        var rows = new VBoxContainer();
        fold.AddChild(rows);
        Add(rows, "Upper front", CharacterLiquidRegion.UpperFront, initial.Coverage);
        Add(rows, "Upper back", CharacterLiquidRegion.UpperBack, initial.UpperBack);
        Add(rows, "Lower front", CharacterLiquidRegion.LowerFront, initial.LowerFront);
        Add(rows, "Lower back", CharacterLiquidRegion.LowerBack, initial.LowerBack);
        Add(rows, "Head", CharacterLiquidRegion.Head, initial.Head);
        Show(initial);

        void Show(PoserBodyEffects levels)
        {
            labels[0].Text = levels.Mixed ? "Mixed" : ((byte)levels.Coverage).ToString();
            sliders[0].SetValueNoSignal((byte)levels.Coverage);
        }

        void Add(VBoxContainer panel, string title, CharacterLiquidRegion? region, PoserLiquidCoverage initialLevel)
        {
            int index = region.HasValue ? (int)region.Value + 1 : 0;
            HBoxContainer row = CreatorScreen.PhotoRow(panel, title);
            HSlider slider = PhotoCharacterControls.PhotoSlider(title, new Vector2I(0, (int)PoserLiquidCoverage.Heavy), 1, (byte)initialLevel);
            slider.TickCount = (int)PoserLiquidCoverage.Heavy + 1;
            row.AddChild(slider);
            sliders[index] = slider;
            labels[index] = PhotoCharacterControls.AdjustmentReadout(row, ((byte)initialLevel).ToString());
            slider.ValueChanged += Update;

            void Update(double amount)
            {
                var level = (PoserLiquidCoverage)(byte)amount;
                PoserBodyEffects before = entry.Item.BodyEffects;
                PoserBodyEffects next = region switch
                {
                    null => new PoserBodyEffects(before.Blood, before.MouthLiquid, level) { Head = before.Head },
                    CharacterLiquidRegion.UpperFront => before with { Coverage = level },
                    CharacterLiquidRegion.UpperBack => before with { UpperBack = level },
                    CharacterLiquidRegion.LowerFront => before with { LowerFront = level },
                    CharacterLiquidRegion.LowerBack => before with { LowerBack = level },
                    CharacterLiquidRegion.Head => before with { Head = level },
                    _ => throw new ArgumentOutOfRangeException(nameof(index))
                };

                if (!region.HasValue)
                {
                    for (int i = 1; i < regions; i++)
                    {
                        sliders[i].SetValueNoSignal(amount);
                        labels[i].Text = ((byte)level).ToString();
                    }
                }
                else
                {
                    labels[index].Text = ((byte)level).ToString();
                }

                Show(next);
                apply(next);
            }
        }
    }
}