using AAReborn.Formats.AA2U;
using AAReborn.Rendering.Poser;
using AAReborn.Ui.Creator;
using Godot;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const string LibrarySection = "@library";

    private readonly LineEdit _filter = new()
    {
        PlaceholderText = "Find pose",
        SizeFlagsHorizontal = SizeFlags.ExpandFill
    };

    private readonly ItemList _library = new()
    {
        MaxColumns = 0,
        FixedColumnWidth = 84,
        IconMode = ItemList.IconModeEnum.Top,
        FixedIconSize = new Vector2I(80, 46),
        SizeFlagsVertical = SizeFlags.ExpandFill
    };

    private readonly List<string> _poseFiles = [];
    private string _poseFolder = "";
    private Button _savePose = null!, _loadPose = null!, _applyPose = null!;

    private Control BuildLibrary()
    {
        var body = new VBoxContainer();
        var row = new HBoxContainer();
        body.AddChild(row);
        _loadPose = Command(row, "Load…", () => BrowsePose(Target(ToolPanel.Poses)!));
        _savePose = Command(row, "+ Save", () => SavePoseAs(Target(ToolPanel.Poses)!));
        _applyPose = Command(row, "Apply", Apply);
        row.AddChild(_filter);
        _filter.AddThemeConstantOverride("minimum_character_width", 3);
        _filter.TextChanged += FilterLibrary;
        Command(row, "…", BrowseFolder).TooltipText = "Browse pose folder";
        Command(row, "↻", RefreshLibrary).TooltipText = "Refresh pose folder";
        body.AddChild(_library);
        _library.ItemSelected += _ => _applyPose.Disabled = _loadPose.Disabled;
        _library.ItemActivated += _ => Apply();
        _library.ItemClicked += PreviewPose;
        _poseFolder = _layouts.GetValue(LibrarySection, "folder", "").AsString();
        RefreshLibrary();

        void BrowseFolder()
        {
            PickFile("Browse pose folder", [], OpenFolder, FileDialog.FileModeEnum.OpenDir);
        }

        void OpenFolder(string folder)
        {
            _poseFolder = folder;
            _layouts.SetValue(LibrarySection, "folder", folder);
            _filter.Clear();
            RefreshLibrary();
        }

        void Apply()
        {
            if (_applyPose.Disabled || _library.GetSelectedItems() is not [int index] || Target(ToolPanel.Poses) is not { } target)
                return;

            TryFileAction(path => LoadCharacterPose(target, path), _library.GetItemMetadata(index).AsString());
        }

        return body;
    }

    private void RememberPose(string path)
    {
        _poseFolder = Path.GetDirectoryName(path) ?? "";
        _layouts.SetValue(LibrarySection, "folder", _poseFolder);
        _filter.Clear();
        RenderingServer.FramePostDraw += CapturePreview;

        void CapturePreview()
        {
            RenderingServer.FramePostDraw -= CapturePreview;

            if (!IsInsideTree())
                return;

            using Image image = _stage.GetTexture().GetImage();
            image.Resize(160, 90);
            image.SavePng(Thumbnail(path));
            RefreshLibrary();
        }
    }

    private static string Thumbnail(string path) => $"user://pose-{path.Sha256Text()}.png";

    private void PreviewPose(long index, Vector2 position, long button)
    {
        if (button != (long)MouseButton.Right)
            return;

        string path = _library.GetItemMetadata((int)index).AsString();

        var preview = new ConfirmationDialog
        {
            Title = Path.GetFileName(path),
            OkButtonText = "Apply"
        };

        var column = new VBoxContainer();
        preview.AddChild(column);

        column.AddChild(new Label
        {
            Text = _pinButtons[ToolPanel.Poses].Text
        });

        column.AddChild(new TextureRect
        {
            Texture = _library.GetItemIcon((int)index),
            CustomMinimumSize = new Vector2(320, 180),
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
        });

        _library.AddChild(preview);
        preview.GetOkButton().Disabled = _loadPose.Disabled;
        preview.Confirmed += Apply;
        preview.Canceled += preview.QueueFree;
        preview.AddButton("Delete…", true, "delete");
        preview.CustomAction += ConfirmDelete;
        preview.PopupCentered(new Vector2I(380, 140));

        void Apply()
        {
            preview.QueueFree();

            if (Target(ToolPanel.Poses) is { Visual: PoserCharacter { BodyDriven: false } } target)
                TryFileAction(file => LoadCharacterPose(target, file), path);
        }

        void ConfirmDelete(StringName action)
        {
            preview.QueueFree();

            var confirm = new ConfirmationDialog
            {
                Title = "Delete file?",
                DialogText = $"Permanently delete this entire file?\n{path}",
                OkButtonText = "Delete"
            };

            _library.AddChild(confirm);
            confirm.Confirmed += Delete;
            confirm.Canceled += confirm.QueueFree;
            confirm.PopupCentered();

            void Delete()
            {
                confirm.QueueFree();

                if (DirAccess.RemoveAbsolute(path) == Error.Ok)
                {
                    if (FileAccess.FileExists(Thumbnail(path)))
                        DirAccess.RemoveAbsolute(Thumbnail(path));

                    RefreshLibrary();
                }
                else
                {
                    Notice("Could not delete the file.");
                }
            }
        }
    }

    private void RefreshLibrary()
    {
        _poseFiles.Clear();

        if (Directory.Exists(_poseFolder))
            try
            {
                foreach (string file in Directory.EnumerateFiles(_poseFolder))
                {
                    string extension = Path.GetExtension(file).ToLowerInvariant();

                    if (extension is ".pose" or ".scene" || (extension == ".png" && AauPhotoPose.HasEmbeddedPose(file)))
                        _poseFiles.Add(file);
                }
            }
            catch (Exception error) when (IsFileError(error))
            {
                Notice(error.Message);
            }

        FilterLibrary(_filter.Text);
    }

    private void FilterLibrary(string filter)
    {
        _library.Clear();
        _applyPose.Disabled = true;

        foreach (string file in _poseFiles)
        {
            string title = Path.GetFileNameWithoutExtension(file);

            if (!title.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;

            string thumbnail = Thumbnail(file);
            Texture2D icon = CreatorIcons.Get("Body");

            if (FileAccess.FileExists(thumbnail))
            {
                using var image = Image.LoadFromFile(thumbnail);

                if (image is not null)
                    icon = ImageTexture.CreateFromImage(image);
            }

            int index = _library.AddItem(title, icon);
            _library.SetItemMetadata(index, file);
            _library.SetItemTooltip(index, $"{file}\nRight-click for file actions");
        }
    }
}