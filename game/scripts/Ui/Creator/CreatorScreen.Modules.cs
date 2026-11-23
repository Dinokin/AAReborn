using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Formats.AA2U;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int AttachedModuleListHeight = 110;
    private const int AvailableModuleListHeight = 180;
    private const int ModuleDetailsHeight = 132;
    private const int ModuleDetailsLineSpacing = 3;
    private static readonly Color ModuleDetailsBackground = new("1e2128");

    private void BuildModules()
    {
        var programs = Document.AauPrograms();
        if (programs.Error is { } readError)
        {
            Hint(readError);

            return;
        }

        var details = CreateModuleDetails();
        Text(_properties, "Attached modules");
        var attached = ModuleList("Attached modules", AttachedModuleListHeight);
        var remove = ModuleButton("Remove module");
        RefreshAttached();
        attached.ItemSelected += SelectAttached;
        remove.Pressed += RemoveSelected;

        Text(_properties, "Available modules");
        var library = AauModuleLibrary.List(Assets.DataDirectory);
        if (library.Count == 0)
        {
            Hint("Place AA2U module files in override/module.");
            _properties.AddChild(details);

            return;
        }

        var filter = new LineEdit
        {
            Name = "ModuleFilter",
            AccessibilityName = "Filter modules",
            PlaceholderText = "Filter modules",
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        _properties.AddChild(filter);

        var available = ModuleList("Available modules", AvailableModuleListHeight);
        var add = ModuleButton("Attach module");
        _properties.AddChild(details);
        var matches = new List<AauModule>();
        RefreshAvailable("");
        filter.TextChanged += RefreshAvailable;
        available.ItemSelected += SelectAvailable;
        attached.ItemSelected += DeselectAvailable;
        add.Pressed += AttachSelected;

        void RefreshAvailable(string query)
        {
            if (available.GetSelectedItems().Length > 0)
                ShowModuleDetails(details, null);

            available.Clear();
            matches.Clear();
            add.Disabled = true;
            foreach (var module in library)
            {
                if (!module.Name.Contains(query, StringComparison.OrdinalIgnoreCase) && !module.Description.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                matches.Add(module);
                AddModuleRow(available, module);
            }

            if (matches.Count == 0)
                available.AddItem("No matching modules", selectable: false);
        }

        void SelectAvailable(long index)
        {
            attached.DeselectAll();
            remove.Disabled = true;
            add.Disabled = false;
            ShowModuleDetails(details, matches[(int)index]);
        }

        void SelectAttached(long index)
        {
            remove.Disabled = false;
            ShowModuleDetails(details, Document.AauPrograms().Modules[(int)index]);
        }

        void DeselectAvailable(long _)
        {
            available.DeselectAll();
            add.Disabled = true;
        }

        void AttachSelected()
        {
            int[] selected = available.GetSelectedItems();
            if (selected.Length == 0)
                return;

            var module = matches[selected[0]];
            EditModules(document => document.AddAauModule(module));
        }

        void RemoveSelected()
        {
            int[] selected = attached.GetSelectedItems();
            if (selected.Length == 0)
                return;

            int index = selected[0];
            EditModules(document => document.RemoveAauModule(index));
        }

        void RefreshAttached()
        {
            if (attached.GetSelectedItems().Length > 0)
                ShowModuleDetails(details, null);

            attached.Clear();
            var modules = Document.AauPrograms().Modules;
            foreach (var module in modules)
                AddModuleRow(attached, module);

            if (modules.Count == 0)
                attached.AddItem("No modules attached", selectable: false);

            remove.Disabled = true;
        }

        void EditModules(Action<CreatorDocument> edit)
        {
            try
            {
                _history.Change(edit);
                RefreshHistory();
                RefreshAttached();
            }
            catch (InvalidDataException error)
            {
                ShowError(error.Message);
            }
        }
    }

    private ItemList ModuleList(string name, int height)
    {
        var list = new ItemList
        {
            AccessibilityName = name,
            CustomMinimumSize = new(0, height),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _properties.AddChild(list);

        return list;
    }

    private static RichTextLabel CreateModuleDetails()
    {
        var details = new RichTextLabel
        {
            Name = "ModuleDetails",
            AccessibilityName = "Module details",
            CustomMinimumSize = new(0, ModuleDetailsHeight),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SelectionEnabled = true,
            FocusMode = FocusModeEnum.All
        };
        var panel = Box(ModuleDetailsBackground);
        panel.SetContentMarginAll(PanelHorizontalMargin);
        details.AddThemeStyleboxOverride("normal", panel);
        details.AddThemeColorOverride("default_color", Muted);
        details.AddThemeConstantOverride("line_separation", ModuleDetailsLineSpacing);
        ShowModuleDetails(details, null);

        return details;
    }

    private static void ShowModuleDetails(RichTextLabel details, AauModule? module)
    {
        details.Clear();
        if (module is null)
        {
            details.AddText("Select a module to read its description.");
        }
        else
        {
            details.PushColor(Ink);
            details.PushBold();
            details.AddText(module.Name);
            details.Pop();
            details.Pop();
            details.Newline();
            details.AddText(string.IsNullOrWhiteSpace(module.Description) ? "No description provided." : module.Description.Trim());
        }

        details.ScrollToLine(0);
    }

    private Button ModuleButton(string label)
    {
        var button = new Button
        {
            Text = label,
            CustomMinimumSize = new(0, CreatorControlHeight),
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin
        };
        _properties.AddChild(button);

        return button;
    }

    private static void AddModuleRow(ItemList list, AauModule module)
    {
        int index = list.AddItem(module.Name);
        list.SetItemTooltipEnabled(index, false);
    }
}
