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
        if (entry.Item.Kind != PoserItemKind.Object || entry.Visual is null || !(entry.SequenceCollision ?? entry.Pivot.IsVisibleInTree()))
            return;

        entry.Deformation = entry.Item.AnimatedCollision ? new PoserObjectPhysics.Deformation() : null;
        entry.PropBody = PoserObjectPhysics.Create(entry.Pivot, entry.Visual, entry.Deformation);

        if (entry.PropBody is null)
            entry.Deformation = null;
    }

    private void RemoveProp(SceneEntry entry)
    {
        if (entry.PropBody is not { } body)
            return;

        entry.Pivot.RemoveChild(body);
        body.QueueFree();
        entry.PropBody = null;
        entry.Deformation = null;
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
        {
            RemoveProp(entry);

            if (entry.Item.Kind == PoserItemKind.Object && entry.Visual is not null)
                PoserObjectPhysics.UseVisual(entry.Visual, true);
        }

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
        {
            SceneEntry entry = _byId[RowId(row)];

            if (entry.Item.Kind == PoserItemKind.Object && entry.Visual is not null)
                PoserObjectPhysics.UseVisual(entry.Visual, false);

            SetupProp(entry);
        }
    }
}