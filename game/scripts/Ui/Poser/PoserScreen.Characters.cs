using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Poser;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Ui.Editors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private CardSheet? _characterSheet;
    private bool _showRegions;

    private void OpenCharacterBrowser(Guid parent)
    {
        CharacterCardBrowser.Open(OpenCharacterSheet, AddCharacter);

        void AddCharacter(CreatorDocument document, string path)
        {
            string name = $"{document.Family} {document.Given}".Trim();

            var item = new PoserItem
            {
                ParentId = parent,
                Kind = PoserItemKind.Character,
                Source = path,
                Name = name.Length == 0 ? Path.GetFileNameWithoutExtension(path) : name
            };

            AddItem(item, _scene.BuildCharacter(item, document));
        }
    }

    private CardSheet OpenCharacterSheet(string title, Vector2I minimumSize)
    {
        _characterSheet = EditorDialogs.OpenSheet(this, new EditorDialogs.SheetOptions(title, minimumSize), () => _characterSheet = null);

        return _characterSheet;
    }

    private void RelinkCharacter()
    {
        EndInteraction();
        SceneEntry entry = Inspected!;
        CharacterCardBrowser.Open(OpenCharacterSheet, ReplaceCard);

        void ReplaceCard(CreatorDocument document, string path)
        {
            ReplaceCharacter(entry, entry.Item with
            {
                Source = path,
                CustomSlot = -1,
                OutfitChanges = entry.Item.OutfitChanges.Clear()
            }, document);
        }
    }

    private void ReplaceCharacter(SceneEntry entry, PoserItem item, CreatorDocument? document, PoserOutfit? imported = null)
    {
        PoserCharacter actor = _scene.BuildCharacter(item, document);
        item = actor.ResolveAppearance(item);

        if (imported is not null)
            Record(new ImportedOutfitEdit(entry.Index, entry.Item, item, imported));
        else if (entry.Item != item)
            Record(new SceneEdit(entry.Index, entry.Item, item));

        UpdateEntry(entry, item, actor);

        if (entry == _selected)
            Select(entry);
        else
            RefreshInspector();
    }

    private void CharacterAppearanceFields(SceneEntry entry)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        OptionButton styles = Picker("Style");
        OptionButton outfits = Picker("Outfit");
        OptionButton states = Picker("Clothing state");

        if (entry.Visual is not PoserCharacter actor)
        {
            styles.Disabled = true;
            outfits.Disabled = true;
            states.Disabled = true;

            return;
        }

        CreatorDocument document = actor.Document;

        for (var index = 0; index < document.StyleCount; index++)
            styles.AddItem(document.StyleName(index), index);

        styles.Select(entry.Item.StyleIndex);
        styles.Disabled = document.StyleCount == 1;
        outfits.AddItem("School", (int)WardrobeSlot.Uniform);
        outfits.AddItem("Sports", (int)WardrobeSlot.Sports);
        outfits.AddItem("Swimsuit", (int)WardrobeSlot.Swimsuit);
        outfits.AddItem("Club", (int)WardrobeSlot.Club);

        for (var slot = 0; slot < _scene.Outfits.Count; slot++)
        {
            if (_scene.Outfits[slot].Gender == document.Gender)
                outfits.AddItem(_scene.Outfits[slot].Name, CharacterAppearanceState.OutfitSlotCount + slot);
        }

        outfits.Select(outfits.GetItemIndex(entry.Item.OutfitKey));

        foreach (CreatorCatalog.Choice choice in CreatorCatalog.ClothingStates(document, actor.Outfit))
            states.AddItem(choice.Name, choice.Id);

        states.Select(states.GetItemIndex((int)entry.Item.Clothing));
        styles.ItemSelected += ChangeStyle;
        outfits.ItemSelected += ChangeOutfit;
        states.ItemSelected += ChangeClothing;
        OutfitFields(entry, actor, ChangeAppearance);

        if (document.Gender == 1)
        {
            SectionTitle("Effects");
            ToggleField("Bleeding", entry.Item.BodyEffects.Blood, SetBleeding);
            ToggleField("Tongue liquid", entry.Item.BodyEffects.MouthLiquid, SetMouthLiquid);

            RegionalEffects(entry, SetEffects);
        }

        void SetBleeding(bool enabled)
        {
            SetEffects(entry.Item.BodyEffects with
            {
                Blood = enabled
            });
        }

        void SetMouthLiquid(bool enabled)
        {
            SetEffects(entry.Item.BodyEffects with
            {
                MouthLiquid = enabled
            });
        }

        void SetEffects(PoserBodyEffects effects)
        {
            EditItem(entry.Item with
            {
                BodyEffects = effects
            });
        }

        OptionButton Picker(string label)
        {
            var column = new VBoxContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            row.AddChild(column);

            column.AddChild(new Label
            {
                Text = label
            });

            var picker = new OptionButton
            {
                AccessibilityName = label,
                FitToLongestItem = false,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
            };

            column.AddChild(picker);

            return picker;
        }

        void ChangeStyle(long index)
        {
            ChangeAppearance(entry.Item with
            {
                StyleIndex = styles.GetItemId((int)index)
            });
        }

        void ChangeOutfit(long index)
        {
            int key = outfits.GetItemId((int)index);

            ChangeAppearance(entry.Item with
            {
                Outfit = key < CharacterAppearanceState.OutfitSlotCount ? (WardrobeSlot)key : WardrobeSlot.Uniform,
                CustomSlot = key < CharacterAppearanceState.OutfitSlotCount ? -1 : key - CharacterAppearanceState.OutfitSlotCount
            });
        }

        void ChangeClothing(long index)
        {
            ChangeAppearance(entry.Item with
            {
                Clothing = (ClothingPreviewState)states.GetItemId((int)index)
            });
        }

        void ChangeAppearance(PoserItem item)
        {
            if (item == entry.Item)
                return;

            try
            {
                ReplaceCharacter(entry, item, document);
            }
            catch (Exception error) when (IsFileError(error))
            {
                RefreshInspector();
                Notice(error.Message);
            }
        }
    }

    private void RegionalEffects(SceneEntry entry, Action<PoserBodyEffects> apply)
    {
        PoserBodyEffects initial = entry.Item.BodyEffects;
        const int regions = (int)CharacterLiquidRegion.Head + 1;
        var sliders = new HSlider[regions + 1];
        var labels = new Label[sliders.Length];
        Add(_properties, "Body liquid overlay", null, initial.Coverage);

        var fold = new FoldableContainer
        {
            Title = "Regions",
            Folded = !_showRegions
        };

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
            HBoxContainer row = EditorToolbar.PhotoRow(panel, title);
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
                    null => new PoserBodyEffects(before.Blood, before.MouthLiquid, level)
                    {
                        Head = before.Head
                    },
                    CharacterLiquidRegion.UpperFront => before with
                    {
                        Coverage = level
                    },
                    CharacterLiquidRegion.UpperBack => before with
                    {
                        UpperBack = level
                    },
                    CharacterLiquidRegion.LowerFront => before with
                    {
                        LowerFront = level
                    },
                    CharacterLiquidRegion.LowerBack => before with
                    {
                        LowerBack = level
                    },
                    CharacterLiquidRegion.Head => before with
                    {
                        Head = level
                    },
                    _ => throw new ArgumentOutOfRangeException(nameof(index))
                };

                if (!region.HasValue)
                    for (var i = 1; i < regions; i++)
                    {
                        sliders[i].SetValueNoSignal(amount);
                        labels[i].Text = ((byte)level).ToString();
                    }
                else
                    labels[index].Text = ((byte)level).ToString();

                Show(next);
                apply(next);
            }
        }
    }
}