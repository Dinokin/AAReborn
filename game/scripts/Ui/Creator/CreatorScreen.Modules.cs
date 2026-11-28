using AAReborn.AssetLoading;
using AAReborn.Characters.Creator;
using AAReborn.Formats.AA2U;
using AAReborn.Storage.Modules;
using Godot;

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
        IReadOnlyList<AauModule> attachments;
        try
        {
            attachments = Document.Programs.Modules;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            Hint("This card's AA2U module data cannot be edited.");
            return;
        }

        var details = CreateModuleDetails();
        Text(_properties, "Attached modules");
        var attached = ModuleList("Attached modules", AttachedModuleListHeight);
        attached.AccessibilityDescription = "Double-click or press Delete to remove a module.";
        RefreshAttached(attachments);
        attached.ItemSelected += SelectAttached;
        attached.ItemClicked += ClickAttached;
        attached.ItemActivated += ActivateAttached;
        attached.GuiInput += HandleAttachedInput;

        Text(_properties, "Available modules");
        IReadOnlyList<AauModule> library;
        try
        {
            library = AauModuleFiles.ReadInstalled(Assets.DataDirectory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Hint("Could not read installed AA2U modules.");
            _properties.AddChild(details);
            return;
        }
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
        available.AccessibilityDescription = "Double-click or press Enter to attach a module.";
        _properties.AddChild(details);
        var matches = new List<AauModule>();
        RefreshAvailable("");
        filter.TextChanged += RefreshAvailable;
        available.ItemSelected += SelectAvailable;
        attached.ItemSelected += DeselectAvailable;
        available.ItemActivated += AttachModule;

        void RefreshAvailable(string query)
        {
            if (available.GetSelectedItems().Length > 0)
                ShowModuleDetails(details, null);

            available.Clear();
            matches.Clear();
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
            CloseModuleVariables();
            attached.DeselectAll();
            ShowModuleDetails(details, matches[(int)index]);
        }

        void SelectAttached(long index)
        {
            ShowModuleDetails(details, Document.Programs.Modules[(int)index]);
            OpenAttachedVariables((int)index);
        }

        void ClickAttached(long index, Vector2 position, long button)
        {
            if (button == (long)MouseButton.Left && attached.IsSelected((int)index))
                OpenAttachedVariables((int)index);
        }

        void ActivateAttached(long index)
        {
            OpenAttachedVariables((int)index);
            _moduleVariables?.Fields.FindNextValidFocus()?.GrabFocus();
        }

        void OpenAttachedVariables(int index)
        {
            if (_moduleVariables?.Index == index)
                return;

            var programs = Document.Programs;
            var embedded = programs.Modules[index];
            var effective = AauModuleFiles.Find(Assets.DataDirectory, embedded.Name) ?? embedded;
            OpenModuleVariables(attached, index, effective, programs.Globals);
        }

        void DeselectAvailable(long index)
        {
            available.DeselectAll();
        }

        void AttachModule(long index)
        {
            if (!available.IsItemSelectable((int)index))
                return;

            var module = matches[(int)index];
            EditModules(document => document.AddModule(module));
        }

        void HandleAttachedInput(InputEvent input)
        {
            int index = input switch
            {
                InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true, DoubleClick: true } click => attached.GetItemAtPosition(click.Position, exact: true),
                InputEventKey { Keycode: Key.Delete, Pressed: true, Echo: false } => attached.GetSelectedItems().FirstOrDefault(-1),
                _ => -1
            };
            if (index < 0 || !attached.IsItemSelectable(index))
                return;

            attached.AcceptEvent();
            EditModules(document => document.RemoveModule(index));
        }

        void RefreshAttached(IReadOnlyList<AauModule> modules)
        {
            CloseModuleVariables();
            _moduleVariableDrafts.Clear();
            if (attached.GetSelectedItems().Length > 0)
                ShowModuleDetails(details, null);

            attached.Clear();
            foreach (var module in modules)
                AddModuleRow(attached, module);

            if (modules.Count == 0)
                attached.AddItem("No modules attached", selectable: false);
        }

        void EditModules(Action<CreatorDocument> edit)
        {
            try
            {
                _history.Change(edit);
                RefreshHistory();
                RefreshAttached(Document.Programs.Modules);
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

    private static void AddModuleRow(ItemList list, AauModule module)
    {
        int index = list.AddItem(module.Name);
        list.SetItemTooltipEnabled(index, false);
    }
}
