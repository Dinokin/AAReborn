using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly Dictionary<Guid, SceneEntry> _byId = [];
    private readonly List<SceneEdit> _history = [];
    private readonly List<SceneEntry> _sceneCharacters = [];

    private readonly Dictionary<Node, SceneEntry> _visualOwners = [];
    private string _hierarchyQuery = "";
    private int _savedStep;
    private SceneEntry? _selected;
    private bool _selecting;
    private int _step;
    private PoserItem CurrentItem => _selected!.Item;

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

        SceneEntry entry = _byId[RowId(row)];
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

        SceneEntry entry = Insert(item, -1, visual);

        if (entry.Error.Length != 0)
        {
            Remove(entry);

            throw new InvalidDataException(entry.Error);
        }

        Record(new SceneEdit(entry.Row.GetIndex(), null, item));

        if (item.Kind == PoserItemKind.Character)
            RefreshCharacterRelativeCamera();

        RefreshFilteredHierarchy();
        Select(entry);
    }

    private SceneEntry Insert(PoserItem item, int index, Node3D? visual = null)
    {
        SceneEntry? parent = item.ParentId == Guid.Empty ? null : _byId[item.ParentId];
        TreeItem row = _tree.CreateItem(parent?.Row ?? _treeRoot, index);
        row.SetMetadata(0, item.Id.ToString());

        row.SetIcon(0, CreatorIcons.Get(item.Kind switch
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
        row.AddButton(0, CreatorIcons.Get(item.Hidden ? "eye-off" : "eye"));

        var pivot = new Node3D
        {
            Visible = !item.Hidden
        };

        ((Node?)parent?.Pivot ?? _stage).AddChild(pivot);
        var entry = new SceneEntry(item, pivot, row);
        _byId.Add(item.Id, entry);

        if (item.Kind == PoserItemKind.Character)
            _sceneCharacters.Add(entry);

        if (item.Kind == PoserItemKind.Light && item.LightKind == PoserLightKind.Environment)
            _ambientDirty = true;

        InstallVisual(entry, visual);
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
            _visualOwners.Remove(old);
            entry.Pivot.RemoveChild(old);
            old.QueueFree();
        }

        entry.Visual = null;

        if (entry.Item.Kind == PoserItemKind.Light)
            entry.PreviewOptics = null;

        entry.Error = "";

        try
        {
            entry.Visual = visual ??
                entry.Item.Kind switch
                {
                    PoserItemKind.Object => PoserObjectLoader.Load(entry.Item.Source, entry.Item.HostSource),
                    PoserItemKind.Character => BuildCharacter(entry.Item, reuseCard ? previousActor?.Document : null, previousActor?.MotionRig is not null),
                    PoserItemKind.Camera => CameraMarker(entry.Item),
                    PoserItemKind.Light => LightVisual(entry.Item),
                    PoserItemKind.Group => null,
                    _ => throw new InvalidDataException("Unknown scene item.")
                };

            if (entry.Visual is null)
                return;

            entry.Pivot.AddChild(entry.Visual);
            _visualOwners.Add(entry.Visual, entry);

            if (!_propsActive && entry.Item.Kind == PoserItemKind.Object)
                PoserObjectPhysics.UseVisual(entry.Visual, true);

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
                _visualOwners.Remove(failed);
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
        var tooltip = $"{action} {entry.Item.Name}";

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

        PoserItem item = _byId[RowId(row)].Item;

        EditItem(item with
        {
            Hidden = !item.Hidden
        });
    }

    private void TreeSelection()
    {
        if (!_selecting && _tree.GetSelected() is { } row && Guid.TryParse(row.GetMetadata(0).AsString(), out Guid id))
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

    private void ForgetItem(SceneEntry entry)
    {
        RemoveProp(entry);

        if (entry.Item.Kind == PoserItemKind.Character)
            _sceneCharacters.Remove(entry);

        if (entry.Visual is { } visual)
            _visualOwners.Remove(visual);

        _byId.Remove(entry.Item.Id);
    }

    private void RemoveForHistory(SceneEdit edit, SceneEntry branch)
    {
        PoserPerformance? remaining = _performance;
        edit.RemovedPerformance = null;

        if (remaining is { } performance)
        {
            foreach (Guid actor in performance.Performers.Keys)
            {
                SceneEntry performer = _byId[actor];

                if (performer == branch || branch.Pivot.IsAncestorOf(performer.Pivot))
                    remaining = remaining with
                    {
                        Performers = remaining.Performers.Remove(actor)
                    };
            }

            foreach ((Guid id, SequenceRole role) in performance.Sequence.Roles)
            {
                if (_byId.TryGetValue(role.Target, out SceneEntry? target) && (target == branch || branch.Pivot.IsAncestorOf(target.Pivot)))
                {
                    PoserSequence sequence = remaining.Sequence;

                    SequenceRole inactive = role with
                    {
                        Target = Guid.Empty,
                        Pending = performance.Performers.GetValueOrDefault(role.Target) ?? role.Pending
                    };

                    remaining = remaining with
                    {
                        Sequence = sequence with
                        {
                            Roles = sequence.Roles.SetItem(id, inactive)
                        }
                    };
                }
            }

            if (remaining != performance)
                edit.RemovedPerformance = performance;
        }

        edit.RemovedRoot = branch.Item;
        edit.Descendants = branch.Row.GetFirstChild() is null ? null : SnapshotChildren(branch.Row);
        int previousCharacterCount = _sceneCharacters.Count;
        Remove(branch);

        if (edit.RemovedPerformance is not null)
        {
            ApplyPerformance(remaining!.HasTracks ? remaining : null);
        }
        else if (_sceneCharacters.Count != previousCharacterCount)
        {
            RefreshCharacterRelativeCamera();

            if (_inspectorPanel == InspectorPanel.MmdPlayer)
                RefreshInspector();
        }

        RefreshFilteredHierarchy();
    }

    private void Remove(SceneEntry entry)
    {
        _ambientDirty = true;
        _previewPending = true;

        if (_selected == entry || (_selected is not null && entry.Pivot.IsAncestorOf(_selected.Pivot)))
            Select(null);

        foreach (TreeItem row in DescendantRows(entry.Row))
            ForgetItem(_byId[RowId(row)]);

        ForgetItem(entry);
        entry.Row.Free();
        entry.Pivot.GetParent().RemoveChild(entry.Pivot);
        entry.Pivot.QueueFree();
    }

    private void RemoveSelected()
    {
        if (_selected is { } entry)
            RemoveBranch(entry);
    }

    private void RemoveFromMenu()
    {
        CloseHierarchyMenu();

        if (_byId.TryGetValue(_menuParent, out SceneEntry? entry))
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

        if (!_byId.TryGetValue(_menuParent, out SceneEntry? source))
            return;

        PoserItem copy = source.Item with
        {
            Id = Guid.NewGuid(),
            Name = source.Item.Name + " copy"
        };

        List<PoserItem>? children = null;

        if (source.Row.GetFirstChild() is not null)
        {
            children = SnapshotChildren(source.Row);

            var ids = new Dictionary<Guid, Guid>(children.Count + 1)
            {
                [source.Item.Id] = copy.Id
            };

            foreach (PoserItem child in children)
                ids.Add(child.Id, Guid.NewGuid());

            for (var index = 0; index < children.Count; index++)
            {
                PoserItem child = children[index];

                children[index] = child with
                {
                    Id = ids[child.Id],
                    ParentId = ids[child.ParentId]
                };
            }
        }

        var edit = new SceneEdit(source.Row.GetIndex() + 1, null, copy)
        {
            Descendants = children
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
        bool replace = replacement is not null || (entry.Visual is PoserCharacter { MotionRig: not null } && previous.Pose.Face != item.Pose.Face) || previous.Source != item.Source || previous.HostSource != item.HostSource || previous.LightKind != item.LightKind || previous.StyleIndex != item.StyleIndex || previous.Outfit != item.Outfit || previous.Clothing != item.Clothing;

        if (replace)
        {
            InstallVisual(entry, replacement, previous.Source == item.Source);
        }
        else if (item.Kind == PoserItemKind.Character && previous.Pose != item.Pose && entry.Visual is not null)
        {
            ApplyCharacter(entry.Visual, item);
        }
        else if (entry.Visual is Light3D light)
        {
            if (previous.CastShadows != item.CastShadows)
                light.ShadowEnabled = item.CastShadows && GameSettings.ShadowsEnabled;

            if (previous.Intensity != item.Intensity || previous.LightColor != item.LightColor || previous.LightRange != item.LightRange)
                ApplyLight(light, SampledOptics.From(item));

            if (light is SpotLight3D spot && item.Fov != previous.Fov)
            {
                ApplyCone(spot, item.Fov);
                entry.PreviewOptics = null;
            }
        }
        else if (item.Kind == PoserItemKind.Camera && (item.Fov != previous.Fov || previous.Output != item.Output) && entry.Visual is MeshInstance3D marker)
        {
            marker.Mesh = Frustum(item);
        }

        bool moved = item.Position != previous.Position || item.Rotation != previous.Rotation || item.Scale != previous.Scale || item.Shear != previous.Shear || item.ParentId != previous.ParentId;

        if (moved)
            ApplyTransform(entry);

        bool visibilityChanged = previous.Hidden != item.Hidden || previous.ParentId != item.ParentId;

        if (visibilityChanged || (item.Kind == PoserItemKind.Light && (previous.LightKind == PoserLightKind.Environment || item.LightKind == PoserLightKind.Environment)))
            _ambientDirty = true;

        if (previous.Hidden != item.Hidden)
        {
            entry.Pivot.Visible = !item.Hidden;

            if (_players.TryGetValue(item.Id, out SequencePlayer? player))
                player.Visible = !item.Hidden;
        }

        if (moved || visibilityChanged || previous.AnimatedCollision != item.AnimatedCollision || (replace && item.Kind == PoserItemKind.Object))
            RebuildPropBranch(entry);

        if (moved || visibilityChanged || replace)
            RefreshPerformanceBranch(entry, previous, replace);

        if (visibilityChanged || replace || item.Name != previous.Name)
            UpdateRow(entry);

        if (refreshHierarchy && (previous.ParentId != item.ParentId || previous.Name != item.Name))
            RefreshFilteredHierarchy();

        if (visibilityChanged && entry.Row.GetFirstChild() is not null)
            foreach (TreeItem child in DescendantRows(entry.Row))
                UpdateRowVisibility(_byId[RowId(child)]);

        if (_selected == entry || visibilityChanged)
        {
            UpdatePreview();
            PresentGizmo();
        }
    }

    private void EditItem(PoserItem item)
    {
        SceneEntry entry = _byId[item.Id];

        if (entry.Item == item)
            return;

        Record(new SceneEdit(entry.Row.GetIndex(), entry.Item, item));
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

            if (edit is PerformanceEdit performance)
                ApplyPerformance(performance.Previous);
            else if (edit is EnvironmentEdit sky)
                RestoreEnvironment(sky.PreviousSky);
            else
                RestoreEdit(edit, edit.Before, true);
        }
    }

    private void Redo()
    {
        FinishDrag();

        if (_step < _history.Count)
        {
            SceneEdit edit = _history[_step++];

            if (edit is PerformanceEdit performance)
                ApplyPerformance(performance.Next);
            else if (edit is EnvironmentEdit sky)
                RestoreEnvironment(sky.NextSky);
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
        else if (_byId.TryGetValue(state.Id, out SceneEntry? entry))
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
            SceneEntry restored = Insert(edit.RemovedRoot ?? state, edit.Index);

            if (edit.Descendants is not null)
                foreach (PoserItem child in edit.Descendants)
                    Insert(child, -1);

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

    private sealed class SceneEntry(PoserItem item, Node3D pivot, TreeItem row)
    {
        internal readonly Node3D Pivot = pivot;
        internal readonly ulong PivotId = pivot.GetInstanceId();
        internal readonly TreeItem Row = row;
        internal PoserObjectPhysics.Deformation? Deformation;
        internal string Error = "";
        internal bool ExpandedForSearch;
        internal PoserItem Item = item;
        internal SequencePlayer? Player;
        internal SampledOptics? PreviewOptics;
        internal PoserItem? PreviewSettings;
        internal StaticBody3D? PropBody;
        internal bool? SequenceCollision;
        internal Node3D? Visual;
        internal SampledOptics Optics => PreviewOptics ?? SampledOptics.From(Item);
    }

    private record SceneEdit(int Index, PoserItem? Before, PoserItem? After)
    {
        internal List<PoserItem>? Descendants { get; set; }
        internal PoserItem? RemovedRoot { get; set; }
        internal PoserPerformance? RemovedPerformance { get; set; }
    }

    private sealed record EnvironmentEdit(PoserEnvironment PreviousSky, PoserEnvironment NextSky) : SceneEdit(-1, null, null);
}