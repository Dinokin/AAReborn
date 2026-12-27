using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Ui.Editors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const float MaximumIntensitySlider = 1000;
    private bool _ambientDirty = true;
    private Button? _colorSwatch;
    private Control? _lightPopover;
    private FocusBehaviorRecursiveEnum _previousColorFocus;
    private bool _swatchHadVisibleFocus;

    private void OpenLightPicker(Button swatch, ColorPicker picker)
    {
        EndInteraction();
        _colorSwatch = swatch;
        _swatchHadVisibleFocus = swatch.HasFocus(true);
        _previousColorFocus = FocusBehaviorRecursive;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;

        var overlay = new Control
        {
            Name = "LightColorPopover",
            MouseFilter = MouseFilterEnum.Stop,
            FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled
        };

        _lightPopover = overlay;
        AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        overlay.GuiInput += Dismiss;
        VBoxContainer content = EditorDialogs.PopulateEditorPopover(overlay, _inspector, new Vector2(EditorColorControls.ColorPopoverWidth, 0), _inspector.GlobalPosition.Y - GlobalPosition.Y);
        content.AddChild(picker);

        void Dismiss(InputEvent input)
        {
            if (input is InputEventMouseButton { Pressed: true } or InputEventScreenTouch { Pressed: true })
            {
                overlay.AcceptEvent();
                CloseLightPicker();
            }
        }
    }

    private void CloseLightPicker()
    {
        if (_lightPopover is not { } overlay)
            return;

        _lightPopover = null;
        FocusBehaviorRecursive = _previousColorFocus;
        overlay.Hide();
        overlay.QueueFree();
        _colorSwatch!.SetPressedNoSignal(false);

        if (_swatchHadVisibleFocus)
            _colorSwatch.GrabFocus();

        _colorSwatch = null;
    }

    private void AddLight(Guid parent)
    {
        var item = new PoserItem
        {
            ParentId = parent,
            Kind = PoserItemKind.Light,
            Name = "Light",
            Position = new Vector3(0, 12, 4),
            Rotation = new Vector3(-45, 25, 0)
        };

        AddItem(item);
    }

    private void UpdateAmbientLight()
    {
        _ambientDirty = false;
        PoserLighting.ApplyAmbient(_scene.Items, _stage.World3D.Environment);

        if (!_playing)
            _previewPending = true;
    }

    private void LightInspector(PoserItem item)
    {
        var kind = new OptionButton
        {
            AccessibilityName = "Light type",
            CustomMinimumSize = new Vector2(0, EditorTheme.EditorControlHeight)
        };

        foreach (PoserLightKind type in Enum.GetValues<PoserLightKind>())
            kind.AddItem(type.ToString(), (int)type);

        kind.Select(kind.GetItemIndex((int)item.LightKind));
        _properties.AddChild(kind);
        kind.ItemSelected += ChangeKind;
        EditorColorControls.ColorControlRow lightColor = EditorColorControls.BuildColorField(_properties, "Light color", new EditorColorControls.ColorFieldBinding("Light color", item.LightColor, ChangeColor), OpenLightPicker);
        SpinBox intensity = SliderField("Intensity", item.Intensity, new NumberRange(0, MaximumIntensitySlider, .01, true), ChangeIntensity);
        AlignLightInputs(lightColor.Hex, intensity);

        if (item.LightKind != PoserLightKind.Environment)
        {
            var shadows = new CheckButton
            {
                Text = "Cast shadows",
                ButtonPressed = item.CastShadows,
                TooltipText = "Light shadows also require shadows to be enabled in graphics settings."
            };

            var row = new HBoxContainer();
            _properties.AddChild(row);
            shadows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(shadows);
            shadows.Toggled += ChangeShadows;
        }

        if (item.LightKind is PoserLightKind.Spot or PoserLightKind.Point)
            Number("Range", item.LightRange, new NumberRange(.01, PoserItem.CameraFarDistance, .01), ChangeRange);

        if (item.LightKind == PoserLightKind.Spot)
            SliderField("Field of view", item.Fov, new NumberRange(PoserItem.MinimumFov, PoserItem.MaximumFov, .1), ChangeCone);

        void ChangeKind(long index)
        {
            EditItem(CurrentItem with
            {
                LightKind = (PoserLightKind)kind.GetItemId((int)index)
            });

            RefreshInspector();
        }

        void ChangeCone(double fov)
        {
            EditItem(CurrentItem with
            {
                Fov = (float)fov
            });
        }

        void ChangeShadows(bool enabled)
        {
            EditItem(CurrentItem with
            {
                CastShadows = enabled
            });
        }

        void ChangeRange(double distance)
        {
            EditItem(CurrentItem with
            {
                LightRange = (float)distance
            });
        }

        void ChangeColor(Color tint)
        {
            EditItem(CurrentItem with
            {
                LightColor = tint
            });
        }

        void ChangeIntensity(double amount)
        {
            EditItem(CurrentItem with
            {
                Intensity = (float)amount
            });
        }
    }

    private void CharacterLights(ActorLighting? lighting)
    {
        SectionTitle("Lighting");
        ToggleField("Override stage lighting", lighting is not null, Toggle);

        if (lighting is null)
            return;

        Field("Ambient", lighting.Ambient, 4, Ambient);
        Field("Shadow", lighting.Shadow, 1, Shadow);
        Field("Rim", lighting.Rim, 4, Rim);
        Command(_properties, "Reset lighting", () => Toggle(false));

        void Toggle(bool enabled)
        {
            EditItem(CurrentItem with
            {
                Lighting = enabled ? new ActorLighting(new ActorLight(Colors.White, 1), new ActorLight(Colors.Black, 0), new ActorLight(Colors.White, 0)) : null
            });

            RefreshInspector();
        }

        void Ambient(ActorLight light)
        {
            EditItem(CurrentItem with
            {
                Lighting = CurrentItem.Lighting! with
                {
                    Ambient = light
                }
            });
        }

        void Shadow(ActorLight light)
        {
            EditItem(CurrentItem with
            {
                Lighting = CurrentItem.Lighting! with
                {
                    Shadow = light
                }
            });
        }

        void Rim(ActorLight light)
        {
            EditItem(CurrentItem with
            {
                Lighting = CurrentItem.Lighting! with
                {
                    Rim = light
                }
            });
        }

        void Field(string name, ActorLight light, int maximum, Action<ActorLight> update)
        {
            string colorLabel = name + " color";
            EditorColorControls.ColorControlRow color = EditorColorControls.BuildColorField(_properties, colorLabel, new EditorColorControls.ColorFieldBinding(colorLabel, light.Tint, Tint), OpenLightPicker);
            SpinBox strength = SliderField(name + " strength", light.Strength, new NumberRange(0, maximum, .01), Strength);
            AlignLightInputs(color.Hex, strength);

            void Tint(Color tint)
            {
                light = light with
                {
                    Tint = tint
                };

                update(light);
            }

            void Strength(double amount)
            {
                light = light with
                {
                    Strength = (float)amount
                };

                update(light);
            }
        }
    }

    private static void AlignLightInputs(LineEdit hex, SpinBox strength)
    {
        float width = Math.Max(hex.GetCombinedMinimumSize().X, strength.GetCombinedMinimumSize().X);
        hex.CustomMinimumSize = new Vector2(width, hex.CustomMinimumSize.Y);
        strength.CustomMinimumSize = new Vector2(width, strength.CustomMinimumSize.Y);
    }
}