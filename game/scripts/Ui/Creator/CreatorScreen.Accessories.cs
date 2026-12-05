using System.Globalization;
using System.Collections.Immutable;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.HighDetail;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private sealed class AccessoryGroup
    {
        internal bool Equipped { get; set; }
        internal bool Folded { get; set; }
        internal Button Selector { get; set; } = null!;
    }

    private readonly List<AccessoryGroup> _accessoryGroups = [];
    private AccessoryGroup? _activeAccessoryGroup;
    private ModelRuleTool? _accessoryTool;
    private int _accessoryStyle = -1;

    private void ResetAccessoryGroups()
    {
        _accessoryGroups.Clear();
        _activeAccessoryGroup = null;
        _accessoryTool = null;
    }

    private void RestoreAccessoryGroups(ImmutableArray<CharacterAccessory> previous)
    {
        var current = Document.Accessories;
        if (_accessoryGroups.Count == 0 || previous.Length == current.Length || _accessoryStyle != Document.StyleIndex)
            return;

        if (Math.Abs(current.Length - previous.Length) != 1)
        {
            ResetAccessoryGroups();
            return;
        }

        int modelIndex = 0;
        int row = 0;
        for (; row < _accessoryGroups.Count; row++)
        {
            if (!_accessoryGroups[row].Equipped)
                continue;
            if (modelIndex == current.Length || modelIndex == previous.Length || !ReferenceEquals(previous[modelIndex], current[modelIndex]))
                break;
            modelIndex++;
        }
        if (current.Length > previous.Length)
            _accessoryGroups.Insert(row, new() { Equipped = true });
        else if (row < _accessoryGroups.Count)
            ForgetAccessoryGroup(_accessoryGroups[row]);
    }

    private void ForgetAccessoryGroup(AccessoryGroup state)
    {
        _accessoryGroups.Remove(state);
        if (_activeAccessoryGroup == state)
        {
            _activeAccessoryGroup = null;
            _accessoryTool = null;
        }
    }

    private void BuildAccessories()
    {
        var items = Document.Accessories;
        if (_accessoryStyle != Document.StyleIndex || _accessoryGroups.Count(group => group.Equipped) != items.Length)
        {
            ResetAccessoryGroups();
            _accessoryStyle = Document.StyleIndex;
            foreach (var item in items)
                _accessoryGroups.Add(new() { Equipped = true });
        }

        var add = new Button { Name = "AddAccessory", Text = "Add accessory", CustomMinimumSize = new(0, CreatorControlHeight) };
        _properties.AddChild(add);
        var groups = new VBoxContainer();
        groups.AddThemeConstantOverride("separation", PropertiesSeparation);
        _properties.AddChild(groups);
        var modes = new ButtonGroup { AllowUnpress = true };
        int index = 0;
        foreach (var state in _accessoryGroups)
        {
            BuildGroup(state, index);
            if (state.Equipped)
                index++;
        }
        add.Pressed += AddGroup;

        void AddGroup()
        {
            var state = new AccessoryGroup();
            _accessoryGroups.Add(state);
            var selector = BuildGroup(state, Document.Accessories.Length);
            _propertyScroll.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, selector);
        }

        Button BuildGroup(AccessoryGroup state, int modelIndex)
        {
            string? source = state.Equipped ? Document.Accessories[modelIndex].Source : null;
            string title = $"Accessory {groups.GetChildCount() + 1}";
            var group = new FoldableContainer { Title = title, Folded = state.Folded };
            groups.AddChild(group);
            var fields = new VBoxContainer();
            fields.AddThemeConstantOverride("separation", PropertiesSeparation);
            group.AddChild(fields);
            var selector = new Button
            {
                Name = "AccessorySource",
                Text = source is null ? "Choose model" : AccessoryCatalog.Label(source),
                AccessibilityName = $"{title} model",
                TooltipText = source ?? "Choose an accessory model",
                Alignment = HorizontalAlignment.Left,
                IconAlignment = HorizontalAlignment.Left,
                ExpandIcon = true,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                CustomMinimumSize = new(0, LargeSelectionHeight),
                ToggleMode = true
            };
            fields.AddChild(selector);
            state.Selector = selector;
            if (source is not null)
                RequestAccessoryThumbnail(selector, source);
            selector.Pressed += () => OpenAccessoryBrowser(selector, source, Choose);
            group.FoldingChanged += Fold;

            if (state.Equipped)
                BuildAccessoryFields(fields, modelIndex, state, modes);
            var actions = new HBoxContainer();
            fields.AddChild(actions);
            if (state.Equipped)
            {
                var duplicate = new Button { Text = "Duplicate", AccessibilityName = $"Duplicate {title}", CustomMinimumSize = new(0, CreatorControlHeight), SizeFlagsHorizontal = SizeFlags.ExpandFill };
                actions.AddChild(duplicate);
                duplicate.Pressed += Duplicate;
            }
            var remove = new Button { Text = "Remove", AccessibilityName = $"Remove {title}", CustomMinimumSize = new(0, CreatorControlHeight), SizeFlagsHorizontal = SizeFlags.ExpandFill };
            actions.AddChild(remove);
            remove.Pressed += Remove;

            return selector;

            void Choose(CharacterAccessory chosen)
            {
                if (state.Equipped)
                {
                    var replaced = Document.Accessories[modelIndex] with { Source = chosen.Source, Colors = chosen.Colors };
                    Change(document => document.SetAccessory(modelIndex, replaced), true);
                }
                else
                {
                    state.Equipped = true;
                    Change(document => document.AddAccessory(chosen, modelIndex), true);
                }
            }

            void Fold(bool folded)
            {
                state.Folded = folded;
                if (!folded || _activeAccessoryGroup != state)
                    return;

                ClearModelRuleTools();
                modes.GetPressedButton()?.SetPressedNoSignal(false);
                _activeAccessoryGroup = null;
                _accessoryTool = null;
            }

            void Remove()
            {
                ClearModelRuleTools();
                ForgetAccessoryGroup(state);
                if (state.Equipped)
                    Change(document => document.RemoveAccessory(modelIndex), true);
                else
                    BuildProperties();
            }

            void Duplicate()
            {
                _preview.FinishRuleDrag();
                _history.EndGesture();
                var copy = new AccessoryGroup { Equipped = true };
                _accessoryGroups.Insert(_accessoryGroups.IndexOf(state) + 1, copy);
                if (_activeAccessoryGroup == state)
                    _activeAccessoryGroup = copy;
                var accessory = Document.Accessories[modelIndex] with { };
                Change(document => document.AddAccessory(accessory, modelIndex + 1), true);
                _propertyScroll.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, copy.Selector);
            }
        }
    }

    private Button AccessoryTile(Container parent, string caption, string source, bool selected)
    {
        var tile = new Button
        {
            CustomMinimumSize = new(CatalogTileWidth, LargeTileHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ExpandIcon = true,
            IconAlignment = HorizontalAlignment.Center,
            AccessibilityName = caption,
            TooltipText = source
        };
        tile.AddThemeStyleboxOverride("normal", ThumbnailStyle(selected));
        parent.AddChild(tile);
        var label = Text(tile, caption, CatalogCaptionFontSize);
        label.MouseFilter = MouseFilterEnum.Ignore;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        label.OffsetTop = CatalogCaptionTop * 2;
        label.OffsetLeft = PanelVerticalMargin;
        label.OffsetRight = -PanelVerticalMargin;
        label.AddThemeConstantOverride("outline_size", LargeCaptionOutlineSize);
        label.AddThemeColorOverride("font_outline_color", Surface);

        return tile;
    }

    private void OpenAccessoryBrowser(Button trigger, string? selected, Action<CharacterAccessory> choose)
    {
        var sources = AccessoryCatalog.GetSources(Document);
        var content = OpenCreatorPopover(trigger, SearchablePopoverSize, InspectorPopoverTop);
        var search = new LineEdit { PlaceholderText = "Search accessories", ClearButtonEnabled = true };
        content.AddChild(search);
        var scroll = new ScrollContainer
        {
            Name = "AccessoryBrowser",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            FollowFocus = true
        };
        content.AddChild(scroll);
        var grid = new GridContainer { Columns = LargePreviewColumns, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(grid);
        foreach (string source in sources)
        {
            var tile = AccessoryTile(grid, AccessoryCatalog.Label(source), source, string.Equals(selected, source, StringComparison.OrdinalIgnoreCase));
            tile.AddToGroup("AccessoryBrowserTile");
            RequestAccessoryThumbnail(tile, source);
            tile.Pressed += () => Choose(source);
        }

        var empty = Text(content, sources.Length == 0 ? "Place .xxo, .xx or .glb files in data/override/meshes/accessories." : "No matching accessory models.", ChromeControlFontSize);
        empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        grid.MinimumSizeChanged += UpdateEmptyMessage;
        UpdateEmptyMessage();
        search.TextChanged += Filter;
        search.GrabFocus();

        void Filter(string query)
        {
            for (int index = 0; index < sources.Length; index++)
            {
                var tile = grid.GetChild<Button>(index);
                tile.Visible = !tile.HasMeta("accessory_unavailable") && (sources[index].Contains(query, StringComparison.OrdinalIgnoreCase) || tile.AccessibilityName.Contains(query, StringComparison.OrdinalIgnoreCase));
            }
            scroll.ScrollVertical = 0;
        }

        void UpdateEmptyMessage()
        {
            empty.Visible = grid.GetCombinedMinimumSize().Y == 0;
        }

        void Choose(string source)
        {
            CloseCreatorPopover(false);
            if (string.Equals(selected, source, StringComparison.OrdinalIgnoreCase))
                return;
            if (_preview.CreateDefaultAccessory(source) is not { } item)
            {
                ShowError($"Could not load or attach {Path.GetFileName(source)}.");
                return;
            }

            choose(item);
        }
    }

    private void BuildAccessoryFields(VBoxContainer fields, int index, AccessoryGroup state, ButtonGroup modes)
    {
        var current = Document.Accessories[index];
        CharacterAccessory dragStart = current;
        CharacterAccessory dragged = current;
        var inputs = new LineEdit[3, ModelRuleAxes.Length];
        var row = new HBoxContainer();
        fields.AddChild(row);
        Text(row, "Attach to", ChromeControlFontSize).SizeFlagsVertical = SizeFlags.ShrinkCenter;
        var target = new Button
        {
            Text = CreatorPoserNames.Find(current.Bone) ?? current.Bone,
            TooltipText = current.Bone,
            AccessibilityName = "Attachment bone",
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ToggleMode = true
        };
        row.AddChild(target);
        target.Pressed += () => OpenAccessoryBones(index, target);

        if (_preview.AccessoryDyeSlots(current.Source) is { } dyeSlots)
        {
            foreach (var (slotNumber, original) in dyeSlots)
            {
                var slot = (AccessoryDyeSlot)slotNumber;
                string label = slot.ToString().Capitalize() + " color";
                uint originalColor = 0xff000000u | (original.ToRgba32() >> 8);
                var control = ColorControl(label, current.Colors.GetValueOrDefault(slot, originalColor), SetColor, fields);
                control.Row.GetChild<Label>(0).Text = label;

                void SetColor(uint color)
                {
                    var accessory = Document.Accessories[index];
                    var colors = color == originalColor ? accessory.Colors.Remove(slot) : accessory.Colors.SetItem(slot, color);
                    if (accessory.Colors == colors)
                        return;

                    Change(document => document.SetAccessory(index, accessory with { Colors = colors }));
                }
            }
        }

        var tools = new HBoxContainer();
        fields.AddChild(tools);
        foreach (var mode in Enum.GetValues<ModelRuleTool>())
        {
            var button = new Button
            {
                Text = mode.ToString(),
                ButtonGroup = modes,
                ToggleMode = true,
                ButtonPressed = _activeAccessoryGroup == state && _accessoryTool == mode,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            tools.AddChild(button);
            button.Pressed += SelectTool;

            void SelectTool()
            {
                ClearModelRuleTools();
                _activeAccessoryGroup = button.ButtonPressed ? state : null;
                _accessoryTool = button.ButtonPressed ? mode : null;
                if (_accessoryTool.HasValue)
                    Connect();
            }
        }

        var focus = new Button { Text = "Focus", AccessibilityName = "Focus camera", TooltipText = "Center the camera on this accessory’s pivot", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        tools.AddChild(focus);
        focus.Pressed += FocusCamera;

        var grid = new GridContainer { Columns = ModelRuleAxes.Length + 1 };
        fields.AddChild(grid);
        grid.AddChild(new Control());
        foreach (char axis in ModelRuleAxes)
            Text(grid, axis.ToString(), ChromeLabelFontSize).HorizontalAlignment = HorizontalAlignment.Center;
        AddAxes(RuleVector.Position);
        AddAxes(RuleVector.Rotation);
        AddAxes(RuleVector.Scale);

        var physics = new CheckBox { Text = "Physics", ButtonPressed = current.Physics, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        fields.AddChild(physics);
        physics.Toggled += TogglePhysics;
        if (_activeAccessoryGroup == state && _accessoryTool.HasValue)
            Connect();

        void FocusCamera()
        {
            if (_refreshDelay >= 0)
            {
                _refreshDelay = -1;
                RefreshPreview(false);
            }
            if (!_preview.FocusAccessory(index))
                ShowError("This accessory has no attachment in the preview.");
        }

        void Connect()
        {
            _preview.RuleDragStarted += BeginDrag;
            _preview.RuleDragged += Drag;
            _preview.RuleDragEnded += FinishDrag;
            _bindModelRuleTools = BindGizmo;
            _clearModelRuleTools = Disconnect;
            BindGizmo();
        }

        void BindGizmo()
        {
            _preview.ConfigureAccessoryGizmo(index, _accessoryTool!.Value);
        }

        void Disconnect()
        {
            _preview.RuleDragStarted -= BeginDrag;
            _preview.RuleDragged -= Drag;
            _preview.RuleDragEnded -= FinishDrag;
        }

        void BeginDrag()
        {
            GetViewport().GuiReleaseFocus();
            dragStart = Document.Accessories[index];
            dragged = dragStart;
        }

        void Drag(Vector3 delta)
        {
            var channel = _accessoryTool switch
            {
                ModelRuleTool.Move => RuleVector.Position,
                ModelRuleTool.Rotate => RuleVector.Rotation,
                ModelRuleTool.Scale => RuleVector.Scale,
                _ => throw new InvalidOperationException()
            };
            var vector = AccessoryComponents(dragStart, channel);
            vector += channel == RuleVector.Rotation ? delta * (180f / Mathf.Pi) : delta;
            if (channel == RuleVector.Scale)
                vector = vector.Max(Vector3.One * 0.001f);
            dragged = SetAccessoryComponents(dragStart, channel, vector);
            _preview.PreviewAccessoryTransform(dragged);
            for (int axis = 0; axis < ModelRuleAxes.Length; axis++)
                inputs[(int)channel, axis].Text = vector[axis].ToString("G6", CultureInfo.CurrentCulture);
        }

        void FinishDrag()
        {
            if (dragged != dragStart)
                Change(document => document.SetAccessory(index, dragged));
        }

        void TogglePhysics(bool enabled)
        {
            Change(document => document.SetAccessory(index, document.Accessories[index] with { Physics = enabled }));
        }

        void AddAxes(RuleVector channel)
        {
            Text(grid, channel == RuleVector.Rotation ? "Rotation °" : channel.ToString(), ChromeControlFontSize);
            for (int axis = 0; axis < ModelRuleAxes.Length; axis++)
            {
                int component = axis;
                string initial = AccessoryComponents(current, channel)[axis].ToString("G6", CultureInfo.CurrentCulture);
                inputs[(int)channel, axis] = ModelRuleNumber(grid, $"{channel} {ModelRuleAxes[axis]}", initial, SetComponent);

                bool SetComponent(double amount)
                {
                    float coordinate = (float)amount;
                    if (!float.IsFinite(coordinate) || channel == RuleVector.Scale && coordinate <= 0)
                        return false;

                    var accessory = Document.Accessories[index];
                    var vector = AccessoryComponents(accessory, channel);
                    if (vector[component] == coordinate)
                        return true;

                    vector[component] = coordinate;
                    var updated = SetAccessoryComponents(accessory, channel, vector);
                    _history.BeginGesture();
                    Change(document => document.SetAccessory(index, updated));

                    return true;
                }
            }

        }
    }

    private static Vector3 AccessoryComponents(CharacterAccessory accessory, RuleVector channel)
    {
        return channel switch
        {
            RuleVector.Position => accessory.Position,
            RuleVector.Rotation => accessory.Rotation,
            RuleVector.Scale => accessory.Scale,
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };
    }

    private static CharacterAccessory SetAccessoryComponents(CharacterAccessory accessory, RuleVector channel, Vector3 vector)
    {
        return channel switch
        {
            RuleVector.Position => accessory with { Position = vector },
            RuleVector.Rotation => accessory with { Rotation = vector },
            RuleVector.Scale => accessory with { Scale = vector },
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };
    }

    private void OpenAccessoryBones(int index, Button trigger)
    {
        var content = OpenCreatorPopover(trigger, SearchablePopoverSize, InspectorPopoverTop);
        var search = new LineEdit { PlaceholderText = "Search bones", AccessibilityName = "Search bones" };
        content.AddChild(search);
        var list = new ItemList { AccessibilityName = "Attachment bones", SizeFlagsVertical = SizeFlags.ExpandFill };
        content.AddChild(list);
        var names = _preview.GetAccessoryBones();
        var choices = new TargetChoice[names.Length];
        for (int bone = 0; bone < names.Length; bone++)
            choices[bone] = new(names[bone], CreatorPoserNames.Find(names[bone]));
        Array.Sort(choices, CompareBones);
        Filter("");
        search.TextChanged += Filter;
        list.ItemSelected += SelectBone;
        search.GrabFocus();

        static int CompareBones(TargetChoice left, TargetChoice right)
        {
            bool leftKnown = left.Friendly is not null || left.Native is CharacterPreview.LeftEar or CharacterPreview.RightEar;
            bool rightKnown = right.Friendly is not null || right.Native is CharacterPreview.LeftEar or CharacterPreview.RightEar;

            return leftKnown == rightKnown ? string.CompareOrdinal(left.Caption, right.Caption) : rightKnown.CompareTo(leftKnown);
        }

        void Filter(string text)
        {
            list.Clear();
            foreach (var choice in choices)
            {
                if (!choice.Caption.Contains(text, StringComparison.OrdinalIgnoreCase))
                    continue;
                int row = list.AddItem(choice.Caption);
                list.SetItemMetadata(row, choice.Native);
                list.SetItemTooltip(row, choice.Caption);
            }
        }

        void SelectBone(long row)
        {
            string bone = list.GetItemMetadata((int)row).AsString();
            if (bone == Document.Accessories[index].Bone)
            {
                CloseCreatorPopover();
                return;
            }
            var moved = Document.Accessories[index] with { Bone = bone, Position = Vector3.Zero };
            Change(document => document.SetAccessory(index, moved), true);
        }
    }
}
