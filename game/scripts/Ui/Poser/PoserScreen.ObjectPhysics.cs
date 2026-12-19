using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private bool _cameraOnlyColliders;
    private bool _draggingPropBranch;
    private bool _propsActive;

    private void SetupProp(SceneEntry entry)
    {
        if (entry.Item.Kind != PoserItemKind.Object || entry.Visual is null || !entry.Pivot.IsVisibleInTree())
            return;

        entry.PropBody = PoserObjectPhysics.Create(entry.Pivot, entry.Visual);
    }

    private void RemoveProp(SceneEntry entry)
    {
        if (entry.PropBody is not { } body)
            return;

        entry.Pivot.RemoveChild(body);
        body.QueueFree();
        entry.PropBody = null;
    }

    private void RebuildPropBranch(SceneEntry entry)
    {
        if (!_propsActive)
            return;

        RemoveProp(entry);
        SetupProp(entry);

        for (TreeItem? row = entry.Row.GetFirstChild(); row is not null; row = row.GetNext())
            RebuildPropBranch(_byId[RowId(row)]);
    }

    private void StopProps()
    {
        if (!_propsActive)
            return;

        foreach (SceneEntry entry in _byId.Values)
            RemoveProp(entry);

        _propsActive = false;
        _cameraOnlyColliders = false;
    }

    private void PreparePropColliders(bool forCameraOnly = false)
    {
        _cameraOnlyColliders = forCameraOnly;

        if (_propsActive)
            return;

        _propsActive = true;

        foreach (TreeItem row in DescendantRows(_treeRoot))
            SetupProp(_byId[RowId(row)]);
    }
}