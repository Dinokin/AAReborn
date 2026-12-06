using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private static readonly string[] ObjectFilters = ["*.glb,*.xx,*.xxo ; 3D models"];
    private static readonly string[] SceneFilters = [$"*{PoserSceneStore.Extension} ; Poser scene"];
    private string? _scenePath;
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
        return error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
    }

    private void ChooseHost()
    {
        PickFile("Choose material source", ["*.xx ; AA2 model"], ApplyHost);

        void ApplyHost(string path)
        {
            ReplaceAsset(CurrentItem with { HostSource = path }, path);
        }
    }

    private void ChooseReplacement()
    {
        if (CurrentItem.Kind == PoserItemKind.Character)
        {
            RelinkCharacter();
            return;
        }
        PickFile("Relink object", ObjectFilters, ReplaceObject);

        void ReplaceObject(string path)
        {
            ReplaceAsset(CurrentItem with { Source = path }, path);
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

    private void ReplaceAsset(PoserItem item, string? picked = null)
    {
        var entry = _byId[item.Id];
        var replacement = item.Kind == PoserItemKind.Character ? BuildCharacter(item) : LoadPickedObject(item.Source, item.HostSource, picked ?? item.Source);
        if (item.HostSource.Length != 0 && !PoserObjectLoader.IsReplacement(replacement, item.Source))
            item = item with { HostSource = "" };
        if (entry.Item != item)
            Record(new(entry.Row.GetIndex(), entry.Item, item));
        UpdateEntry(entry, item, replacement);
        Select(entry);
    }

    private void RelinkCharacter()
    {
        EndInteraction();
        CharacterCardBrowser.Open(OpenSheet, ReplaceCard);

        CardSheet OpenSheet(string title, Vector2I size)
        {
            return _characterSheet = CharacterCardBrowser.OpenSheet(this, new(title, size), () => _characterSheet = null);
        }

        void ReplaceCard(AAReborn.Storage.Cards.CharacterCard card)
        {
            ReplaceAsset(CurrentItem with { Source = card.Path });
        }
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
        Guard(() => AdoptScene([], null));
    }

    private void ChooseScene()
    {
        Guard(OpenScenePicker);
    }

    private void OpenScenePicker()
    {
        PickFile("Load scene", SceneFilters, LoadScene);
    }

    private void LoadScene(string path)
    {
        AdoptScene(PoserSceneStore.Load(path), path);
    }

    private void AdoptScene(PoserItem[] items, string? path)
    {
        Select(null);
        _menuParent = Guid.Empty;
        while (_treeRoot.GetFirstChild() is { } row)
            Remove(_byId[RowId(row)]);
        _history.Clear();
        _step = 0;
        _savedStep = 0;
        _scenePath = path;
        _treeRoot.SetText(0, path is null ? "Untitled scene" : Path.GetFileNameWithoutExtension(path));
        foreach (var item in items)
            Insert(item, -1);
        RefreshHistory();
    }

    private void SaveScene()
    {
        FinishDrag();
        if (_scenePath is null)
            PickFile("Save scene", SceneFilters, WriteScene, FileDialog.FileModeEnum.SaveFile);
        else
            TryFileAction(WriteScene, _scenePath);
    }

    private void WriteScene(string path)
    {
        if (!path.EndsWith(PoserSceneStore.Extension, StringComparison.OrdinalIgnoreCase))
            path += PoserSceneStore.Extension;
        PoserSceneStore.Save(path, SnapshotChildren(_treeRoot));
        _savedStep = _step;
        _scenePath = path;
        _treeRoot.SetText(0, Path.GetFileNameWithoutExtension(path));
        Notice($"Saved {Path.GetFileName(path)}.");
    }

    private void PickFile(string caption, string[] filters, Action<string> selected, FileDialog.FileModeEnum mode = FileDialog.FileModeEnum.OpenFile)
    {
        EndInteraction();
        bool localScene = filters == SceneFilters && OS.HasFeature("android");
        var dialog = new FileDialog
        {
            Title = caption,
            Access = localScene ? FileDialog.AccessEnum.Userdata : FileDialog.AccessEnum.Filesystem,
            FileMode = mode,
            Filters = filters,
            UseNativeDialog = !localScene,
            Exclusive = true
        };
        AddChild(dialog);
        dialog.FileSelected += Chosen;
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCenteredRatio(0.7f);

        void Chosen(string path)
        {
            dialog.QueueFree();
            TryFileAction(selected, path);
        }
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
