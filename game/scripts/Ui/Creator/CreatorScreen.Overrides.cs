using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Storage.Cards;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int MaximumOverridePathCharacters = 8192;

    private void BuildOverrides()
    {
        switch (Section)
        {
            case CreatorSection.Sliders:
                BuildSliders();
                break;
            case CreatorSection.FileOverrides:
                BuildAssetOverrides();
                break;
            case CreatorSection.Styles:
                BuildStyles();
                break;
            case CreatorSection.Modules:
                BuildModules();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(Section));
        }
    }

    private AauFileOverrideKind _overridePage = AauFileOverrideKind.TextureReplacement;
    private static readonly AauFileOverrideKind[] OverridePages = [
        AauFileOverrideKind.TextureReplacement, AauFileOverrideKind.ArchiveReplacement,
        AauFileOverrideKind.ArchiveRedirect, AauFileOverrideKind.ObjectReplacement
    ];

    private void BuildAssetOverrides()
    {
        var embed = new CheckBox
        {
            Name = "EmbedCharacterAssets",
            Text = "Embed character assets",
            ButtonPressed = Document.EmbedCharacterAssets
        };
        _properties.AddChild(embed);
        embed.Toggled += enabled => Change(document => document.EmbedCharacterAssets = enabled);
        if (Document.StyleCount > 1)
            Hint($"Rules for {Document.StyleName(Document.StyleIndex)}");

        var pages = new GridContainer { Columns = 2 };
        _properties.AddChild(pages);
        foreach (var page in OverridePages)
        {
            var tab = new Button { Text = OverridePageName(page), SizeFlagsHorizontal = SizeFlags.ExpandFill };
            pages.AddChild(tab);
            StyleTab(tab, page == _overridePage);
            tab.Pressed += SelectPage;

            void SelectPage()
            {
                if (_overridePage == page)
                    return;
                _overridePage = page;
                BuildProperties();
            }
        }
        BuildOverrideForm(_overridePage);
    }

    private static string OverridePageName(AauFileOverrideKind kind)
    {
        return kind switch
        {
            AauFileOverrideKind.TextureReplacement => "Mesh Overrides",
            AauFileOverrideKind.ArchiveReplacement => "Archive Overrides",
            AauFileOverrideKind.ArchiveRedirect => "Archive Redirects",
            AauFileOverrideKind.ObjectReplacement => "Object Overrides",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private void BuildOverrideForm(AauFileOverrideKind kind)
    {
        bool redirect = kind == AauFileOverrideKind.ArchiveRedirect;
        bool archive = redirect || kind == AauFileOverrideKind.ArchiveReplacement;
        var sourceArchive = archive ? Field("Source archive") : null;
        var source = Field(kind switch
        {
            AauFileOverrideKind.TextureReplacement => "Texture name",
            AauFileOverrideKind.ObjectReplacement => "Object name",
            AauFileOverrideKind.ArchiveReplacement or AauFileOverrideKind.ArchiveRedirect => "Source file",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        });
        if (kind == AauFileOverrideKind.TextureReplacement)
        {
            var names = new MenuButton { Text = "▾", AccessibilityName = "Loaded textures" };
            source.GetParent().AddChild(names);
            var menu = names.GetPopup();
            menu.AboutToPopup += LoadNames;
            menu.IdPressed += id => source.Text = menu.GetItemText(menu.GetItemIndex((int)id));

            void LoadNames()
            {
                menu.Clear();
                foreach (string texture in _preview.CreatorTextureNames.Order(StringComparer.Ordinal))
                    menu.AddItem(texture);
            }
        }
        var targetArchive = redirect ? Field("Target archive") : null;
        var target = Field(redirect ? "Target file" : "Override file");
        if (!redirect)
        {
            var browse = new Button { Text = "Browse…", AccessibilityName = "Browse override files" };
            target.GetParent().AddChild(browse);
            browse.Pressed += () => BrowseOverrides(browse, target);
        }

        var buttons = new HBoxContainer();
        _properties.AddChild(buttons);
        var apply = new Button { Text = "Apply", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var remove = new Button { Text = "Remove", Disabled = true };
        buttons.AddChild(apply);
        buttons.AddChild(remove);
        var list = new ItemList { AccessibilityName = OverridePageName(kind), CustomMinimumSize = new(0, CreatorRowHeight * 5) };
        _properties.AddChild(list);
        var rules = Document.AauFileRules().Where(rule => rule.Kind == kind).ToList();
        FillList();
        list.ItemSelected += _ => remove.Disabled = false;
        list.ItemActivated += Edit;
        list.GuiInput += ListInput;
        remove.Pressed += Remove;
        apply.Pressed += Apply;

        LineEdit Field(string label)
        {
            var row = new HBoxContainer();
            _properties.AddChild(row);
            var caption = Text(row, label, ChromeControlFontSize);
            caption.CustomMinimumSize = new(SliderLabelWidth, CreatorRowHeight);
            caption.VerticalAlignment = VerticalAlignment.Center;
            var edit = OverridePathEdit(label.Replace(" ", ""), "", "");
            edit.AccessibilityName = label;
            row.AddChild(edit);

            return edit;
        }

        void FillList()
        {
            list.Clear();
            foreach (var rule in rules)
                list.AddItem($"{rule.InputPath} → {rule.OutputPath}");
            remove.Disabled = true;
        }

        void Edit(long index)
        {
            var rule = rules[(int)index];
            SetFields(sourceArchive, source, rule.InputPath);
            SetFields(targetArchive, target, rule.OutputPath);
        }

        void ListInput(InputEvent input)
        {
            if (input is InputEventKey { Pressed: true, Keycode: Key.Delete })
            {
                Remove();
                list.AcceptEvent();
            }
        }

        void Remove()
        {
            if (!list.IsAnythingSelected())
                return;
            var updated = new List<AauFileOverride>(rules);
            updated.RemoveAt(list.GetSelectedItems()[0]);
            Commit(updated);
        }

        void Commit(List<AauFileOverride> updated)
        {
            Change(document => document.UpdateAauFileRules(kind, updated));
            rules = updated;
            FillList();
        }

        void Apply()
        {
            var rule = new AauFileOverride(kind, Join(sourceArchive, source), redirect ? Join(targetArchive, target) : target.Text.Replace('/', '\\'));
            int index = rules.FindIndex(existing => existing.InputPath == rule.InputPath);
            if (index < 0)
            {
                Store();
                return;
            }
            var confirm = new ConfirmationDialog
            {
                Title = "Apply",
                DialogText = $"A rule for {rule.InputPath} already exists. Overwrite it?",
                OkButtonText = "Overwrite",
                Theme = Theme
            };
            list.AddChild(confirm);
            confirm.Confirmed += Store;
            confirm.Confirmed += confirm.QueueFree;
            confirm.Canceled += confirm.QueueFree;
            ModalDialogInput.PopupCentered(confirm, UnsavedDialogSize);

            void Store()
            {
                try
                {
                    Document.ValidateOverrideFile(rule);
                    var updated = new List<AauFileOverride>(rules);
                    if (index < 0)
                        updated.Add(rule);
                    else
                        updated[index] = rule;
                    Commit(updated);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    ShowError(error.Message);
                }
            }
        }

        static string Join(LineEdit? archiveField, LineEdit file)
        {
            return archiveField is null || archiveField.Text.Length == 0 ? file.Text : $"{archiveField.Text}/{file.Text}";
        }

        static void SetFields(LineEdit? archiveField, LineEdit file, string path)
        {
            int separator = archiveField is null ? -1 : path.LastIndexOf('/');
            if (archiveField is not null)
                archiveField.Text = separator < 0 ? "" : path[..separator];
            file.Text = path[(separator + 1)..];
        }
    }

    private void BrowseOverrides(Button trigger, LineEdit target)
    {
        var files = Assets.Files;
        string root = Path.Combine(files.DataDirectory, "override");
        var content = OpenCreatorPopover(trigger, new Vector2(300, 300), InspectorPopoverTop);
        var directory = Text(content, "override", ChromeControlFontSize);
        var list = new ItemList { SizeFlagsVertical = SizeFlags.ExpandFill, AccessibilityName = "Override files" };
        content.AddChild(list);
        string folder = root;
        try
        {
            if (!files.DirectoryExists(root))
                files.CreateDirectory(root);
            if (target.Text.Length > 0)
            {
                string parent = Path.GetDirectoryName(CharacterCardAssets.AssetPath(files.DataDirectory, "override/" + target.Text))!;
                if (files.DirectoryExists(parent))
                    folder = parent;
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            folder = root;
        }
        Refresh();
        list.ItemActivated += Activate;
        list.GrabFocus();

        void Refresh()
        {
            list.Clear();
            directory.Text = Path.GetRelativePath(files.DataDirectory, folder);
            if (folder != root)
                list.AddItem("..");
            try
            {
                var entries = files.List(folder).OrderByDescending(static entry => entry.IsDirectory)
                    .ThenBy(static entry => entry.Path, StringComparer.OrdinalIgnoreCase);
                foreach (var entry in entries)
                {
                    if (entry.IsHidden || files.IsLink(entry.Path))
                        continue;
                    int index = list.AddItem(Path.GetFileName(entry.Path) + (entry.IsDirectory ? "/" : ""));
                    list.SetItemMetadata(index, entry.Path);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                SetStatus(error.Message);
            }
        }

        void Activate(long selected)
        {
            int index = (int)selected;
            if (list.GetItemText(index) == "..")
                folder = Path.GetDirectoryName(folder)!;
            else
            {
                string path = list.GetItemMetadata(index).AsString();
                if (files.DirectoryExists(path))
                    folder = path;
                else
                {
                    target.Text = Path.GetRelativePath(root, path).Replace('/', '\\');
                    CloseCreatorPopover();
                    return;
                }
            }
            Refresh();
        }
    }

    private static LineEdit OverridePathEdit(string name, string pathText, string placeholder)
    {
        return new LineEdit
        {
            Name = name,
            Text = pathText,
            PlaceholderText = placeholder,
            MaxLength = MaximumOverridePathCharacters,
            CustomMinimumSize = new(0, CreatorControlHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
    }
}
