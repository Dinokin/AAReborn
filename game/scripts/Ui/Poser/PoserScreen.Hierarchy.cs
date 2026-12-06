using AAReborn.Poser;
using AAReborn.Rendering.Poser;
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
        internal string Error = "";
    }

    private sealed record SceneEdit(int Index, PoserItem? Before, PoserItem? After);
    private readonly List<SceneEntry> _scene = [];
    private readonly Dictionary<Guid, SceneEntry> _byId = [];
    private readonly List<SceneEdit> _history = [];
    private int _step;
    private int _savedStep;
    private SceneEntry? _selected;
    private bool _selecting;
    private PoserItem CurrentItem => _selected!.Item;

    private Node3D? VisualFor(Guid id)
    {
        return _byId.GetValueOrDefault(id)?.Visual;
    }

    private void AddItem(PoserItem item, Node3D visual)
    {
        int index = _scene.Count;
        var entry = Insert(item, index, visual);
        if (entry.Error.Length != 0)
        {
            Remove(entry);
            throw new InvalidDataException(entry.Error);
        }
        Record(new(index, null, item));
        Select(entry);
    }

    private SceneEntry Insert(PoserItem item, int index, Node3D? visual = null)
    {
        var row = _tree.CreateItem(_treeRoot, index);
        row.SetMetadata(0, item.Id.ToString());
        row.SetIcon(0, CreatorIcons.Get(item.Kind switch
        {
            PoserItemKind.Object => "object",
            PoserItemKind.Character => "Body",
            PoserItemKind.Light => "light",
            PoserItemKind.Camera => "photo",
            _ => throw new InvalidDataException("Unknown scene item.")
        }));
        row.SetIconMaxWidth(0, 16);
        var pivot = new Node3D();
        _stage.AddChild(pivot);
        var entry = new SceneEntry(item, pivot, row);
        _scene.Insert(index, entry);
        _byId.Add(item.Id, entry);
        InstallVisual(entry, visual);
        ApplyTransform(entry);
        UpdateRow(entry);

        return entry;
    }

    private void InstallVisual(SceneEntry entry, Node3D? visual)
    {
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
                PoserItemKind.Character => BuildCharacter(entry.Item),
                PoserItemKind.Camera => CameraMarker(entry.Item),
                PoserItemKind.Light => LightVisual(entry.Item),
                _ => throw new InvalidDataException("Unknown scene item.")
            };
            entry.Pivot.AddChild(entry.Visual);
            if (entry.Item.Kind == PoserItemKind.Character)
                ApplyCharacter(entry.Visual, entry.Item);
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
        if (entry.Error.Length != 0)
            entry.Row.SetCustomColor(0, Colors.SandyBrown);
        else
            entry.Row.ClearCustomColor(0);
    }

    private void TreeSelection()
    {
        if (!_selecting && _tree.GetSelected() is { } row && Guid.TryParse(row.GetMetadata(0).AsString(), out var id))
            Select(_byId[id]);
    }

    private void Select(SceneEntry? entry)
    {
        FinishDrag();
        _selected = entry;
        _selecting = true;
        if (entry is null)
            _tree.DeselectAll();
        else
            entry.Row.Select(0);
        _selecting = false;
        RefreshInspector();
        PresentGizmo();
    }

    private void Remove(SceneEntry entry)
    {
        _previewPending = true;
        if (_selected == entry)
            Select(null);
        _byId.Remove(entry.Item.Id);
        _scene.Remove(entry);
        entry.Row.Free();
        _stage.RemoveChild(entry.Pivot);
        entry.Pivot.QueueFree();
    }

    private void RemoveSelected()
    {
        if (_selected is not { } entry)
            return;
        Record(new(_scene.IndexOf(entry), entry.Item, null));
        Remove(entry);
    }

    private static void ApplyTransform(SceneEntry entry)
    {
        var item = entry.Item;
        entry.Pivot.Transform = new Transform3D(Basis.FromEuler(item.Rotation * (Mathf.Pi / 180)).ScaledLocal(item.Scale), item.Position);
    }

    private void UpdateEntry(SceneEntry entry, PoserItem item, Node3D? replacement = null)
    {
        var previous = entry.Item;
        entry.Item = item;
        bool replace = replacement is not null || previous.Source != item.Source || previous.HostSource != item.HostSource || previous.LightKind != item.LightKind;
        if (replace)
            InstallVisual(entry, replacement);
        else if (item.Kind == PoserItemKind.Character && previous.Pose != item.Pose && entry.Visual is not null)
            ApplyCharacter(entry.Visual, item);
        else if (item.Kind == PoserItemKind.Light && entry.Visual is Light3D light)
            ApplyLight(light, item);
        else if (item.Kind == PoserItemKind.Camera && (item.Fov != previous.Fov || previous.Output != item.Output) && entry.Visual is MeshInstance3D marker)
            marker.Mesh = Frustum(item);

        ApplyTransform(entry);
        UpdateRow(entry);
        if (_selected == entry)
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

        Record(new(_scene.IndexOf(entry), entry.Item, item));
        UpdateEntry(entry, item);
    }

    private void Record(SceneEdit edit)
    {
        if (_gestureStep >= 0 && _step > _gestureStep && _step == _history.Count && _step != _savedStep &&
            edit.Before is not null && edit.After is not null && _history[^1] is { Before: not null, After: { } last } && last.Id == edit.Before.Id)
        {
            _history[^1] = _history[^1] with { After = edit.After };
            return;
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
            RestoreEdit(edit, edit.Before);
        }
    }

    private void Redo()
    {
        FinishDrag();
        if (_step < _history.Count)
        {
            var edit = _history[_step++];
            RestoreEdit(edit, edit.After);
        }
    }

    private void RestoreEdit(SceneEdit edit, PoserItem? state)
    {
        if (state is null)
        {
            Remove(_scene[edit.Index]);
        }
        else if (_byId.TryGetValue(state.Id, out var entry))
        {
            UpdateEntry(entry, state);
            Select(entry);
        }
        else
        {
            Select(Insert(state, edit.Index));
        }
        RefreshHistory();
    }

    private void RefreshHistory()
    {
        _undo.Disabled = _step == 0;
        _redo.Disabled = _step == _history.Count;
    }
}
