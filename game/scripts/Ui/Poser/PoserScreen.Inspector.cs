using AAReborn.Poser;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Ui.Editors;
using Godot;
using EditorInspector = AAReborn.Ui.Editors.EditorInspector;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly EditorInspector _inspector = new()
    {
        Name = "Inspector",
        Docked = true,
        Visible = false
    };

    private readonly Label _inspectorKind = new()
    {
        VerticalAlignment = VerticalAlignment.Center
    };

    private readonly LineEdit _inspectorName = new()
    {
        AccessibilityName = "Item name",
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        SelectAllOnFocus = true
    };

    private readonly VBoxContainer _inspectorRail = new();
    private readonly SpinBox?[] _transformFields = new SpinBox?[9];

    private CharacterTab _characterTab;
    private Button _relinkCharacter = null!;

    private bool _transformFolded;

    private VBoxContainer _properties => _buildingPanel ?? _inspector.Properties;

    private PoserItem CurrentItem => Inspected!.Item;

    private void VisibilityPicker(string label, IEnumerable<string> names, VisibilityActions actions)
    {
        var picker = new MenuButton
        {
            AccessibilityName = label,
            ClipText = true,
            Icon = EditorIcons.Get("dropdown_1"),
            IconAlignment = HorizontalAlignment.Right,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            Flat = false
        };

        EditorToolbar.PhotoRow(_properties, label).AddChild(picker);
        PopupMenu menu = picker.GetPopup();
        menu.HideOnCheckableItemSelection = false;
        var count = 0;
        var selected = 0;
        // Toggling an index twice cancels it, leaving the sole selection without querying every menu item.
        var checkedIndexXor = 0;

        foreach (string name in names)
        {
            menu.AddCheckItem(name);

            if (actions.IsVisible(name))
            {
                menu.SetItemChecked(count, true);
                checkedIndexXor ^= count;
                selected++;
            }

            count++;
        }

        if (actions.HideAll is not null)
        {
            if (count != 0)
                menu.AddSeparator();

            menu.AddItem("Hide All");
        }

        UpdateCaption();
        menu.IndexPressed += Toggle;

        void Toggle(long index)
        {
            if (index >= count)
            {
                actions.HideAll!();

                return;
            }

            var item = (int)index;
            string name = menu.GetItemText(item);
            bool visible = !menu.IsItemChecked(item);
            menu.SetItemChecked(item, visible);
            checkedIndexXor ^= item;
            selected += visible ? 1 : -1;
            UpdateCaption(visible ? name : null);
            actions.Change(name, visible);
        }

        void UpdateCaption(string? newlyChecked = null)
        {
            picker.Text = selected switch
            {
                0 => "None",
                1 => newlyChecked ?? menu.GetItemText(checkedIndexXor),
                _ when selected == count => "All",
                _ => $"{selected} selected"
            };
        }
    }

    private HBoxContainer BuildInspector()
    {
        var body = new HBoxContainer();
        body.AddChild(_inspectorRail);
        _inspector.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        body.AddChild(_inspector);
        _inspectorKind.AddThemeColorOverride("font_color", EditorTheme.Muted);
        Guid renamingId = Guid.Empty;
        _inspectorName.FocusEntered += () => renamingId = Inspected!.Item.Id;
        _inspectorName.TextSubmitted += _ => _inspectorName.ReleaseFocus();
        _inspectorName.FocusExited += SaveName;
        AddPage(CharacterTab.Properties, "Transform", "ModelEdits");
        AddPage(CharacterTab.Pose, "Pose", "Body");
        AddPage(CharacterTab.Face, "Expression", "Face");
        AddPage(CharacterTab.Body, "Body", "Clothing");
        AddPage(CharacterTab.Animation, "Item animation", "play");

        return body;

        void AddPage(CharacterTab tab, string title, string icon)
        {
            var button = new Button
            {
                AccessibilityName = title,
                TooltipText = title,
                Icon = EditorIcons.Get(icon),
                IconAlignment = HorizontalAlignment.Center,
                CustomMinimumSize = Vector2.One * EditorTheme.CategoryButtonHeight,
                ToggleMode = true,
                MouseDefaultCursorShape = CursorShape.PointingHand
            };

            button.AddThemeConstantOverride("icon_max_width", EditorTheme.ToolbarIconSize);
            _inspectorRail.AddChild(button);
            button.Pressed += ChoosePage;

            void ChoosePage()
            {
                FinishDrag();
                _characterTab = tab;
                _inspector.Scroll.ScrollVertical = 0;
                RefreshInspector();
                PresentGizmo();
            }
        }

        void SaveName()
        {
            if (Inspected is not { } entry || entry.Item.Id != renamingId)
                return;

            string proposed = _inspectorName.Text.Trim();

            if (proposed.Length == 0 || proposed == entry.Item.Name)
            {
                _inspectorName.Text = entry.Item.Name;

                return;
            }

            EditItem(entry.Item with
            {
                Name = proposed
            });

            RefreshTools();
        }
    }

    private CharacterTab ShowInspectorPage(SceneEntry entry)
    {
        var actor = entry.Visual as PoserCharacter;
        _inspectorRail.Visible = actor is not null;

        if (actor is null)
            return CharacterTab.Properties;

        bool canPose = !actor.BodyDriven || !_playing;
        CharacterTab active = !canPose && _characterTab == CharacterTab.Pose ? CharacterTab.Properties : _characterTab;

        for (var index = 0; index < _inspectorRail.GetChildCount(); index++)
        {
            var tab = (CharacterTab)index;
            Button button = _inspectorRail.GetChild<Button>(index);
            button.Disabled = tab == CharacterTab.Pose && !canPose;
            button.SetPressedNoSignal(tab == active);
            button.ThemeTypeVariation = tab == active ? EditorTheme.ActiveNavigationTheme : EditorTheme.InactiveNavigationTheme;
        }

        return active;
    }

    private void RefreshInspector()
    {
        _cancelFaceDrag?.Invoke();
        Array.Clear(_transformFields);
        CloseLightPicker();
        bool wasPosing = _jointControls is not null;
        _jointControls = null;
        RefreshTools();
        _markers.Hide();
        _previewImage = null;

        foreach (Node child in _properties.GetChildren())
        {
            _properties.RemoveChild(child);

            child.QueueFree();
        }

        PresentCameraFocusPoints(ShowFocusTools || wasPosing);

        _inspector.Visible = Inspected is not null;
        UpdatePreview();

        if (Inspected is not { } entry)
        {
            _inspectorRail.Hide();

            return;
        }

        PoserItem item = entry.Item;

        switch (ShowInspectorPage(entry))
        {
            case CharacterTab.Animation:
                MotionInspector(entry);

                return;
            case CharacterTab.Face:
                SectionTitle("Expression");
                FaceInspector(entry);

                return;
            case CharacterTab.Pose:
                PoseInspector((PoserCharacter)entry.Visual!);

                return;
            case CharacterTab.Body:
                SectionTitle("Body");
                CharacterAppearanceFields(entry);

                return;
            case CharacterTab.Properties:
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }

        PoserItem displayed = entry.VisibleTransform();

        var transforms = new FoldableContainer
        {
            Title = "Transform",
            Folded = _transformFolded
        };

        _properties.AddChild(transforms);
        transforms.FoldingChanged += folded => _transformFolded = folded;
        var vectors = new VBoxContainer();
        transforms.AddChild(vectors);
        VectorFields(vectors, TransformField.Position, displayed.Position);
        VectorFields(vectors, TransformField.Rotation, displayed.Rotation);

        if (item.CanScale)
            VectorFields(vectors, TransformField.Scale, displayed.Scale);

        if (entry.Error.Length != 0)
            Wrapped(entry.Error);

        if (item.Kind is not (PoserItemKind.Group or PoserItemKind.Character))
            _properties.AddChild(new HSeparator());

        switch (item.Kind)
        {
            case PoserItemKind.Object:
                ObjectInspector(entry);

                break;
            case PoserItemKind.Light:
                LightInspector(item);

                break;
            case PoserItemKind.Camera:
                CameraInspector(item);

                break;
            case PoserItemKind.Character:
                CharacterLights(item.Lighting);

                break;
            case PoserItemKind.Group:
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    private void SectionTitle(string title)
    {
        var heading = new Label
        {
            Text = title
        };

        heading.AddThemeColorOverride("font_color", EditorTheme.Accent);
        _properties.AddChild(heading);
    }

    private void VectorFields(VBoxContainer fields, TransformField field, Vector3 coordinates, SpinBox[]? partFields = null)
    {
        var row = new HBoxContainer();
        fields.AddChild(row);

        row.AddChild(new Label
        {
            Text = field.ToString(),
            CustomMinimumSize = new Vector2(55, 0)
        });

        for (var axis = 0; axis < 3; axis++)
        {
            int component = axis;

            var spin = new SpinBox
            {
                MinValue = -100000,
                MaxValue = 100000,
                AllowGreater = true,
                AllowLesser = true,
                Step = 0.01,
                Value = coordinates[axis],
                Format = $"{"XYZ"[axis]} %s",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0, EditorTheme.EditorControlHeight),
                AccessibilityName = $"{field} {"XYZ"[axis]}",
                TooltipText = $"{field} {"XYZ"[axis]}"
            };

            spin.GetLineEdit().AddThemeConstantOverride("minimum_character_width", 2);
            row.AddChild(spin);
            (partFields ?? _transformFields)[(int)field * 3 + axis] = spin;
            spin.ValueChanged += Change;

            void Change(double amount)
            {
                SceneEntry entry = Inspected!;
                PoserItem item = entry.VisibleTransform();
                PoserPart current = partFields is null ? new PoserPart(item.Position, item.Rotation, item.Scale, item.Hidden) : CurrentPart(entry);

                Vector3 vector = field switch
                {
                    TransformField.Position => current.Position,
                    TransformField.Rotation => current.Rotation,
                    TransformField.Scale => current.Scale,
                    _ => throw new ArgumentOutOfRangeException(nameof(field))
                };

                if (!float.IsFinite((float)amount) || (field == TransformField.Scale && Mathf.IsZeroApprox((float)amount)))
                {
                    spin.SetValueNoSignal(vector[component]);

                    return;
                }

                vector[component] = (float)amount;

                PoserPart changed = field switch
                {
                    TransformField.Position => current with
                    {
                        Position = vector
                    },
                    TransformField.Rotation => current with
                    {
                        Rotation = vector
                    },
                    TransformField.Scale => current with
                    {
                        Scale = vector
                    },
                    _ => throw new ArgumentOutOfRangeException(nameof(field))
                };

                if (partFields is null)
                    EditItem(item with
                    {
                        Position = changed.Position,
                        Rotation = changed.Rotation,
                        Scale = changed.Scale
                    });
                else
                    EditPart(entry, changed);
            }
        }
    }

    private void Wrapped(string caption)
    {
        _properties.AddChild(new Label
        {
            Text = caption,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        });
    }

    private SpinBox Number(string caption, double current, NumberRange range, Action<double> change)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);

        row.AddChild(new Label
        {
            Text = caption,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        });

        var spin = new SpinBox
        {
            AccessibilityName = caption,
            MinValue = range.Minimum,
            MaxValue = range.Maximum,
            Step = range.Step,
            Value = current,
            CustomMinimumSize = new Vector2(0, EditorTheme.EditorControlHeight)
        };

        row.AddChild(spin);
        spin.ValueChanged += amount => change(amount);

        return spin;
    }

    private void ActionButton(string caption, Action action)
    {
        var button = new Button
        {
            Text = caption,
            CustomMinimumSize = new Vector2(0, EditorTheme.EditorControlHeight)
        };

        _properties.AddChild(button);
        button.Pressed += action.Invoke;
    }

    private SpinBox SliderField(string caption, double current, NumberRange range, Action<double> change)
    {
        _properties.AddChild(new Label
        {
            Text = caption
        });

        var row = new HBoxContainer();
        _properties.AddChild(row);

        var slider = new HSlider
        {
            AccessibilityName = caption,
            MinValue = range.Minimum,
            MaxValue = range.Maximum,
            Step = range.Step,
            Value = current,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.Fill,
            Scrollable = false
        };

        var field = new SpinBox
        {
            AccessibilityName = caption + " value",
            MinValue = range.Minimum,
            MaxValue = range.Maximum,
            AllowGreater = range.UnboundedEntry,
            AllowLesser = range.UnboundedEntry,
            Step = range.Step,
            Value = current
        };

        row.AddChild(slider);
        row.AddChild(field);
        slider.ValueChanged += FromSlider;
        slider.DragEnded += EndSlide;
        field.ValueChanged += FromField;

        return field;

        void FromSlider(double amount)
        {
            current = amount;
            field.SetValueNoSignal(amount);
            change(amount);
        }

        void EndSlide(bool changed)
        {
            if (range.UnboundedEntry && (current < range.Minimum || current > range.Maximum))
                FromSlider(slider.Value);
        }

        void FromField(double amount)
        {
            if (!float.IsFinite((float)amount))
            {
                field.SetValueNoSignal(current);

                return;
            }

            current = amount;
            slider.SetValueNoSignal(amount);
            change(amount);
        }
    }

    private static OptionButton TargetPicker(Container panel, string title)
    {
        var picker = new OptionButton
        {
            AccessibilityName = title,
            FitToLongestItem = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        panel.AddChild(picker);

        return picker;
    }

    private void FrameSection(string title, bool folded, Action<bool> remember, Action<VBoxContainer> build)
    {
        var fold = new FoldableContainer
        {
            Title = title,
            Folded = folded
        };

        _properties.AddChild(fold);
        fold.FoldingChanged += Toggle;

        if (!folded)
            Toggle(false);

        void Toggle(bool closed)
        {
            remember(closed);

            if (closed || fold.GetChildCount() != 0)
                return;

            var panel = new VBoxContainer();
            fold.AddChild(panel);
            build(panel);
        }
    }

    private static LineEdit FrameSearch(VBoxContainer panel, string title)
    {
        var search = new LineEdit
        {
            AccessibilityName = title,
            PlaceholderText = title,
            ClearButtonEnabled = true
        };

        panel.AddChild(search);

        return search;
    }

    private static ItemList FrameList(VBoxContainer panel, string title)
    {
        var list = new ItemList
        {
            AccessibilityName = title,
            CustomMinimumSize = new Vector2(0, 140),
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        panel.AddChild(list);

        return list;
    }

    private void DisplayTransform()
    {
        if (Inspected?.Player is null || _transformFields[0] is null)
            return;

        PoserItem.LocalComponents components = PoserItem.Decompose(Inspected.Pivot.Transform);
        DisplayVector(TransformField.Position, components.Position);
        DisplayVector(TransformField.Rotation, components.Rotation);
        DisplayVector(TransformField.Scale, components.Scale);
    }

    private void DisplayVector(TransformField field, Vector3 vector)
    {
        for (var axis = 0; axis < 3; axis++)
        {
            SpinBox? spin = _transformFields[(int)field * 3 + axis];

            if (spin is not null && Math.Abs(spin.Value - vector[axis]) >= .005 && !spin.GetLineEdit().HasFocus())
                spin.SetValueNoSignal(vector[axis]);
        }
    }

    private void ToggleField(string title, bool enabled, Action<bool> changed)
    {
        var toggle = new CheckBox
        {
            Text = title,
            ButtonPressed = enabled
        };

        _properties.AddChild(toggle);
        toggle.Toggled += changed.Invoke;
    }

    private readonly record struct VisibilityActions(Func<string, bool> IsVisible, Action<string, bool> Change, Action? HideAll = null);

    private readonly record struct NumberRange(double Minimum, double Maximum, double Step, bool UnboundedEntry = false);

    private enum TransformField
    {
        Position,
        Rotation,
        Scale
    }

    private enum CharacterTab
    {
        Properties,
        Pose,
        Face,
        Body,
        Animation
    }
}