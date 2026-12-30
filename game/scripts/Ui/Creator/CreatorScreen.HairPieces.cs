using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Characters.Creator;
using AAReborn.Ui.Editors;
using Godot;
using static AAReborn.Ui.Editors.EditorTheme;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private readonly int[] _expandedHairPieces = new int[HairPartCount];

    private void RefreshHairOptions(VBoxContainer panel, bool revealExpanded = false)
    {
        _continuousControls.RemoveWhere(panel.IsAncestorOf);

        foreach (Node child in panel.GetChildren())
        {
            panel.RemoveChild(child);
            child.QueueFree();
        }

        VBoxContainer parent = _properties;
        _properties = panel;

        try
        {
            BuildHairPieces(panel, _hairPartIndex, revealExpanded);
            panel.AddChild(new HSeparator());
            ColorField("hairColor");
        }
        finally
        {
            _properties = parent;
        }
    }

    private void BuildHairPieces(VBoxContainer panel, int part, bool revealExpanded)
    {
        var field = $"hair{part}";
        List<CreatorCatalog.Hair> styles = CreatorCatalog.Hairs(part);
        IReadOnlyList<AauExtraHair> pieces = Document.ExtraHair(part);
        _expandedHairPieces[part] = Math.Min(_expandedHairPieces[part], pieces.Count);
        var heading = new HBoxContainer();
        panel.AddChild(heading);
        Label title = Text(heading, "Hair pieces");
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.VerticalAlignment = VerticalAlignment.Center;

        var add = new Button
        {
            Name = "AddHairPiece",
            Text = "+ Add piece",
            ToggleMode = true
        };

        heading.AddChild(add);
        add.Pressed += OpenAdd;
        AddRow(0, (int)Document.Get(field));

        for (var index = 0; index < pieces.Count; index++)
            AddRow(index + 1, pieces[index].Slot);

        void OpenAdd()
        {
            OpenCatalog(add, "Add hair piece", field, Choices(true), -1, Add, 0);
        }

        List<CreatorCatalog.Choice> Choices(bool additional)
        {
            var choices = new List<CreatorCatalog.Choice>(styles.Count);

            foreach (CreatorCatalog.Hair hair in styles)
            {
                if (!additional || hair.Model.Length > 0)
                    choices.Add(new CreatorCatalog.Choice(hair.Id, hair.Name)
                    {
                        HasHairModel = hair.Model.Length > 0
                    });
            }

            return choices;
        }

        void Add(int slot)
        {
            CloseCreatorPopover(false);
            Change(document => document.AddExtraHair(part, slot));
            _expandedHairPieces[part] = pieces.Count + 1;
            RefreshHairOptions(panel, true);
        }

        void AddRow(int rowIndex, int slot)
        {
            bool isBase = rowIndex == 0;
            bool expanded = _expandedHairPieces[part] == rowIndex;
            string label = isBase ? "Base" : $"Piece {rowIndex + 1}";
            var row = new HBoxContainer();
            panel.AddChild(row);

            var fold = new Button
            {
                Name = $"HairPieceFold{rowIndex}",
                Text = label,
                Icon = EditorIcons.Get(expanded ? "dropdown_1" : "next"),
                AccessibilityName = $"{label} settings",
                Alignment = HorizontalAlignment.Left,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            fold.AddThemeConstantOverride("icon_max_width", DefaultTextFontSize);
            row.AddChild(fold);
            fold.Pressed += ToggleFold;
            CreatorCatalog.Hair? selected = styles.Find(hair => hair.Id == slot);
            string styleName = selected?.Name ?? $"Style {slot:00} (missing)";

            var pick = new Button
            {
                Name = $"HairPieceStyle{rowIndex}",
                Text = styleName + "  ›",
                AccessibilityName = $"{label} hairstyle: {styleName}",
                TooltipText = styleName,
                CustomMinimumSize = new Vector2(0, CatalogMiniatureWidth),
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                ExpandIcon = true,
                ToggleMode = true
            };

            row.AddChild(pick);
            pick.AddThemeConstantOverride("icon_max_width", CatalogMiniatureWidth);

            if (selected is { Model.Length: > 0 })
                RegisterCatalogThumbnail(new CatalogThumbnail(pick, field, new CreatorCatalog.Choice(slot, styleName)
                {
                    HasHairModel = true
                }, Document.Gender, _propertyScroll)
                {
                    KeepCaption = true
                });

            pick.Pressed += OpenStyles;

            if (!expanded)
                return;

            if (revealExpanded)
                _propertyScroll.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, row);

            var adjustKey = $"hairAdjust{part}";
            var flipKey = $"hairFlip{part}";

            if (isBase)
                FieldSlider(adjustKey);
            else
                FieldSlider(adjustKey, pieces[rowIndex - 1].Adjustment, Adjust, byte.MaxValue);

            var actions = new HBoxContainer();
            panel.AddChild(actions);

            var flip = new CheckBox
            {
                Text = "Flip",
                ButtonPressed = isBase ? Document.Get(flipKey) != 0 : pieces[rowIndex - 1].Flip != 0,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            actions.AddChild(flip);
            SpinBox? variant = null;
            flip.Toggled += Flip;

            if (!isBase)
            {
                variant = new SpinBox
                {
                    Name = "HairFlipVariant",
                    AccessibilityName = "Flip variant",
                    TooltipText = "Flip variant",
                    MinValue = 1,
                    MaxValue = byte.MaxValue,
                    Value = Math.Max(1, (int)pieces[rowIndex - 1].Flip),
                    Visible = flip.ButtonPressed,
                    CustomMinimumSize = new Vector2(SliderNumberWidth, EditorRowHeight)
                };

                actions.AddChild(variant);
                variant.ValueChanged += SetFlipVariant;

                var remove = new Button
                {
                    Name = "RemoveHairPiece",
                    Text = "Remove",
                    AccessibilityName = $"Remove {label}"
                };

                actions.AddChild(remove);
                remove.Pressed += Remove;
            }

            void ToggleFold()
            {
                _expandedHairPieces[part] = expanded ? -1 : rowIndex;
                RefreshHairOptions(panel);
            }

            void OpenStyles()
            {
                OpenCatalog(pick, $"{label} hairstyle", field, Choices(!isBase), slot, Replace, 0);
            }

            void Replace(int chosen)
            {
                CloseCreatorPopover(false);

                if (isBase)
                    Change(document => document.Set(field, (uint)chosen));
                else if (chosen != slot)
                    SetExtra(CurrentExtra() with
                    {
                        Slot = checked((byte)chosen)
                    });

                _expandedHairPieces[part] = rowIndex;
                RefreshHairOptions(panel);
            }

            void Adjust(uint amount)
            {
                SetExtra(CurrentExtra() with
                {
                    Adjustment = (byte)amount
                });
            }

            void Flip(bool enabled)
            {
                if (variant is null)
                {
                    Change(document => document.Set(flipKey, enabled ? 1u : 0u));
                }
                else
                {
                    variant.Visible = enabled;
                    SetFlipVariant(enabled ? variant.Value : 0);
                }
            }

            void SetFlipVariant(double number)
            {
                SetExtra(CurrentExtra() with
                {
                    Flip = (byte)number
                });
            }

            void Remove()
            {
                SetExtra(null);
                _expandedHairPieces[part] = rowIndex - 1;
                RefreshHairOptions(panel);
            }

            AauExtraHair CurrentExtra() => Document.ExtraHair(part)[rowIndex - 1];

            void SetExtra(AauExtraHair? piece)
            {
                Change(document => document.SetExtraHair(part, rowIndex - 1, piece));
            }
        }
    }
}