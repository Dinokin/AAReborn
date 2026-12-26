using AAReborn.Characters.Rendering.Shared;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private bool _cameraOnlyColliders;
    private bool _draggingPropBranch;
    private SceneEntry? _pendingPartCollision;
    private bool _propsActive;

    private void SetupProp(SceneEntry entry)
    {
        if (entry.Item.Kind != PoserItemKind.Object || entry.Visual is null || !entry.Pivot.IsVisibleInTree())
            return;

        entry.Deformation = entry.Item.AnimatedCollision ? new PoserObjectPhysics.Deformation() : null;
        entry.PropBody = PoserObjectPhysics.Create(entry.Pivot, entry.Visual, entry.Deformation);

        if (entry.PropBody is null)
            entry.Deformation = null;
    }

    private void RemoveProp(SceneEntry entry)
    {
        if (_pendingPartCollision == entry)
            _pendingPartCollision = null;

        if (entry.PropBody is not { } body)
            return;

        entry.Pivot.RemoveChild(body);
        body.QueueFree();
        entry.PropBody = null;
        entry.Deformation = null;
    }

    private void RefreshPartCollision(SceneEntry entry, PoserObjectParts.Change change)
    {
        if (change == PoserObjectParts.Change.Transform && _gestureStep >= 0)
        {
            if (_pendingPartCollision == entry)
                return;

            if (_pendingPartCollision is null)
                CallDeferred(MethodName.RefreshPendingPart);
            else
                RefreshPendingPart();

            _pendingPartCollision = entry;

            return;
        }

        ApplyPartCollision(entry, change);
    }

    private void RefreshPendingPart()
    {
        if (_pendingPartCollision is not { } entry)
            return;

        ApplyPartCollision(entry, PoserObjectParts.Change.Transform);
        _clearance.Frame = double.NaN;
        RefreshPerformanceCamera();
    }

    private void ApplyPartCollision(SceneEntry entry, PoserObjectParts.Change change)
    {
        if (change == PoserObjectParts.Change.Transform && entry.Deformation is { } deformation)
        {
            if (_pendingPartCollision == entry)
                _pendingPartCollision = null;

            NativeSequence.UpdateProps([deformation.Binding]);
        }
        else
        {
            RemoveProp(entry);
            SetupProp(entry);
        }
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