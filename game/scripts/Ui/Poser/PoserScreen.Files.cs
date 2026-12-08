using AAReborn.AssetLoading;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using AAReborn.Storage.Installation;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private static readonly string[] ObjectFilters = ["*.glb,*.xx,*.xxo ; 3D models"];
    private static readonly string[] SceneFilters = [$"*{PoserSceneStore.Extension} ; Poser scene"];
    private string? _scenePath;
    private string? _importedSceneName;
    private DirectoryInfo? _sceneAssets;
    private CardSheet? _discardSheet;

    private void ChooseObject(Guid parent)
    {
        PickFile("Import object", ObjectFilters, source => ImportObject(source, parent));
    }

    private void ImportObject(string source, Guid parent)
    {
        var visual = LoadPickedObject(source, "", source);
        AddItem(new PoserItem { ParentId = parent, Kind = PoserItemKind.Object, Name = Path.GetFileNameWithoutExtension(PoserObjectLoader.DisplayFileName(visual, source)), Source = source }, visual);
    }

    private static bool IsFileError(Exception error)
    {
        return error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Text.Json.JsonException;
    }

    private void ChooseHost()
    {
        PickFile("Choose material source", ["*.xx ; AA2 model"], ApplyHost);

        void ApplyHost(string path)
        {
            ReplaceAsset(CurrentItem with { HostSource = path }, path);
        }
    }

    private static Node3D LoadPickedObject(string source, string host, string picked)
    {
        var visual = PoserObjectLoader.Load(source, host);
        try
        {
            PoserAssetSource.RememberPick(picked);
            return visual;
        }
        catch
        {
            visual.Free();
            throw;
        }
    }

    private void ReplaceAsset(PoserItem item, string picked)
    {
        var entry = _byId[item.Id];
        var replacement = LoadPickedObject(item.Source, item.HostSource, picked);
        if (item.HostSource.Length != 0 && !PoserObjectLoader.IsReplacement(replacement, item.Source))
            item = item with { HostSource = "" };
        if (entry.Item != item)
            Record(new(entry.Row.GetIndex(), entry.Item, item));
        UpdateEntry(entry, item, replacement);
        Select(entry);
    }

    private void Guard(Action proceed)
    {
        FinishDrag();
        if (_step == _savedStep && !_unsavedDeposit)
        {
            proceed();
            return;
        }
        EndInteraction();
        var sheet = CharacterCardBrowser.OpenSheet(this, new("Unsaved scene", new(300, 90), "Keep editing"), () => _discardSheet = null);
        _discardSheet = sheet;
        sheet.Content.AddChild(new Label { Text = "Discard your unsaved changes?" });
        CreatorScreen.DialogAction(sheet, "Discard changes").Pressed += Discard;

        void Discard()
        {
            sheet.Close();
            proceed();
        }
    }

    private void NewScene()
    {
        Guard(() => AdoptScene(new(new([], PoserEnvironment.Default)), null));
    }

    private void ChooseScene()
    {
        Guard(OpenScenePicker);
    }

    private void OpenScenePicker()
    {
        if (Assets.Files is AndroidInstallationFiles android)
            ChooseAndroidScene(android, FileDialog.FileModeEnum.OpenFile);
        else
            PickFile("Load scene", SceneFilters, LoadScene);
    }

    private void LoadScene(string path)
    {
        if (Assets.Files is AndroidInstallationFiles android && (PoserItem.IsDocumentSource(path) || AndroidPoserSceneFile.IsInstallationPath(path)))
        {
            using var source = new PoserAssetSource(path);
            var destination = PoserItem.IsDocumentSource(path) ? android.RelativeDocumentPath(path) : path;
            AdoptScene(AndroidPoserSceneFile.Read(source), destination?.EndsWith(PoserSceneStore.Extension, StringComparison.OrdinalIgnoreCase) == true ? destination : null);
            _importedSceneName = source.Name;
            return;
        }
        AdoptScene(PoserSceneStore.Load(path), path);
    }

    private void AdoptScene(LoadedPoserScene loaded, string? path)
    {
        StopPerformance(false);
        ApplyPerformance(null);
        Select(null);
        ClearHierarchySearch();
        _menuParent = Guid.Empty;
        while (_treeRoot.GetFirstChild() is { } row)
            Remove(_byId[RowId(row)]);
        _history.Clear();
        _sceneAssets?.Delete(recursive: true);
        _sceneAssets = loaded.AssetDirectory;
        var scene = loaded.Scene;
        _step = 0;
        _savedStep = 0;
        _unsavedDeposit = false;
        _scenePath = path;
        _importedSceneName = null;
        ApplyEnvironment(scene.Environment, reload: true);
        foreach (var item in scene.Items)
            Insert(item, -1);
        ApplyPerformance(scene.Performance is { } performance ? CaptureCameraFocusReferences(performance) : null);
    }

    private void SaveScene()
    {
        FinishDrag();
        if (Assets.Files is AndroidInstallationFiles android && (_scenePath is null || !AndroidPoserSceneFile.IsInstallationPath(_scenePath)))
            ChooseAndroidScene(android, FileDialog.FileModeEnum.SaveFile);
        else if (_scenePath is null)
            PickFile("Save scene", SceneFilters, WriteScene, FileDialog.FileModeEnum.SaveFile);
        else
            TryFileAction(WriteScene, _scenePath);
    }

    private void WriteScene(string path)
    {
        WriteScene(path, true);
    }

    private void WriteScene(string path, bool overwrite)
    {
        if (!path.EndsWith(PoserSceneStore.Extension, StringComparison.OrdinalIgnoreCase))
            path += PoserSceneStore.Extension;
        var scene = new PoserScene(SnapshotChildren(_treeRoot), _environment, _performance);
        if (Assets.Files is AndroidInstallationFiles android)
            AndroidPoserSceneFile.Save(android, path, scene, overwrite);
        else
            PoserSceneStore.Save(path, scene);
        _savedStep = _step;
        _unsavedDeposit = false;
        _scenePath = path;
        Notice($"Saved {(OperatingSystem.IsAndroid() ? path : Path.GetFileName(path))}.");
    }

    private void ChooseAndroidScene(AndroidInstallationFiles files, FileDialog.FileModeEnum mode)
    {
        EndInteraction();
        bool saving = mode == FileDialog.FileModeEnum.SaveFile;
        var dialog = new ConfirmationDialog { Title = $"{(saving ? "Save to" : "Load from")} {AndroidPoserSceneFile.Directory}", OkButtonText = saving ? "Save" : "Load", Exclusive = true };
        var content = new VBoxContainer();
        dialog.AddChild(content);
        var listed = new ItemList { CustomMinimumSize = new(300, 120), SizeFlagsVertical = SizeFlags.ExpandFill };
        content.AddChild(listed);
        var filename = new LineEdit { PlaceholderText = "Scene filename", Visible = saving };
        content.AddChild(filename);
        try
        {
            foreach (var path in files.FilesIn(AndroidPoserSceneFile.Directory).Order(StringComparer.OrdinalIgnoreCase))
                if (path.EndsWith(PoserSceneStore.Extension, StringComparison.OrdinalIgnoreCase))
                    listed.AddItem(Path.GetFileName(path));
            if (saving)
                filename.Text = _importedSceneName ?? Path.GetFileName(_scenePath) ?? "";
        }
        catch (Exception error) when (IsFileError(error))
        {
            Notice(error.Message);
        }
        if (!saving)
        {
            dialog.AddButton("Browse device…").Pressed += BrowseDevice;
            dialog.AddButton("App-private scenes…").Pressed += BrowsePrivate;
        }
        listed.ItemSelected += SelectName;
        filename.TextChanged += UpdateAccept;
        UpdateAccept(filename.Text);
        dialog.Confirmed += Accept;
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCenteredClamped(new(480, 300));

        void SelectName(long index)
        {
            filename.Text = listed.GetItemText((int)index);
            UpdateAccept(filename.Text);
        }

        void UpdateAccept(string name)
        {
            dialog.GetOkButton().Disabled = string.IsNullOrWhiteSpace(name);
        }

        void BrowseDevice()
        {
            dialog.Hide();
            dialog.QueueFree();
            PickFile("Open scene from device", SceneFilters, LoadScene);
        }

        void BrowsePrivate()
        {
            dialog.Hide();
            dialog.QueueFree();
            var privateDialog = CreateFileDialog("Load app-private scene", SceneFilters, FileDialog.FileModeEnum.OpenFile);
            privateDialog.UseNativeDialog = false;
            privateDialog.Access = FileDialog.AccessEnum.Userdata;
            ShowFileDialog(privateDialog, LoadScene);
        }

        void Accept()
        {
            dialog.QueueFree();
            TryFileAction(SelectAndroidFile, filename.Text);
        }

        void SelectAndroidFile(string name)
        {
            if (!saving)
            {
                LoadScene(Path.Combine(AndroidPoserSceneFile.Directory, name));
                return;
            }
            string path = AndroidPoserSceneFile.SavePath(name);
            if (!files.FileExists(path))
            {
                WriteScene(path, false);
            }
            else
            {
                var replace = new ConfirmationDialog { Title = "Replace scene?", DialogText = $"Replace {path}?", OkButtonText = "Replace", Exclusive = true };
                replace.Confirmed += Overwrite;
                replace.Canceled += replace.QueueFree;
                AddChild(replace);
                replace.PopupCentered();

                void Overwrite()
                {
                    replace.QueueFree();
                    TryFileAction(WriteScene, path);
                }
            }
        }
    }

    private void PickFile(string caption, string[] filters, Action<string> selected, FileDialog.FileModeEnum mode = FileDialog.FileModeEnum.OpenFile)
    {
        ShowFileDialog(CreateFileDialog(caption, filters, mode), selected);
    }

    private void ShowFileDialog(FileDialog dialog, Action<string> selected)
    {
        dialog.FileSelected += Chosen;
        dialog.PopupCenteredRatio(0.7f);

        void Chosen(string path)
        {
            dialog.QueueFree();
            TryFileAction(selected, path);
        }
    }

    private FileDialog CreateFileDialog(string caption, string[] filters, FileDialog.FileModeEnum mode)
    {
        EndInteraction();
        var dialog = new FileDialog
        {
            Title = caption,
            Access = FileDialog.AccessEnum.Filesystem,
            FileMode = mode,
            Filters = filters,
            UseNativeDialog = true,
            Exclusive = true
        };
        AddChild(dialog);
        dialog.Canceled += dialog.QueueFree;

        return dialog;
    }

    private void TryFileAction(Action<string> selected, string path)
    {
        try
        {
            selected(path);
        }
        catch (Exception error) when (IsFileError(error))
        {
            Notice(error.Message);
        }
    }
}
