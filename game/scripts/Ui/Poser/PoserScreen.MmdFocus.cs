using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly record struct CameraFocus(Vector3 Current, Vector3 Rest);
    private sealed record FocusDrag(PoserPerformance Before, Vector3 Offset, Basis InverseBasis);

    private readonly Node3D _focusMarkers = new() { Name = "MmdFocusPoints", Visible = false };
    private readonly Dictionary<Guid, MeshInstance3D> _focusMarkersByActor = [];
    private readonly SpinBox?[] _focusOffsetFields = new SpinBox?[3];
    private SphereMesh? _focusMarkerMesh;
    private Guid _focusSelection;
    private FocusDrag? _focusDrag;

    private Performer? FindSoloFocusPerformer()
    {
        Performer? solo = null;
        foreach (var performer in _performers.Values)
        {
            if (!performer.Eligible)
                continue;
            if (solo is not null)
                return null;
            solo = performer;
        }

        return solo;
    }

    private Basis FocusOffsetBasis(Performer performer, Performer? solo)
    {
        return performer == solo ? MotionCameraPlacement().Basis : performer.Entry.Pivot.GlobalBasis;
    }

    private static CameraFocus? ResolveFocus(Performer performer, bool automatic = false, Basis? offsetBasis = null)
    {
        var offset = automatic ? Vector3.Zero : performer.FocusOffset;
        if (!performer.Eligible || offset is not { } localOffset || performer.Entry.Visual is not PoserCharacter actor)
            return null;

        var joints = performer.SightlineBones;
        if (joints.Length == 0)
            return null;

        int neck = joints[0];
        int spine = joints[1];
        if (neck < 0 && spine < 0)
            return null;

        var rig = actor.Rig;
        var world = rig.GlobalTransform;
        Vector3 current = world * UpperBodyAnchor(rig, neck, spine, false);
        if (localOffset != Vector3.Zero)
            current += (offsetBasis ?? performer.Entry.Pivot.GlobalBasis) * localOffset;
        Vector3 rest = world * UpperBodyAnchor(rig, neck, spine, true);

        return new(current, rest);
    }

    private static Vector3 UpperBodyAnchor(Skeleton3D rig, int neck, int spine, bool rest)
    {
        int first = neck >= 0 ? neck : spine;
        int second = spine >= 0 ? spine : first;
        if (rest)
            return (rig.GetBoneGlobalRest(first).Origin + rig.GetBoneGlobalRest(second).Origin) * 0.5f;

        return (rig.GetBoneGlobalPose(first).Origin + rig.GetBoneGlobalPose(second).Origin) * 0.5f;
    }

    private PoserPerformance CaptureCameraFocusReferences(PoserPerformance performance)
    {
        if (performance.CameraMotion.Length == 0)
            return performance;

        var performers = performance.Performers;
        foreach (var (actor, tracks) in performance.Performers)
            if (tracks.FocusReferencePosition is null)
                performers = performers.SetItem(actor, tracks with { FocusReferencePosition = AuthoredWorldTransform(_byId[actor]).Origin });

        return performers == performance.Performers ? performance : performance with { Performers = performers };
    }

    private CameraFocus? ResolveGroupFocus(bool automatic = false)
    {
        var animated = Vector3.Zero;
        var rest = Vector3.Zero;
        int count = 0;
        foreach (var performer in _performers.Values)
        {
            if (ResolveFocus(performer, automatic) is not { } focus)
                continue;

            animated += focus.Current;
            rest += focus.Rest;
            if (performer.FocusReferencePosition is { } reference)
                rest += reference - performer.Entry.Pivot.GlobalPosition;
            count++;
        }
        if (count == 0)
            return null;

        return new(animated / count, rest / count);
    }

    private void CameraFocusInspector(PoserPerformance performance)
    {
        Array.Clear(_focusOffsetFields);
        if (performance.Performers.Count == 0)
            return;

        _properties.AddChild(new Label { Text = "Focus points" });
        var add = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, AccessibilityName = "Add focus point" };
        var candidates = new List<Guid>();
        add.AddItem("Add focus point…");
        _properties.AddChild(add);
        foreach (var entry in _byId.Values)
        {
            if (!performance.Performers.TryGetValue(entry.Item.Id, out var tracks))
                continue;

            if (performance.CameraFocusOffset(tracks) is not { } offset)
            {
                candidates.Add(entry.Item.Id);
                add.AddItem(entry.Item.Name);
                continue;
            }

            var row = new HBoxContainer();
            var choose = new Button
            {
                Text = entry.Item.Name,
                ToggleMode = true,
                ButtonPressed = entry.Item.Id == _focusSelection,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            var remove = new Button { Text = "×", TooltipText = $"Remove focus point for {entry.Item.Name}" };
            row.AddChild(choose);
            row.AddChild(remove);
            _properties.AddChild(row);
            choose.Pressed += SelectFocus;
            remove.Pressed += RemoveFocus;
            if (choose.ButtonPressed)
                CameraOffsetFields(entry.Item.Id, offset);

            void SelectFocus()
            {
                FinishDrag();
                _focusSelection = entry.Item.Id;
                RefreshInspector();
                PresentGizmo();
            }

            void RemoveFocus()
            {
                FinishDrag();
                if (_focusSelection == entry.Item.Id)
                    _focusSelection = Guid.Empty;
                SetCameraFocus(entry.Item.Id, null, record: true);
                RefreshInspector();
            }
        }
        add.SetItemDisabled(0, true);
        add.Disabled = candidates.Count == 0;
        add.ItemSelected += AddFocus;

        void AddFocus(long index)
        {
            _focusSelection = candidates[(int)index - 1];
            SetCameraFocus(_focusSelection, Vector3.Zero, record: true);
            RefreshInspector();
        }
    }

    private void CameraOffsetFields(Guid actor, Vector3 offset)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        for (int axis = 0; axis < _focusOffsetFields.Length; axis++)
        {
            int component = axis;
            string label = "XYZ"[axis].ToString();
            var spin = new SpinBox
            {
                Prefix = label,
                AccessibilityName = $"Focus offset {label}",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                MinValue = -100000,
                MaxValue = 100000,
                Step = 0.01,
                Value = offset[axis]
            };
            _focusOffsetFields[axis] = spin;
            row.AddChild(spin);
            spin.ValueChanged += ChangeOffset;

            void ChangeOffset(double amount)
            {
                var next = _performers[actor].FocusOffset!.Value;
                next[component] = (float)amount;
                SetCameraFocus(actor, next, record: true);
            }
        }
    }

    private void SetCameraFocus(Guid actor, Vector3? offset, bool record)
    {
        var previous = _performance!;
        var performer = _performers[actor];
        var previousOffset = performer.FocusOffset;
        if (previousOffset == offset)
            return;

        var tracks = previous.Performers[actor] with { FocusOffset = offset, ExcludeFromFocus = offset is null };
        _performance = previous with { Performers = previous.Performers.SetItem(actor, tracks) };
        performer.FocusOffset = offset;
        if (record)
            Record(new PerformanceEdit(previous, _performance));
        if (offset is null || previousOffset is null)
            RefreshFocusMarkers();
        if (actor == _focusSelection && offset is { } point)
            for (int axis = 0; axis < _focusOffsetFields.Length; axis++)
                _focusOffsetFields[axis]?.SetValueNoSignal(point[axis]);
        _cameraSightlineFrame = double.NaN;
        RefreshPerformanceCamera();
    }

    private void RefreshFocusMarkers()
    {
        foreach (var actor in _focusMarkersByActor.Keys.ToArray())
        {
            if (_performers.TryGetValue(actor, out var performer) && performer.FocusOffset.HasValue)
                continue;

            _focusMarkersByActor[actor].QueueFree();
            _focusMarkersByActor.Remove(actor);
        }
        foreach (var (actor, performer) in _performers)
        {
            if (!performer.FocusOffset.HasValue || _focusMarkersByActor.ContainsKey(actor))
                continue;

            const float markerRadius = 0.18f;
            _focusMarkerMesh ??= new()
            {
                Radius = markerRadius,
                Height = markerRadius * 2,
                RadialSegments = 8,
                Rings = 4,
                Material = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new("efb54f") }
            };
            var marker = new MeshInstance3D
            {
                Name = "FocusPoint",
                Mesh = _focusMarkerMesh,
                Layers = EditorLayer,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            _focusMarkers.AddChild(marker);
            _focusMarkersByActor.Add(actor, marker);
        }
    }

    private void PresentCameraFocusPoints()
    {
        bool visible = _inspectorPanel == InspectorPanel.MmdPlayer && !_watchCamera && _focusMarkersByActor.Count != 0;
        if (_focusMarkers.Visible != visible)
            _focusMarkers.Visible = visible;
        if (!visible)
            return;

        var solo = FindSoloFocusPerformer();
        foreach (var (actor, marker) in _focusMarkersByActor)
        {
            if (_performers.TryGetValue(actor, out var performer) && ResolveFocus(performer, offsetBasis: FocusOffsetBasis(performer, solo)) is { } focus)
            {
                marker.GlobalPosition = focus.Current;
                marker.Show();
            }
            else
            {
                marker.Hide();
            }
        }
        if (_focusSelection != Guid.Empty)
            PresentGizmo();
    }
}
