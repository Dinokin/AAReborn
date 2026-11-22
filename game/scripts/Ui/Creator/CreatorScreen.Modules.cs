using Godot;

public partial class CreatorScreen
{
    private const int AttachedModuleListHeight = 110;
    private const int AvailableModuleListHeight = 180;

    private void BuildModules()
    {
        var programs = Document.AauPrograms();
        if (programs.Error is { } readError)
        {
            Hint(readError);

            return;
        }

        Text(_properties, "Attached modules");
        var attached = ModuleList("Attached modules", AttachedModuleListHeight);
        var attachedDescription = ModuleDescription();
        var remove = ModuleButton("Remove module");
        RefreshAttached();
        attached.ItemSelected += SelectAttached;
        remove.Pressed += RemoveSelected;

        Text(_properties, "Available modules");
        var library = AauModuleLibrary.List(Assets.DataDirectory);
        if (library.Count == 0)
        {
            Hint("Place AA2U module files in override/module.");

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
        var availableDescription = ModuleDescription();
        var add = ModuleButton("Attach module");
        var matches = new List<AauModule>();
        RefreshAvailable("");
        filter.TextChanged += RefreshAvailable;
        available.ItemSelected += SelectAvailable;
        add.Pressed += AttachSelected;

        void RefreshAvailable(string query)
        {
            available.Clear();
            matches.Clear();
            ShowModuleDescription(availableDescription, "");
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
            add.Disabled = false;
            ShowModuleDescription(availableDescription, matches[(int)index].Description);
        }

        void SelectAttached(long index)
        {
            remove.Disabled = false;
            ShowModuleDescription(attachedDescription, Document.AauPrograms().Modules[(int)index].Description);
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
            attached.Clear();
            ShowModuleDescription(attachedDescription, "");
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
                Change(edit);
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

    private Label ModuleDescription()
    {
        var label = Text(_properties, "");
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.Visible = false;

        return label;
    }

    private static void ShowModuleDescription(Label label, string description)
    {
        label.Text = description;
        label.Visible = description.Length > 0;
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
        list.SetItemTooltip(index, module.Description.Length == 0 ? module.Name : $"{module.Name}\n{module.Description}");
    }
}
