using System.Text.Json;
using AAReborn.AssetLoading;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Installation;
using AAReborn.Storage.Poser;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private static readonly string[] ObjectFilters = ["*.glb,*.xx,*.xxo ; 3D models"];
    private static readonly string[] SceneFilters = [$"*{PoserSceneStore.Extension} ; Poser scene"];
    private CardSheet? _discardSheet;
    private string? _importedSceneName;
    private DirectoryInfo? _sceneAssets;
    private string? _scenePath;

    private void ChooseObject(Guid parent)
    {
        PickFile("Import object", ObjectFilters, source => ImportObject(source, parent));
    }

    private void ImportObject(string source, Guid parent)
    {
        Node3D visual = LoadPickedObject(source, "", source);

        AddItem(new PoserItem
        {
            ParentId = parent,
            Kind = PoserItemKind.Object,
            Name = Path.GetFileNameWithoutExtension(PoserObjectLoader.DisplayFileName(visual, source)),
            Source = source
        }, visual);
    }

    private static bool IsFileError(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or JsonException;

    private void ChooseHost()
    {
        PickFile("Choose material source", ["*.xx ; AA2 model"], ApplyHost);

        void ApplyHost(string path)
        {
            ReplaceAsset(CurrentItem with
            {
                HostSource = path
            }, path);
        }
    }

    private static Node3D LoadPickedObject(string source, string host, string picked)
    {
        Node3D visual = PoserObjectLoader.Load(source, host);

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
        SceneEntry entry = _byId[item.Id];
        Node3D replacement = LoadPickedObject(item.Source, item.HostSource, picked);

        if (item.HostSource.Length != 0 && !PoserObjectLoader.IsReplacement(replacement, item.Source))
            item = item with
            {
                HostSource = ""
            };

        if (entry.Item != item)
            Record(new SceneEdit(entry.Row.GetIndex(), entry.Item, item));

        UpdateEntry(entry, item, replacement);
        Select(entry);
    }

    private void Guard(Action proceed)
    {
        FinishDrag();

        if (_step == _savedStep)
        {
            proceed();

            return;
        }

        EndInteraction();
        CardSheet sheet = CharacterCardBrowser.OpenSheet(this, new CharacterCardBrowser.SheetOptions("Unsaved scene", new Vector2I(300, 90), "Keep editing"), () => _discardSheet = null);
        _discardSheet = sheet;

        sheet.Content.AddChild(new Label
        {
            Text = "Discard your unsaved changes?"
        });

        CreatorScreen.DialogAction(sheet, "Discard changes").Pressed += Discard;

        void Discard()
        {
            sheet.Close();
            proceed();
        }
    }

    private void NewScene()
    {
        Guard(() => AdoptScene(new LoadedPoserScene(new PoserScene([], PoserEnvironment.Default)), null));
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
            string? destination = PoserItem.IsDocumentSource(path) ? android.RelativeDocumentPath(path) : path;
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
        ReleaseSequenceFiles();
        _sceneAssets?.Delete(true);
        _sceneAssets = loaded.AssetDirectory;
        PoserScene scene = loaded.Scene;
        _step = 0;
        _savedStep = 0;
        _scenePath = path;
        _importedSceneName = null;
        ApplyEnvironment(scene.Environment, reload: true);

        foreach (PoserItem item in scene.Items)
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

        var scene = new PoserScene(SnapshotChildren(_treeRoot), _skyBaseline ?? _environment, _performance);

        if (Assets.Files is AndroidInstallationFiles android)
            AndroidPoserSceneFile.Save(android, path, scene, overwrite);
        else
            PoserSceneStore.Save(path, scene);

        _savedStep = _step;
        _scenePath = path;
        Notice($"Saved {(OperatingSystem.IsAndroid() ? path : Path.GetFileName(path))}.");
    }

    private void ChooseAndroidScene(AndroidInstallationFiles files, FileDialog.FileModeEnum mode, bool sequence = false)
    {
        EndInteraction();
        string extension = sequence ? SequenceExtension : PoserSceneStore.Extension;
        bool saving = mode == FileDialog.FileModeEnum.SaveFile;

        var dialog = new ConfirmationDialog
        {
            Title = $"{(saving ? "Save to" : "Load from")} {AndroidPoserSceneFile.Directory}",
            OkButtonText = saving ? "Save" : "Load",
            Exclusive = true
        };

        var content = new VBoxContainer();
        dialog.AddChild(content);

        var listed = new ItemList
        {
            CustomMinimumSize = new Vector2(300, 120),
            SizeFlagsVertical = SizeFlags.ExpandFill
        };

        content.AddChild(listed);

        var filename = new LineEdit
        {
            PlaceholderText = sequence ? "Sequence filename" : "Scene filename",
            Visible = saving
        };

        content.AddChild(filename);

        try
        {
            foreach (string path in files.FilesIn(AndroidPoserSceneFile.Directory).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    listed.AddItem(Path.GetFileName(path));
            }

            if (saving && !sequence)
                filename.Text = _importedSceneName ?? Path.GetFileName(_scenePath) ?? "";
        }
        catch (Exception error) when (IsFileError(error))
        {
            Notice(error.Message);
        }

        if (!saving)
        {
            dialog.AddButton("Browse device…").Pressed += BrowseDevice;

            if (!sequence)
                dialog.AddButton("App-private scenes…").Pressed += BrowsePrivate;
        }

        listed.ItemSelected += SelectName;
        filename.TextChanged += UpdateAccept;
        UpdateAccept(filename.Text);
        dialog.Confirmed += Accept;
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCenteredClamped(new Vector2I(480, 300));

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

            if (sequence)
                PickFile("Import sequence", SequenceFilters, ImportSequence);
            else
                PickFile("Open scene from device", SceneFilters, LoadScene);
        }

        void BrowsePrivate()
        {
            dialog.Hide();
            dialog.QueueFree();
            FileDialog privateDialog = CreateFileDialog("Load app-private scene", SceneFilters, FileDialog.FileModeEnum.OpenFile);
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
                string selected = Path.Combine(AndroidPoserSceneFile.Directory, name);

                if (sequence)
                    ImportSequence(selected);
                else
                    LoadScene(selected);

                return;
            }

            string path = AndroidPoserSceneFile.SavePath(name, extension);

            if (!files.FileExists(path))
            {
                if (sequence)
                    ExportSequence(path);
                else
                    WriteScene(path, false);
            }
            else
            {
                var replace = new ConfirmationDialog
                {
                    Title = sequence ? "Replace sequence?" : "Replace scene?",
                    DialogText = $"Replace {path}?",
                    OkButtonText = "Replace",
                    Exclusive = true
                };

                replace.Confirmed += Overwrite;
                replace.Canceled += replace.QueueFree;
                AddChild(replace);
                replace.PopupCentered();

                void Overwrite()
                {
                    replace.QueueFree();
                    TryFileAction(sequence ? ExportSequence : WriteScene, path);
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