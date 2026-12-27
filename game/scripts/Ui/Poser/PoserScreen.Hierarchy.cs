using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Rendering.Poser.Objects;
using AAReborn.Ui.Editors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly List<SceneEdit> _history = [];
    private string _hierarchyQuery = "";
    private int _savedStep;
    private SceneEntry? _selected;
    private bool _selecting;
    private int _step;
    private PoserItem CurrentItem => Inspected!.Item;

    private void FilterHierarchy(string search)
    {
        _hierarchyQuery = search.Trim();

        for (TreeItem? row = _treeRoot.GetFirstChild(); row is not null; row = row.GetNext())
            FilterBranch(row);

        if (_selected is { Row.Visible: false })
            Select(null);
    }

    private bool FilterBranch(TreeItem row)
    {
        var childMatches = false;

        for (TreeItem? child = row.GetFirstChild(); child is not null; child = child.GetNext())
            childMatches |= FilterBranch(child);

        SceneEntry entry = _scene.Items[RowId(row)];
        bool expand = _hierarchyQuery.Length != 0 && childMatches;

        if (expand && row.Collapsed)
        {
            entry.ExpandedForSearch = true;
            row.Collapsed = false;
        }
        else if (!expand && entry.ExpandedForSearch)
        {
            entry.ExpandedForSearch = false;
            row.Collapsed = true;
        }

        row.Visible = childMatches || entry.Item.Name.Contains(_hierarchyQuery, StringComparison.OrdinalIgnoreCase);

        return row.Visible;
    }

    private void RefreshFilteredHierarchy()
    {
        if (_hierarchyQuery.Length != 0)
            FilterHierarchy(_hierarchyQuery);
    }

    private void AddItem(PoserItem item, Node3D? visual = null)
    {
        if (item.ParentId != Guid.Empty && !_scene.Items.ContainsKey(item.ParentId))
        {
            visual?.Free();
            Notice("The parent was removed before the item could be added.");

            return;
        }

        SceneEntry entry = Insert(item, -1, visual);

        if (entry.Error.Length != 0)
        {
            Remove(entry);

            throw new InvalidDataException(entry.Error);
        }

        Record(new SceneEdit(entry.Index, null, item));

        if (item.Kind == PoserItemKind.Character)
            RefreshCharacterRelativeCamera();

        RefreshFilteredHierarchy();
        Select(entry);
    }

    private SceneEntry Insert(PoserItem item, int index, Node3D? visual = null)
    {
        SceneEntry? parent = item.ParentId == Guid.Empty ? null : _scene.Items[item.ParentId];
        TreeItem row = _tree.CreateItem(parent?.Row ?? _treeRoot, index);
        row.SetMetadata(0, item.Id.ToString());

        row.SetIcon(0, EditorIcons.Get(item.Kind switch
        {
            PoserItemKind.Object => "object",
            PoserItemKind.Character => "Body",
            PoserItemKind.Light => "light",
            PoserItemKind.Camera => "photo",
            PoserItemKind.Group => "load",
            _ => throw new InvalidDataException("Unknown scene item.")
        }));

        row.SetIconMaxWidth(0, 16);
        row.SetTextOverrunBehavior(0, TextServer.OverrunBehavior.TrimEllipsis);
        row.AddButton(0, EditorIcons.Get(item.Hidden ? "eye-off" : "eye"));

        var entry = new SceneEntry(item, _scene.AddPivot(parent, item), row);
        _scene.Track(entry, parent, index);

        if (item.Kind == PoserItemKind.Light && item.LightKind == PoserLightKind.Environment)
            _ambientDirty = true;

        _scene.InstallVisual(entry, visual);
        ApplyTransform(entry);

        if (_scene.PropsActive)
            _scene.SetupProp(entry);

        UpdateRow(entry);

        return entry;
    }

    private static void UpdateRow(SceneEntry entry)
    {
        entry.Row.SetText(0, entry.Item.Name);
        entry.Row.SetTooltipText(0, entry.Error.Length == 0 ? entry.Item.Kind.ToString() : entry.Error);
        UpdateRowVisibility(entry);
    }

    private static void UpdateRowVisibility(SceneEntry entry)
    {
        bool visible = entry.Pivot.IsVisibleInTree();
        string action = entry.Item.Hidden ? "Show" : "Hide";
        var tooltip = $"{action} {entry.Item.Name}";

        if (entry.Pivot.GetParentNode3D() is { } parent && !parent.IsVisibleInTree())
            tooltip += " (parent hidden)";

        entry.Row.SetButton(0, 0, EditorIcons.Get(entry.Item.Hidden ? "eye-off" : "eye"));
        entry.Row.SetButtonTooltipText(0, 0, tooltip);
        entry.Row.SetButtonDescription(0, 0, tooltip);
        entry.Row.SetButtonColor(0, 0, new Color(1, 1, 1, visible ? 0.85f : 0.55f));

        if (entry.Error.Length != 0)
            entry.Row.SetCustomColor(0, Colors.SandyBrown);
        else if (!visible)
            entry.Row.SetCustomColor(0, new Color("aba9a5"));
        else
            entry.Row.ClearCustomColor(0);
    }

    private void ToggleRowVisibility(TreeItem row, long column, long id, long mouseButton)
    {
        if (mouseButton != (long)MouseButton.Left)
            return;

        PoserItem item = _scene.Items[RowId(row)].Item;

        EditItem(item with
        {
            Hidden = !item.Hidden
        });
    }

    private void TreeSelection()
    {
        if (!_selecting && _tree.GetSelected() is { } row && Guid.TryParse(row.GetMetadata(0).AsString(), out Guid id))
            Select(_scene.Items[id]);
    }

    private void Select(SceneEntry? entry)
    {
        FinishDrag();

        if (entry is { Row.Visible: false })
            ClearHierarchySearch();

        _selected = entry;
        _selecting = true;

        if (entry is null)
        {
            _tree.DeselectAll();
        }
        else
        {
            entry.Row.GetParent().UncollapseTree();
            entry.Row.Select(0);
        }

        _selecting = false;
        RefreshInspector();
        PresentGizmo();
    }

    private void ClearHierarchySearch()
    {
        if (_search.Text.Length == 0 && _hierarchyQuery.Length == 0)
            return;

        _search.Clear();

        if (_hierarchyQuery.Length != 0)
            FilterHierarchy("");
    }

    private void RemoveForHistory(SceneEdit edit, SceneEntry branch)
    {
        PoserPerformance? remaining = _performance;
        edit.RemovedPerformance = null;

        if (remaining is { } performance)
        {
            remaining = branch.WithoutBranch(performance, _scene.Items);

            if (remaining != performance)
                edit.RemovedPerformance = performance;
        }

        edit.RemovedRoot = branch.Item;
        edit.Descendants = branch.Children.IsEmpty ? null : branch.Snapshot(branch.Children.Length);
        int previousCharacterCount = _scene.Characters.Count;
        Remove(branch);

        if (edit.RemovedPerformance is not null)
        {
            ApplyPerformance(remaining!.HasTracks ? remaining : null);
        }
        else if (_scene.Characters.Count != previousCharacterCount)
        {
            RefreshCharacterRelativeCamera();

            RefreshInspector();
        }

        RefreshFilteredHierarchy();
    }

    private void Remove(SceneEntry entry)
    {
        _ambientDirty = true;
        _previewPending = true;

        if (entry.Contains(_selected))
            Select(null);

        foreach (SceneEntry child in entry.Descendants())
            _scene.Forget(child);

        entry.Parent.Remove(entry);
        _scene.Forget(entry);

        if (_pins.Count != 0)
            RefreshInspector();

        entry.Row.Free();
        PoserStage<SceneEntry>.ReleasePivot(entry);
    }

    private void RemoveSelected()
    {
        if (_selected is { } entry)
            RemoveBranch(entry);
    }

    private void RemoveFromMenu()
    {
        CloseHierarchyMenu();

        if (_scene.Items.TryGetValue(_menuParent, out SceneEntry? entry))
            RemoveBranch(entry);
    }

    private void RemoveBranch(SceneEntry entry)
    {
        var edit = new SceneEdit(entry.Index, entry.Item, null);
        Record(edit);
        RemoveForHistory(edit, entry);
    }

    private void DuplicateFromMenu()
    {
        CloseHierarchyMenu();

        if (!_scene.Items.TryGetValue(_menuParent, out SceneEntry? source))
            return;

        PoserItem copy = source.Item with
        {
            Id = Guid.NewGuid(),
            Name = source.Item.Name + " copy"
        };

        var edit = new SceneEdit(source.Index + 1, null, copy)
        {
            Descendants = source.CopyChildren(copy.Id)
        };

        Record(edit);
        RestoreEdit(edit, copy);
    }

    private static void ApplyTransform(SceneEntry entry)
    {
        entry.Pivot.Transform = entry.Item.LocalTransform;
    }

    private void UpdateEntry(SceneEntry entry, PoserItem item, Node3D? replacement = null, bool refreshHierarchy = true)
    {
        PoserItem previous = entry.Item;
        entry.Item = item;

        bool boneChanged = previous.ParentBone != item.ParentBone;

        if (item.ParentId != previous.ParentId || boneChanged)
            _scene.ReparentPivot(entry, _scene.Items.GetValueOrDefault(item.ParentId));

        bool replace = replacement is not null || previous.Source != item.Source || previous.HostSource != item.HostSource || previous.LightKind != item.LightKind || previous.RequiresWardrobeChange(item);
        PoserObjectParts.Change partChange = _scene.UpdateVisual(entry, previous, replace, replacement);
        bool moved = item.Position != previous.Position || item.Rotation != previous.Rotation || item.Scale != previous.Scale || item.Shear != previous.Shear || item.ParentId != previous.ParentId || boneChanged;

        if (moved)
            ApplyTransform(entry);

        bool visibilityChanged = previous.Hidden != item.Hidden || previous.ParentId != item.ParentId;

        if (visibilityChanged || (item.Kind == PoserItemKind.Light && (previous.LightKind == PoserLightKind.Environment || item.LightKind == PoserLightKind.Environment)))
            _ambientDirty = true;

        if (previous.Hidden != item.Hidden)
            entry.Pivot.Visible = !item.Hidden;

        if (!replace && entry.Player is { } propPlayer && (boneChanged || (partChange & PoserObjectParts.Change.Transform) != 0))
        {
            propPlayer.Release(boneChanged);
            propPlayer.Bind(_playback.Sources, Notice);
            _playback.Resample(propPlayer, _frame >= _lastFrame);
        }

        if (moved || visibilityChanged || previous.AnimatedCollision != item.AnimatedCollision || (replace && item.Kind == PoserItemKind.Object))
            _scene.RebuildPropBranch(entry);
        else if (partChange != PoserObjectParts.Change.None && _scene.PropsActive)
            RefreshPartCollision(entry, partChange);

        if ((partChange != PoserObjectParts.Change.None || boneChanged) && !replace && _scene.PendingPartCollision != entry)
        {
            _motionCamera.Clearance.Frame = double.NaN;
            RefreshPerformanceCamera();
        }
        else if (moved || visibilityChanged || replace || previous.Pose.Face != item.Pose.Face)
        {
            RefreshPerformanceBranch(entry, previous, replace);
        }

        if (visibilityChanged || replace || item.Name != previous.Name)
            UpdateRow(entry);

        if (refreshHierarchy && (previous.ParentId != item.ParentId || previous.Name != item.Name))
            RefreshFilteredHierarchy();

        if (visibilityChanged && !entry.Children.IsEmpty)
            foreach (SceneEntry child in entry.Descendants())
                UpdateRowVisibility(child);

        if (_selected == entry || visibilityChanged)
        {
            UpdatePreview();
            PresentGizmo();
        }
    }

    private void EditItem(PoserItem item)
    {
        SceneEntry entry = _scene.Items[item.Id];

        if (entry.Item == item)
        {
            if (entry.Player is not null && !entry.Pivot.Transform.IsEqualApprox(item.LocalTransform))
            {
                ApplyTransform(entry);
                PresentGizmo();
            }

            return;
        }

        Record(new SceneEdit(entry.Index, entry.Item, item));
        UpdateEntry(entry, item);
    }

    private void Record(SceneEdit edit)
    {
        if (_gestureStep >= 0 && _step > _gestureStep && _step == _history.Count && _step != _savedStep)
        {
            if (edit is EnvironmentEdit sky && _history[^1] is EnvironmentEdit firstSky)
            {
                _history[^1] = firstSky with
                {
                    NextSky = sky.NextSky
                };

                return;
            }

            if (edit is not MovedBranchEdit && edit.Before is not null && edit.After is not null && edit.Before.ParentId == edit.After.ParentId && _history[^1] is not MovedBranchEdit and { Before: { } first, After: { } last } && first.ParentId == last.ParentId && last.Id == edit.Before.Id)
            {
                _history[^1] = _history[^1] with
                {
                    After = edit.After
                };

                return;
            }
        }

        if (_history.Count > _step)
        {
            _history.RemoveRange(_step, _history.Count - _step);

            if (_savedStep > _step)
                _savedStep = -1;
        }

        _history.Add(edit);
        _step++;
        RefreshHistory();
    }

    private void Undo()
    {
        FinishDrag();

        if (_step != 0)
        {
            SceneEdit edit = _history[--_step];

            if (edit is StillEdit still)
            {
                if (_previewing)
                    _frame = still.Frame;

                ApplyPerformance(still.Previous, stills: [still.Before!]);
            }
            else if (edit is PerformanceEdit performance)
            {
                ApplyPerformance(performance.Previous);
            }
            else if (edit is EnvironmentEdit sky)
            {
                RestoreEnvironment(sky.PreviousSky);
            }
            else
            {
                RestoreEdit(edit, edit.Before, true);
            }
        }
    }

    private void Redo()
    {
        FinishDrag();

        if (_step < _history.Count)
        {
            SceneEdit edit = _history[_step++];

            if (edit is StillEdit still)
                ApplyPerformance(still.Next, stills: [still.After!]);
            else if (edit is PerformanceEdit performance)
                ApplyPerformance(performance.Next);
            else if (edit is EnvironmentEdit sky)
                RestoreEnvironment(sky.NextSky);
            else
                RestoreEdit(edit, edit.After);
        }
    }

    private void RestoreEdit(SceneEdit edit, PoserItem? state, bool undo = false)
    {
        if (edit is ImportedOutfitEdit import)
        {
            if (undo)
                _scene.Outfits.RemoveAt(import.Current.CustomSlot);
            else
                _scene.Outfits.Add(import.Preset);
        }

        if (edit is AauSceneEdit scene)
        {
            RestoreAauScene(scene, undo);
        }
        else if (edit is PageEdit page)
        {
            ApplyPageEdit(page, undo);
        }
        else if (edit is DissolvedGroupEdit group)
        {
            ApplyDissolve(group, undo);
        }
        else if (state is null)
        {
            RemoveForHistory(edit, _scene.Items[(edit.Before ?? edit.After)!.Id]);
        }
        else if (_scene.Items.TryGetValue(state.Id, out SceneEntry? entry))
        {
            if (edit is MovedBranchEdit moved)
            {
                ApplyBranchMove(entry, _scene.Items.GetValueOrDefault(state.ParentId), state, undo ? moved.Index : moved.NextIndex);
                RefreshFilteredHierarchy();
            }
            else
            {
                UpdateEntry(entry, state);
            }

            Select(entry);
        }
        else
        {
            int previousCharacterCount = _scene.Characters.Count;
            SceneEntry restored = Insert(edit.RemovedRoot ?? state, edit.Index);

            if (edit.Descendants is not null)
                foreach (PoserItem child in edit.Descendants)
                    Insert(child, -1);

            if (edit.RemovedPerformance is not null)
                ApplyPerformance(edit.RemovedPerformance);
            else if (_scene.Characters.Count != previousCharacterCount)
                RefreshCharacterRelativeCamera();

            RefreshFilteredHierarchy();
            Select(restored);
        }

        RefreshHistory();
    }

    private void RefreshHistory()
    {
        _editMenu.SetItemDisabled((int)EditAction.Undo, _step == 0);
        _editMenu.SetItemDisabled((int)EditAction.Redo, _step == _history.Count);
    }

    private sealed class SceneEntry(PoserItem item, Node3D pivot, TreeItem row) : PoserInstance(item, pivot)
    {
        internal readonly TreeItem Row = row;
        internal bool ExpandedForSearch;
    }

    private record SceneEdit(int Index, PoserItem? Before, PoserItem? After)
    {
        internal List<PoserItem>? Descendants { get; set; }
        internal PoserItem? RemovedRoot { get; set; }
        internal PoserPerformance? RemovedPerformance { get; set; }
    }

    private sealed record EnvironmentEdit(PoserEnvironment PreviousSky, PoserEnvironment NextSky) : SceneEdit(-1, null, null);
}