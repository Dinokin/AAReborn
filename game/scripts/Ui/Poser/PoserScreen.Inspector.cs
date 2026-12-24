using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly Label _inspectorTitle = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        Visible = false
    };

    private CharacterTab _characterTab;
    private InspectorPanel _inspectorPanel;
    private ModelRuleTool _tool;

    private void BuildTransformToolbar()
    {
        foreach (ModelRuleTool tool in Enum.GetValues<ModelRuleTool>())
        {
            AddTool(_inspector.Toolbar, tool);
            AddTool(_inspector.Tabs, tool);
        }

        void AddTool(HBoxContainer row, ModelRuleTool tool)
        {
            var button = new Button
            {
                Text = tool.ToString(),
                ToggleMode = true,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                MouseDefaultCursorShape = CursorShape.PointingHand
            };

            row.AddChild(button);
            button.Pressed += ChooseTool;

            void ChooseTool()
            {
                _tool = tool;
                UpdateTransformToolbar();
                PresentGizmo();
            }
        }

        AddCharacterTab(CharacterTab.Properties, "ModelEdits");
        AddCharacterTab(CharacterTab.Pose, "Body");
        AddCharacterTab(CharacterTab.Face, "Face");
        AddCharacterTab(CharacterTab.MMD, "motion");

        void AddCharacterTab(CharacterTab tab, string icon)
        {
            Button button = CreatorScreen.ToolbarAction(_inspector.Toolbar, tab.ToString(), icon, ChooseTab);
            button.Flat = false;
            button.CustomMinimumSize = new Vector2(0, CreatorScreen.CategoryButtonHeight);
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;

            void ChooseTab()
            {
                FinishDrag();
                _characterTab = tab;
                RefreshInspector();
                PresentGizmo();
            }
        }
    }

    private void UpdateTransformToolbar()
    {
        bool canScale = CurrentItem.CanScale;

        if (_tool == ModelRuleTool.Scale && !canScale)
            _tool = ModelRuleTool.Move;

        bool character = CurrentItem.Kind == PoserItemKind.Character;
        var actor = _selected?.Visual as PoserCharacter;
        bool canPose = actor is { MotionRig: null };
        CharacterTab activeTab = actor is null || (!canPose && _characterTab == CharacterTab.Pose) ? CharacterTab.Properties : _characterTab;
        _inspector.Tabs.Visible = character && activeTab == CharacterTab.Properties;

        if (_inspector.Tabs.Visible)
            foreach (Button button in _inspector.Tabs.GetChildren())
            {
                bool active = button.GetIndex() == (int)_tool;
                button.SetPressedNoSignal(active);
                button.ThemeTypeVariation = active ? CreatorScreen.ActiveNavigationTheme : CreatorScreen.InactiveNavigationTheme;
            }

        for (var index = 0; index < _inspector.Toolbar.GetChildCount(); index++)
        {
            Button button = _inspector.Toolbar.GetChild<Button>(index);
            bool characterTab = index > (int)ModelRuleTool.Scale;
            button.Visible = characterTab ? character : !character && (index != (int)ModelRuleTool.Scale || canScale);
            var tab = (CharacterTab)(index - (int)ModelRuleTool.Scale - 1);
            button.Disabled = characterTab && (tab == CharacterTab.Pose ? !canPose : tab != CharacterTab.Properties && actor is null);
            bool active = characterTab ? tab == activeTab : (int)_tool == index;
            button.SetPressedNoSignal(active);
            button.ThemeTypeVariation = active ? CreatorScreen.ActiveNavigationTheme : CreatorScreen.InactiveNavigationTheme;
        }
    }

    private void RefreshInspector()
    {
        if (_facialTrackActions.IsVisibleInTree())
            CloseHierarchyMenu();

        if (_selectedKey.HasValue && (_inspectorPanel != InspectorPanel.MmdPlayer || _sequencePage != SequencePage.Keys || Sequence.Keys.IsEmpty))
        {
            _selectedKey = null;
            _keyHighlight.QueueRedraw();
        }

        _timeInput = null;
        CloseLightPicker();
        _jointControls = null;
        _markers.Hide();
        _previewImage = null;

        foreach (Node child in _properties.GetChildren())
        {
            _properties.RemoveChild(child);

            if (child == _keyList)
            {
                if (_inspectorPanel == InspectorPanel.MmdPlayer && _sequencePage == SequencePage.Keys && !Sequence.Keys.IsEmpty)
                    continue;

                _keyList = null;
                _keyLabels.Clear();
            }

            child.QueueFree();
        }

        RefreshPausedFacePreview();
        PresentCameraFocusPoints();

        if (_inspectorPanel == InspectorPanel.MmdPlayer)
            PresentGizmo();

        bool panel = _inspectorPanel != InspectorPanel.Selection;
        _inspector.Visible = panel || _selected is not null;
        _inspectorTitle.Visible = panel;
        _inspector.Toolbar.Visible = !panel;
        UpdatePreview();

        if (panel)
        {
            _inspector.Tabs.Hide();

            if (_inspectorPanel == InspectorPanel.Environment)
            {
                _inspectorTitle.Text = "Environment";
                EnvironmentInspector();
            }
            else
            {
                _inspectorTitle.Text = "Sequence";
                SequenceInspector();
            }

            _inspector.Fit();

            return;
        }

        if (_selected is not { } entry)
            return;

        PoserItem item = entry.Item;
        UpdateTransformToolbar();
        ItemSequenceControls(entry);

        if (entry.Visual is PoserCharacter && _characterTab == CharacterTab.MMD)
        {
            MotionInspector(item);
            _inspector.Fit();

            return;
        }

        if (entry.Visual is PoserCharacter actor && (_characterTab == CharacterTab.Face || (_characterTab == CharacterTab.Pose && actor.MotionRig is null)))
        {
            CharacterInspector(actor);
            _inspector.Fit();

            return;
        }

        var name = new LineEdit
        {
            Text = item.Name,
            AccessibilityName = "Item name",
            CustomMinimumSize = new Vector2(0, CreatorScreen.CreatorControlHeight)
        };

        _properties.AddChild(name);
        name.TextSubmitted += SubmitName;
        name.FocusExited += SaveName;
        KeyActions(SequenceChannel.Transform);
        VectorFields(_properties, TransformField.Position, item.Position);
        VectorFields(_properties, TransformField.Rotation, item.Rotation);

        if (item.CanScale)
            VectorFields(_properties, TransformField.Scale, item.Scale);

        if (entry.Error.Length != 0)
            Wrapped(entry.Error);

        if (item.Kind != PoserItemKind.Group)
            _properties.AddChild(new HSeparator());

        void SetAnimatedCollision(bool enabled)
        {
            EditItem(entry.Item with
            {
                AnimatedCollision = enabled
            });
        }

        switch (item.Kind)
        {
            case PoserItemKind.Object:
                var collision = new CheckButton
                {
                    Text = "Animated collision",
                    ButtonPressed = item.AnimatedCollision,
                    TooltipText = "Follow moving meshes and bones during playback. Detailed meshes can slow down physics."
                };

                collision.Toggled += SetAnimatedCollision;
                _properties.AddChild(collision);

                if (entry.Visual is not null && PoserObjectLoader.MaterialNotice(entry.Visual) is { Length: > 0 } notice)
                    Wrapped(notice);

                if (item.HostSource.Length != 0 || PoserObjectLoader.IsReplacement(entry.Visual, item.Source))
                    ActionButton("Choose material source XX…", ChooseHost);

                break;
            case PoserItemKind.Character:
                KeyActions(SequenceChannel.Clothing);
                CharacterAppearanceFields(entry);
                ActionButton("Relink…", RelinkCharacter);

                break;
            case PoserItemKind.Light:
                KeyActions(SequenceChannel.Light);
                LightInspector(item);

                break;
            case PoserItemKind.Camera:
                KeyActions(SequenceChannel.Lens, SequenceChannel.Cut);
                CameraInspector(item);

                break;
            case PoserItemKind.Group:
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }

        _inspector.Fit();

        void SubmitName(string submitted)
        {
            name.ReleaseFocus();
        }

        void SaveName()
        {
            if (_selected != entry || !name.IsInsideTree())
                return;

            string proposed = name.Text.Trim();

            if (proposed.Length == 0)
                name.Text = entry.Item.Name;
            else
                EditItem(entry.Item with
                {
                    Name = proposed
                });
        }
    }

    private void VectorFields(VBoxContainer fields, TransformField field, Vector3 coordinates)
    {
        var title = new HBoxContainer();
        fields.AddChild(title);

        title.AddChild(new Label
        {
            Text = field.ToString(),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        });

        PropertyKey(title, field switch
        {
            TransformField.Position => SequenceChannel.Position,
            TransformField.Rotation => SequenceChannel.Rotation,
            TransformField.Scale => SequenceChannel.Scale,
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        });

        var row = new HBoxContainer();
        fields.AddChild(row);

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
                CustomMinimumSize = new Vector2(0, CreatorScreen.CreatorControlHeight),
                AccessibilityName = $"{field} {"XYZ"[axis]}",
                TooltipText = $"{field} {"XYZ"[axis]}"
            };

            row.AddChild(spin);
            spin.ValueChanged += Change;

            void Change(double amount)
            {
                PoserItem current = CurrentItem;

                Vector3 vector = field switch
                {
                    TransformField.Position => current.Position,
                    TransformField.Rotation => current.Rotation,
                    TransformField.Scale => current.Scale,
                    _ => throw new ArgumentOutOfRangeException(nameof(field))
                };

                if (field == TransformField.Scale && Mathf.IsZeroApprox((float)amount))
                {
                    spin.SetValueNoSignal(vector[component]);

                    return;
                }

                vector[component] = (float)amount;

                EditItem(field switch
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
                });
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
            CustomMinimumSize = new Vector2(0, CreatorScreen.CreatorControlHeight)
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
            CustomMinimumSize = new Vector2(0, CreatorScreen.CreatorControlHeight)
        };

        _properties.AddChild(button);
        button.Pressed += action.Invoke;
    }

    private HBoxContainer SliderField(string caption, double current, NumberRange range, Action<double> change)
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

        return row;

        void FromSlider(double amount)
        {
            current = amount;
            field.SetValueNoSignal(amount);
            change(amount);
        }

        void EndSlide(bool changed)
        {
            if (field.Value < range.Minimum || field.Value > range.Maximum)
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
        MMD
    }

    private enum InspectorPanel
    {
        Selection,
        Environment,
        MmdPlayer
    }
}