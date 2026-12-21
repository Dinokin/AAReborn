using System.Collections.Immutable;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly Node3D _focusMarkers = new()
    {
        Name = "MmdFocusPoints",
        Visible = false
    };

    private readonly Dictionary<Guid, MeshInstance3D> _focusMarkersByActor = [];
    private readonly SpinBox?[] _focusOffsetFields = new SpinBox?[3];
    private FocusDrag? _focusDrag;
    private SphereMesh? _focusMarkerMesh;
    private Guid _focusSelection;

    private Performer? FindSoloFocusPerformer()
    {
        Performer? solo = null;

        foreach (Performer performer in _performers.Values)
        {
            if (!performer.Eligible)
                continue;

            if (solo is not null)
                return null;

            solo = performer;
        }

        return solo;
    }

    private Basis FocusOffsetBasis(Performer performer, Performer? solo) => performer == solo ? MotionCameraPlacement().Basis : performer.Entry.Pivot.GlobalBasis;

    private static unsafe CameraFocus? ResolveFocus(Performer performer, bool automatic = false, Basis? offsetBasis = null, CameraFocus? accumulated = null)
    {
        Vector3? offset = automatic ? Vector3.Zero : performer.FocusOffset;

        if (!performer.Eligible || offset is not { } local || performer.Entry.Visual is not PoserCharacter actor || performer.SightlineBones.Length == 0)
            return null;

        int neck = performer.SightlineBones[0];
        int spine = performer.SightlineBones[1];

        if (neck < 0 && spine < 0)
            return null;

        CharacterSkeleton rig = actor.Rig;
        var request = new FocusRequest(rig.GlobalTransform, local == Vector3.Zero ? Basis.Identity : offsetBasis ?? performer.Entry.Pivot.GlobalBasis, local, accumulated.GetValueOrDefault());

        if (accumulated.HasValue && performer.FocusReferencePosition is { } reference)
            request = request with
            {
                Reference = reference,
                Pivot = performer.Entry.Pivot.GlobalPosition
            };

        rig.Send(CharacterSkeleton.Command.CameraFocus, neck, &request, spine);

        return request.Result;
    }

    private PoserPerformance CaptureCameraFocusReferences(PoserPerformance performance)
    {
        if (performance.CameraMotion.Length == 0)
            return performance;

        ImmutableDictionary<Guid, PoserPerformerTracks> performers = performance.Performers;

        foreach ((Guid actor, PoserPerformerTracks tracks) in performance.Performers)
        {
            if (tracks.FocusReferencePosition is null)
                performers = performers.SetItem(actor, tracks with
                {
                    FocusReferencePosition = _byId[actor].Pivot.GlobalTransform.Origin
                });
        }

        return performers == performance.Performers
            ? performance
            : performance with
            {
                Performers = performers
            };
    }

    private void ResolveGroupFocus(ref VmdMotion.CameraPlacement shot, bool automatic)
    {
        foreach (Performer performer in _performers.Values)
        {
            if (ResolveFocus(performer, automatic, accumulated: new CameraFocus(shot.Current, shot.Rest)) is not { } focus)
                continue;

            shot.Current = focus.Current;
            shot.Rest = focus.Rest;
            shot.Count++;
        }
    }

    private void CameraFocusInspector(PoserPerformance performance)
    {
        Array.Clear(_focusOffsetFields);

        if (performance.Performers.Count == 0)
            return;

        _properties.AddChild(new Label
        {
            Text = "Focus points"
        });

        var add = new OptionButton
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AccessibilityName = "Add focus point"
        };

        var candidates = new List<Guid>();
        add.AddItem("Add focus point…");
        _properties.AddChild(add);

        foreach (SceneEntry entry in _byId.Values)
        {
            if (!performance.Performers.TryGetValue(entry.Item.Id, out PoserPerformerTracks? tracks))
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

            var remove = new Button
            {
                Text = "×",
                TooltipText = $"Remove focus point for {entry.Item.Name}"
            };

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

                SetCameraFocus(entry.Item.Id, null, true);
                RefreshInspector();
            }
        }

        add.SetItemDisabled(0, true);
        add.Disabled = candidates.Count == 0;
        add.ItemSelected += AddFocus;

        void AddFocus(long index)
        {
            _focusSelection = candidates[(int)index - 1];
            SetCameraFocus(_focusSelection, Vector3.Zero, true);
            RefreshInspector();
        }
    }

    private void CameraOffsetFields(Guid actor, Vector3 offset)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);

        for (var axis = 0; axis < _focusOffsetFields.Length; axis++)
        {
            int component = axis;
            var label = "XYZ"[axis].ToString();

            var spin = new SpinBox
            {
                Format = $"{label} %s",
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
                Vector3 next = _performers[actor].FocusOffset!.Value;
                next[component] = (float)amount;
                SetCameraFocus(actor, next, true);
            }
        }
    }

    private void SetCameraFocus(Guid actor, Vector3? offset, bool record)
    {
        PoserPerformance previous = _performance!;
        Performer performer = _performers[actor];
        Vector3? previousOffset = performer.FocusOffset;

        if (previousOffset == offset)
            return;

        PoserPerformerTracks tracks = previous.Performers[actor] with
        {
            FocusOffset = offset,
            ExcludeFromFocus = offset is null
        };

        _performance = previous with
        {
            Performers = previous.Performers.SetItem(actor, tracks)
        };

        performer.FocusOffset = offset;

        if (record)
            Record(new PerformanceEdit(previous, _performance));

        if (offset is null || previousOffset is null)
            RefreshFocusMarkers();

        if (actor == _focusSelection && offset is { } point)
            for (var axis = 0; axis < _focusOffsetFields.Length; axis++)
                _focusOffsetFields[axis]?.SetValueNoSignal(point[axis]);

        _clearance.Frame = double.NaN;
        RefreshPerformanceCamera();
    }

    private void RefreshFocusMarkers()
    {
        foreach (Guid actor in _focusMarkersByActor.Keys.ToArray())
        {
            if (_performers.TryGetValue(actor, out Performer? performer) && performer.FocusOffset.HasValue)
                continue;

            _focusMarkersByActor[actor].QueueFree();
            _focusMarkersByActor.Remove(actor);
        }

        foreach ((Guid actor, Performer performer) in _performers)
        {
            if (!performer.FocusOffset.HasValue || _focusMarkersByActor.ContainsKey(actor))
                continue;

            const float markerRadius = 0.18f;

            _focusMarkerMesh ??= new SphereMesh
            {
                Radius = markerRadius,
                Height = markerRadius * 2,
                RadialSegments = 8,
                Rings = 4,
                Material = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    AlbedoColor = new Color("efb54f")
                }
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

        Performer? solo = FindSoloFocusPerformer();

        foreach ((Guid actor, MeshInstance3D marker) in _focusMarkersByActor)
        {
            if (_performers.TryGetValue(actor, out Performer? performer) && ResolveFocus(performer, offsetBasis: FocusOffsetBasis(performer, solo)) is { } focus)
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

    private readonly record struct FocusRequest(Transform3D World, Basis Basis, Vector3 Offset, CameraFocus Result)
    {
        internal Vector3 Reference { get; init; }
        internal Vector3 Pivot { get; init; }
    }

    private readonly record struct CameraFocus(Vector3 Current, Vector3 Rest);
    private sealed record FocusDrag(PoserPerformance Before, Vector3 Offset, Basis InverseBasis);
}