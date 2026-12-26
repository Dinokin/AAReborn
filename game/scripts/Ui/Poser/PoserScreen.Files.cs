using System.Collections.Immutable;
using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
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
    private static readonly string[] OpenSceneFilters = [$"*{PoserSceneStore.Extension},*.scene ; Poser and AA2U scenes ; image/png,application/json,application/octet-stream"];
    private static readonly string[] SaveSceneFilters = [$"*{PoserSceneStore.Extension} ; Poser scene"];
    private Guid _coverCamera;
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

    private static bool IsFileError(Exception error) => PoserAssetSource.IsFileError(error);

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
            proceed();
        else
            ConfirmDiscard(proceed);
    }

    private void ConfirmDiscard(Action proceed, Stream? pendingStage = null)
    {
        EndInteraction();
        CardSheet sheet = CharacterCardBrowser.OpenSheet(this, new CharacterCardBrowser.SheetOptions("Unsaved scene", new Vector2I(300, 90), "Keep editing"), () => _discardSheet = null);
        _discardSheet = sheet;

        sheet.Content.AddChild(new Label
        {
            Text = "Discard your unsaved changes?"
        });

        CreatorScreen.DialogAction(sheet, "Discard changes").Pressed += Discard;

        if (pendingStage is not null)
            sheet.Content.TreeExiting += pendingStage.Dispose;

        void Discard()
        {
            if (pendingStage is not null)
                sheet.Content.TreeExiting -= pendingStage.Dispose;

            using (pendingStage)
            {
                sheet.Close();
                proceed();
            }
        }
    }

    private void NewScene()
    {
        Guard(() => AdoptScene(new LoadedPoserScene(new PoserScene([], PoserEnvironment.Default)), null));
    }

    private void ChooseScene()
    {
        if (Assets.Files is AndroidInstallationFiles android)
            ChooseAndroidScene(android, FileDialog.FileModeEnum.OpenFile);
        else
            PickFile("Open stage", OpenSceneFilters, LoadScene);
    }

    private void LoadScene(string path)
    {
        using var source = new PoserAssetSource(path.StartsWith("user://", StringComparison.Ordinal) ? ProjectSettings.GlobalizePath(path) : path);
        string? importedName = source.Virtual ? source.Name : null;
        Stream stream = source.Virtual ? AndroidPoserSceneFile.OpenRead(source) : source.OpenRead();
        var deferred = false;

        try
        {
            bool embedded = !source.Name.EndsWith(".scene", StringComparison.OrdinalIgnoreCase);

            if (!embedded || !PoserSceneStore.ReadStageHeader(stream))
            {
                AssignScene(AauPhotoPose.ReadScene(stream, embedded));

                return;
            }

            FinishDrag();

            if (_step == _savedStep)
            {
                OpenStage(path);
            }
            else
            {
                // Keep the validated stream. Android documents may require a full copy just to seek.
                ConfirmDiscard(ConfirmOpen, stream);
                deferred = true;
            }
        }
        finally
        {
            if (!deferred)
                stream.Dispose();
        }

        void ConfirmOpen()
        {
            TryFileAction(OpenStage, path);
        }

        void OpenStage(string selected)
        {
            string? destination = selected;

            if (importedName is not null && Assets.Files is AndroidInstallationFiles android)
            {
                if (PoserItem.IsDocumentSource(selected))
                    destination = android.RelativeDocumentPath(selected);

                if (destination?.EndsWith(PoserSceneStore.Extension, StringComparison.OrdinalIgnoreCase) != true)
                    destination = null;
            }

            AdoptScene(PoserSceneStore.ReadStageBody(stream), destination);
            _importedSceneName = importedName;
        }
    }

    private void AdoptScene(LoadedPoserScene loaded, string? path)
    {
        StopPerformance(false);
        _pins.Clear();
        ApplyPerformance(null);
        Select(null);
        ClearHierarchySearch();
        _menuParent = Guid.Empty;

        while (_treeRoot.GetFirstChild() is { } row)
            Remove(_byId[RowId(row)]);

        _history.Clear();

        if (_sceneAssets != loaded.AssetDirectory)
            _sceneAssets?.Delete(true);

        _album.Clear();
        _album.AddRange(loaded.Scene.Album);
        _sceneAssets = loaded.AssetDirectory;
        PoserScene scene = loaded.Scene;
        _outfits.Clear();
        _outfits.AddRange(scene.Outfits);
        _step = 0;
        _savedStep = 0;
        _scenePath = path;
        _importedSceneName = null;
        ApplyEnvironment(scene.Environment, reload: true);

        foreach (PoserItem item in scene.Items)
            Insert(item, -1);

        ApplyPerformance(scene.Performance is { } performance ? CaptureCameraFocusReferences(ResolveBodyMotions(performance)) : null);
        RestoreSession(scene.Session);
    }

    private PoserPerformance ResolveBodyMotions(PoserPerformance performance)
    {
        ImmutableDictionary<Guid, PoserPerformerTracks> performers = performance.Performers;

        foreach ((Guid id, PoserPerformerTracks tracks) in performance.Performers)
        {
            if (tracks.Clips is not [{ Kind: SequenceSource.Vmd, Duration: 0 } body, ..])
                continue;

            SequenceClip resolved;

            try
            {
                resolved = _playback.Sources.ResolveBody(body, _byId[id].Visual as PoserCharacter);
            }
            catch (Exception error) when (IsFileError(error))
            {
                Notice(error.Message);

                resolved = body with
                {
                    Duration = SequenceClip.MinimumLength,
                    Out = SequenceClip.MinimumLength
                };
            }

            performers = performers.SetItem(id, tracks with
            {
                Clips = tracks.Clips.SetItem(0, resolved)
            });
        }

        return performers == performance.Performers
            ? performance
            : performance with
            {
                Performers = performers
            };
    }

    private void SaveScene()
    {
        FinishDrag();

        if (Assets.Files is AndroidInstallationFiles android && (_scenePath is null || !AndroidPoserSceneFile.IsInstallationPath(_scenePath)))
            ChooseAndroidScene(android, FileDialog.FileModeEnum.SaveFile);
        else if (_scenePath is null)
            PickFile("Save scene", SaveSceneFilters, WriteScene, FileDialog.FileModeEnum.SaveFile);
        else
            TryFileAction(WriteScene, _scenePath);
    }

    private void WriteScene(string path)
    {
        WriteScene(path, true);
    }

    private PoserScene SnapshotSession()
    {
        var physics = new Dictionary<Guid, byte[]>();

        foreach ((Guid id, SceneEntry entry) in _byId)
        {
            if (entry.Visual is PoserCharacter actor && (actor.BodyDriven ? _playing || _heldPerformance : !entry.Item.Pose.PhysicsPaused) && actor.SequenceRig.Physics.Secondary.Runtime is { } runtime)
                physics.Add(id, runtime.CaptureSimulation());
        }

        return new PoserScene(SnapshotChildren(_treeRoot), _environment, _performance)
        {
            Album = _album.ToArray(),
            Outfits = _outfits.ToArray(),
            Session = new PoserSession(_editor.Transform, _editor.Fov, _frame, _previewing, _watchCamera, _byId.ContainsKey(_coverCamera) ? _coverCamera : Guid.Empty, _selected?.Item.Id ?? Guid.Empty, physics)
            {
                Recovery = new CameraRecovery(_clearance.Frame, _clearance.Obstructed, _clearance.Source, _clearance.Fraction)
            }
        };
    }

    private void RestoreSession(PoserSession? session)
    {
        _coverCamera = session?.Cover ?? Guid.Empty;

        if (session is null)
            return;

        _editor.Transform = session.View;
        _editor.Fov = session.Fov;

        if (session.Previewing && _performance is not null)
        {
            SeekPerformance(session.Frame);

            if (session.Physics.Count != 0)
            {
                PreparePropColliders();
                _playback.SetPhysics(true);
                _heldPerformance = true;
            }
        }

        var compatible = true;

        foreach ((Guid id, byte[] simulation) in session.Physics)
        {
            if (!_byId.TryGetValue(id, out SceneEntry? entry) || entry.Visual is not PoserCharacter actor || actor.SequenceRig.Physics.Secondary.Runtime?.RestoreSimulation(simulation) != true)
            {
                compatible = false;

                break;
            }
        }

        if (!compatible)
        {
            _heldPerformance = false;
            _playback.SetPhysics(false);

            foreach (SceneEntry entry in _byId.Values)
            {
                if (entry.Visual is PoserCharacter actor)
                {
                    actor.SequenceRig.Physics.Refit();
                    actor.SequenceRig.ResetSprings();
                }
            }

            Notice("The saved simulation did not match the scene. All physics were reset.");
        }

        if (_heldPerformance)
            HoldPhysics(true);

        _clearance.Frame = session.Recovery.Frame;
        _clearance.Obstructed = session.Recovery.Obstructed;
        _clearance.Source = session.Recovery.Source;
        _clearance.Fraction = session.Recovery.Fraction;
        WatchPerformance(session.Watching, true);
        Select(_byId.GetValueOrDefault(session.Selection));
        RefreshTransport();
    }

    private async void WriteScene(string path, bool overwrite)
    {
        if (_capturing)
            return;

        try
        {
            if (!path.EndsWith(PoserSceneStore.Extension, StringComparison.OrdinalIgnoreCase))
                path += PoserSceneStore.Extension;

            PoserScene scene = SnapshotSession();
            SceneEntry? camera = _byId.GetValueOrDefault(_coverCamera);
            Vector2I size = camera?.Item.Output ?? _stage.Size;
            const int longestSide = 1920;
            int longest = Math.Max(size.X, size.Y);

            if (longest > longestSide)
                size = (Vector2I)((Vector2)size * ((float)longestSide / longest));

            int step = _step;
            using Image image = await CaptureImage(camera, size.Max(new Vector2I(2, 2)));

            scene = scene with
            {
                Preview = image.SavePngToBuffer()
            };

            if (Assets.Files is AndroidInstallationFiles android)
                AndroidPoserSceneFile.Save(android, path, scene, overwrite);
            else
                PoserSceneStore.Save(path, scene);

            _savedStep = step;
            _scenePath = path;
            Notice($"Saved {(OperatingSystem.IsAndroid() ? path : Path.GetFileName(path))}.");
        }
        catch (Exception error) when (IsFileError(error))
        {
            Notice(error.Message);
        }
    }

    private void ChooseAndroidScene(AndroidInstallationFiles files, FileDialog.FileModeEnum mode)
    {
        EndInteraction();
        string extension = PoserSceneStore.Extension;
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
            PlaceholderText = "Scene filename",
            Visible = saving
        };

        content.AddChild(filename);

        try
        {
            foreach (string path in files.FilesIn(AndroidPoserSceneFile.Directory).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase) || (!saving && path.EndsWith(".scene", StringComparison.OrdinalIgnoreCase)))
                    listed.AddItem(Path.GetFileName(path));
            }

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

            PickFile("Open scene from device", OpenSceneFilters, LoadScene);
        }

        void BrowsePrivate()
        {
            dialog.Hide();
            dialog.QueueFree();
            FileDialog privateDialog = CreateFileDialog("Load app-private scene", OpenSceneFilters, FileDialog.FileModeEnum.OpenFile);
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

                LoadScene(selected);

                return;
            }

            string path = AndroidPoserSceneFile.SavePath(name, extension);

            if (!files.FileExists(path))
            {
                WriteScene(path, false);
            }
            else
            {
                var replace = new ConfirmationDialog
                {
                    Title = "Replace scene?",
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
        if (dialog.FileMode == FileDialog.FileModeEnum.OpenDir)
        {
            dialog.DirSelected += SelectDirectory;
            dialog.PopupCenteredRatio(.7f);
        }
        else
        {
            CharacterCardBrowser.ShowFileDialog(dialog, path => TryFileAction(selected, path));
        }

        void SelectDirectory(string folder)
        {
            dialog.QueueFree();
            TryFileAction(selected, folder);
        }
    }

    private FileDialog CreateFileDialog(string caption, string[] filters, FileDialog.FileModeEnum mode)
    {
        EndInteraction();

        return CharacterCardBrowser.CreateFileDialog(this, caption, filters, mode);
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