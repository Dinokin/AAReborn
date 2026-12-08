using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private sealed class SceneEntry(PoserItem item, Node3D pivot, TreeItem row)
    {
        internal PoserItem Item = item;
        internal readonly Node3D Pivot = pivot;
        internal readonly TreeItem Row = row;
        internal Node3D? Visual;
        internal PhysicsBody3D? PropBody;
        internal string Error = "";
        internal bool ExpandedForSearch;
        internal double BuildupRemainder;
    }

    private record SceneEdit(int Index, PoserItem? Before, PoserItem? After)
    {
        internal List<PoserItem>? Descendants { get; set; }
        internal PoserItem? RemovedRoot { get; set; }
        internal PoserPerformance? RemovedPerformance { get; set; }
        internal List<WeatherLink>? UnlinkedWeather { get; set; }
    }
    private sealed record EnvironmentEdit(PoserEnvironment PreviousSky, PoserEnvironment NextSky) : SceneEdit(-1, null, null);
    private readonly Dictionary<Guid, SceneEntry> _byId = [];
    private readonly List<SceneEntry> _sceneCharacters = [];
    private readonly List<SceneEdit> _history = [];
    private int _step;
    private int _savedStep;
    private SceneEntry? _selected;
    private bool _selecting;
    private string _hierarchyQuery = "";
    private PoserItem CurrentItem => _selected!.Item;

    private Node3D? VisualFor(Guid id)
    {
        return _byId.GetValueOrDefault(id)?.Visual;
    }

    private void FilterHierarchy(string search)
    {
        _hierarchyQuery = search.Trim();
        for (var row = _treeRoot.GetFirstChild(); row is not null; row = row.GetNext())
            FilterBranch(row);
        if (_selected is { Row.Visible: false })
            Select(null);
    }

    private bool FilterBranch(TreeItem row)
    {
        bool childMatches = false;
        for (var child = row.GetFirstChild(); child is not null; child = child.GetNext())
            childMatches |= FilterBranch(child);

        var entry = _byId[RowId(row)];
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
        if (item.ParentId != Guid.Empty && !_byId.ContainsKey(item.ParentId))
        {
            visual?.Free();
            Notice("The parent was removed before the item could be added.");
            return;
        }
        var entry = Insert(item, -1, visual);
        if (entry.Error.Length != 0)
        {
            Remove(entry);
            throw new InvalidDataException(entry.Error);
        }
        Record(new(entry.Row.GetIndex(), null, item));
        if (item.Kind == PoserItemKind.Character)
            RefreshCharacterRelativeCamera();
        RefreshFilteredHierarchy();
        Select(entry);
    }

    private SceneEntry Insert(PoserItem item, int index, Node3D? visual = null)
    {
        var parent = item.ParentId == Guid.Empty ? null : _byId[item.ParentId];
        var row = _tree.CreateItem(parent?.Row ?? _treeRoot, index);
        row.SetMetadata(0, item.Id.ToString());
        row.SetIcon(0, CreatorIcons.Get(item.Kind switch
        {
            PoserItemKind.Object => "object",
            PoserItemKind.Character => "Body",
            PoserItemKind.Light => "light",
            PoserItemKind.Camera => "photo",
            PoserItemKind.Effect => "light",
            PoserItemKind.Surface => "object",
            PoserItemKind.Haze => "light",
            PoserItemKind.Group => "load",
            _ => throw new InvalidDataException("Unknown scene item.")
        }));
        row.SetIconMaxWidth(0, 16);
        row.SetTextOverrunBehavior(0, TextServer.OverrunBehavior.TrimEllipsis);
        row.AddButton(0, CreatorIcons.Get(item.Hidden ? "eye-off" : "eye"));
        var pivot = new Node3D { Visible = !item.Hidden };
        ((Node?)parent?.Pivot ?? _stage).AddChild(pivot);
        var entry = new SceneEntry(item, pivot, row);
        _byId.Add(item.Id, entry);
        if (item.Kind == PoserItemKind.Character)
            _sceneCharacters.Add(entry);
        if (item.Kind == PoserItemKind.Haze || item.Kind == PoserItemKind.Light && item.LightKind == PoserLightKind.Environment)
            _ambientDirty = true;
        InstallVisual(entry, visual);
        if (entry.Visual is PoserSurfaceVisual surface)
            _surfaces.Add(surface);
        if (item.Effect is { } weather && weather.SurfaceTarget != Guid.Empty)
            _linkedWeather.Add(entry);
        ApplyTransform(entry);
        if (_propsActive)
            SetupProp(entry);
        UpdateRow(entry);

        return entry;
    }

    private void InstallVisual(SceneEntry entry, Node3D? visual, bool reuseCard = false)
    {
        var previousActor = entry.Visual as PoserCharacter;
        if (entry.Visual is { } old)
        {
            entry.Pivot.RemoveChild(old);
            old.QueueFree();
        }
        entry.Visual = null;
        entry.Error = "";
        try
        {
            entry.Visual = visual ?? entry.Item.Kind switch
            {
                PoserItemKind.Object => PoserObjectLoader.Load(entry.Item.Source, entry.Item.HostSource),
                PoserItemKind.Character => BuildCharacter(entry.Item, reuseCard ? previousActor?.Document : null, previousActor?.MotionRig is not null),
                PoserItemKind.Camera => CameraMarker(entry.Item),
                PoserItemKind.Light => LightVisual(entry.Item),
                PoserItemKind.Effect => CreateEffectVisual(entry.Item.Effect!),
                PoserItemKind.Surface => CreateSurface(entry.Item.Surface!),
                PoserItemKind.Group => null,
                PoserItemKind.Haze => ForwardPlus ? new FogVolume { Size = Vector3.One, Shape = RenderingServer.FogVolumeShape.Box, Material = new FogMaterial { Density = entry.Item.HazeDensity } } : null,
                _ => throw new InvalidDataException("Unknown scene item.")
            };
            if (entry.Visual is null)
                return;
            entry.Pivot.AddChild(entry.Visual);
            if (entry.Visual is PoserCharacter actor)
            {
                entry.Item = actor.ResolveAppearance(entry.Item);
                if (previousActor is not null && actor.Rig.FindBone(previousActor.SelectedJoint) >= 0)
                {
                    actor.SelectedJoint = previousActor.SelectedJoint;
                    actor.JointTool = previousActor.JointTool;
                    actor.MirrorJoints = previousActor.MirrorJoints;
                }
                ApplyCharacter(actor, entry.Item);
            }
        }
        catch (Exception error) when (IsFileError(error))
        {
            if (entry.Visual is { } failed)
            {
                entry.Pivot.RemoveChild(failed);
                failed.QueueFree();
                entry.Visual = null;
            }
            entry.Error = error.Message;
        }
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
        string tooltip = $"{action} {entry.Item.Name}";
        if (entry.Pivot.GetParentNode3D() is { } parent && !parent.IsVisibleInTree())
            tooltip += " (parent hidden)";
        entry.Row.SetButton(0, 0, CreatorIcons.Get(entry.Item.Hidden ? "eye-off" : "eye"));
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

        var item = _byId[RowId(row)].Item;
        EditItem(item with { Hidden = !item.Hidden });
    }

    private void TreeSelection()
    {
        if (!_selecting && _tree.GetSelected() is { } row && Guid.TryParse(row.GetMetadata(0).AsString(), out var id))
            Select(_byId[id]);
    }

    private void Select(SceneEntry? entry, InspectorPanel panel = InspectorPanel.Selection)
    {
        FinishDrag();
        if (entry is { Row.Visible: false })
            ClearHierarchySearch();
        _selected = entry;
        _inspectorPanel = panel;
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

    private void Remove(SceneEntry entry)
    {
        _ambientDirty = true;
        _previewPending = true;
        if (_selected == entry || (_selected is not null && entry.Pivot.IsAncestorOf(_selected.Pivot)))
            Select(null);
        foreach (var row in DescendantRows(entry.Row))
            ForgetItem(_byId[RowId(row)]);
        ForgetItem(entry);
        entry.Row.Free();
        entry.Pivot.GetParent().RemoveChild(entry.Pivot);
        entry.Pivot.QueueFree();
        if (_animatePreview)
            UpdatePreview();
    }

    private void RemoveSelected()
    {
        if (_selected is { } entry)
            RemoveBranch(entry);
    }

    private void RemoveFromMenu()
    {
        CloseHierarchyMenu();
        if (_byId.TryGetValue(_menuParent, out var entry))
            RemoveBranch(entry);
    }

    private void RemoveBranch(SceneEntry entry)
    {
        var edit = new SceneEdit(entry.Row.GetIndex(), entry.Item, null);
        Record(edit);
        RemoveForHistory(edit, entry);
    }

    private void DuplicateFromMenu()
    {
        CloseHierarchyMenu();
        if (!_byId.TryGetValue(_menuParent, out var source))
            return;

        var copy = SnapshotItem(source) with { Id = Guid.NewGuid(), Name = source.Item.Name + " copy" };
        List<PoserItem>? children = null;
        if (source.Row.GetFirstChild() is not null)
        {
            children = SnapshotChildren(source.Row);
            var ids = new Dictionary<Guid, Guid>(children.Count + 1) { [source.Item.Id] = copy.Id };
            foreach (var child in children)
                ids.Add(child.Id, Guid.NewGuid());
            copy = RemapSurfaceTarget(copy, ids);
            for (int index = 0; index < children.Count; index++)
            {
                var child = children[index];
                children[index] = RemapSurfaceTarget(child with { Id = ids[child.Id], ParentId = ids[child.ParentId] }, ids);
            }
        }
        var edit = new SceneEdit(source.Row.GetIndex() + 1, null, copy) { Descendants = children };
        Record(edit);
        RestoreEdit(edit, copy);
    }

    private static void ApplyTransform(SceneEntry entry)
    {
        entry.Pivot.Transform = entry.Item.LocalTransform;
    }

    private void UpdateEntry(SceneEntry entry, PoserItem item, Node3D? replacement = null, bool refreshHierarchy = true)
    {
        var previous = entry.Item;
        entry.Item = item;
        bool replace = replacement is not null || (entry.Visual is PoserCharacter { MotionRig: not null } && previous.Pose.Face != item.Pose.Face) || previous.Source != item.Source || previous.HostSource != item.HostSource || previous.LightKind != item.LightKind || previous.StyleIndex != item.StyleIndex || previous.Outfit != item.Outfit || previous.Clothing != item.Clothing;
        if (replace)
            InstallVisual(entry, replacement, previous.Source == item.Source);
        else if (item.Kind == PoserItemKind.Character && previous.Pose != item.Pose && entry.Visual is not null)
            ApplyCharacter(entry.Visual, item);
        else if (entry.Visual is PoserEffectVisual effect && item.Effect != previous.Effect)
        {
            effect.Apply(item.Effect!);
            if (previous.Effect!.SurfaceTarget != item.Effect!.SurfaceTarget)
            {
                entry.BuildupRemainder = 0;
                if (item.Effect.SurfaceTarget == Guid.Empty)
                    _linkedWeather.Remove(entry);
                else
                    _linkedWeather.Add(entry);
            }
        }
        else if (entry.Visual is FogVolume { Material: FogMaterial haze } && item.HazeDensity != previous.HazeDensity)
        {
            haze.Density = item.HazeDensity;
            _ambientDirty = true;
        }
        else if (entry.Visual is PoserSurfaceVisual surface && item.Surface != previous.Surface)
        {
            surface.Apply(item.Surface!);
        }
        else if (entry.Visual is Light3D light)
        {
            if (previous.CastShadows != item.CastShadows)
                light.ShadowEnabled = item.CastShadows && GameSettings.ShadowsEnabled;
            if (previous.Intensity != item.Intensity || previous.LightColor != item.LightColor || previous.LightRange != item.LightRange)
                ApplyLight(light, item);
            if (light is SpotLight3D spot && item.Fov != previous.Fov)
                ApplyCone(spot, item.Fov);
        }
        else if (item.Kind == PoserItemKind.Camera && (item.Fov != previous.Fov || previous.Output != item.Output) && entry.Visual is MeshInstance3D marker)
            marker.Mesh = Frustum(item);

        bool moved = item.Position != previous.Position || item.Rotation != previous.Rotation || item.Scale != previous.Scale || item.Shear != previous.Shear || item.ParentId != previous.ParentId;
        if (moved)
            ApplyTransform(entry);
        bool visibilityChanged = previous.Hidden != item.Hidden || previous.ParentId != item.ParentId;
        if (visibilityChanged || item.Kind == PoserItemKind.Light && (previous.LightKind == PoserLightKind.Environment || item.LightKind == PoserLightKind.Environment))
            _ambientDirty = true;
        if (previous.Hidden != item.Hidden)
            entry.Pivot.Visible = !item.Hidden;
        if (moved || visibilityChanged || item.Movable != previous.Movable || replace && item.Kind == PoserItemKind.Object)
            RebuildPropBranch(entry);
        if (moved || visibilityChanged || replace)
            RefreshPerformanceBranch(entry, previous, replace);
        if (visibilityChanged || replace || item.Name != previous.Name)
            UpdateRow(entry);
        if (refreshHierarchy && (previous.ParentId != item.ParentId || previous.Name != item.Name))
            RefreshFilteredHierarchy();
        if (visibilityChanged && entry.Row.GetFirstChild() is not null)
            foreach (var child in DescendantRows(entry.Row))
                UpdateRowVisibility(_byId[RowId(child)]);
        if (_selected == entry || visibilityChanged)
        {
            UpdatePreview();
            PresentGizmo();
        }
    }

    private void EditItem(PoserItem item)
    {
        var entry = _byId[item.Id];
        if (entry.Item == item)
            return;

        Record(new(entry.Row.GetIndex(), entry.Item, item));
        UpdateEntry(entry, item);
    }

    private void Record(SceneEdit edit)
    {
        if (_gestureStep >= 0 && _step > _gestureStep && _step == _history.Count && _step != _savedStep)
        {
            if (edit is EnvironmentEdit sky && _history[^1] is EnvironmentEdit firstSky)
            {
                _history[^1] = firstSky with { NextSky = sky.NextSky };
                return;
            }
            if (edit is not MovedBranchEdit && edit.Before is not null && edit.After is not null && edit.Before.ParentId == edit.After.ParentId &&
                _history[^1] is not MovedBranchEdit and { Before: { } first, After: { } last } && first.ParentId == last.ParentId && last.Id == edit.Before.Id)
            {
                _history[^1] = _history[^1] with { After = edit.After };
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
            var edit = _history[--_step];
            if (edit is PerformanceEdit performance)
                ApplyPerformance(performance.Previous);
            else if (edit is EnvironmentEdit sky)
                RestoreEnvironment(sky.PreviousSky);
            else if (edit is CreatedSurfaceEdit surface)
                RestoreCreatedSurface(surface, false);
            else
                RestoreEdit(edit, edit.Before, undo: true);
        }
    }

    private void Redo()
    {
        FinishDrag();
        if (_step < _history.Count)
        {
            var edit = _history[_step++];
            if (edit is PerformanceEdit performance)
                ApplyPerformance(performance.Next);
            else if (edit is EnvironmentEdit sky)
                RestoreEnvironment(sky.NextSky);
            else if (edit is CreatedSurfaceEdit surface)
                RestoreCreatedSurface(surface, true);
            else
                RestoreEdit(edit, edit.After);
        }
    }

    private void RestoreEdit(SceneEdit edit, PoserItem? state, bool undo = false)
    {
        if (edit is DissolvedGroupEdit group)
        {
            ApplyDissolve(group, undo);
        }
        else if (state is null)
        {
            RemoveForHistory(edit, _byId[(edit.Before ?? edit.After)!.Id]);
        }
        else if (_byId.TryGetValue(state.Id, out var entry))
        {
            if (edit is MovedBranchEdit moved)
            {
                ApplyBranchMove(entry, _byId.GetValueOrDefault(state.ParentId), state, undo ? moved.Index : moved.NextIndex);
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
            int previousCharacterCount = _sceneCharacters.Count;
            var restored = Insert(edit.RemovedRoot ?? state, edit.Index);
            if (edit.Descendants is not null)
                foreach (var child in edit.Descendants)
                    Insert(child, -1);
            RestoreWeatherLinks(edit.UnlinkedWeather);
            if (edit.RemovedPerformance is not null)
                ApplyPerformance(edit.RemovedPerformance);
            else if (_sceneCharacters.Count != previousCharacterCount)
                RefreshCharacterRelativeCamera();
            RefreshFilteredHierarchy();
            Select(restored);
        }
        RefreshHistory();
    }

    private void RefreshHistory()
    {
        _undo.Disabled = _step == 0;
        _redo.Disabled = _step == _history.Count;
    }
}
