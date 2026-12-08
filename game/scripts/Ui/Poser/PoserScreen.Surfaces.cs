using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const double DepositInterval = .125;
    private readonly List<PoserSurfaceVisual> _surfaces = [];
    private readonly HashSet<SceneEntry> _linkedWeather = [];
    private double _weatherElapsed;
    private bool _unsavedDeposit;
    private sealed record CreatedSurfaceEdit(PoserItem Emitter, PoserItem LinkedEmitter, PoserItem Patch) : SceneEdit(-1, Emitter, LinkedEmitter);
    private readonly record struct WeatherLink(Guid Emitter, Guid Target);
    private PoserSurfaceSettings CurrentSurface => CurrentItem.Surface!;

    private static PoserItem SnapshotItem(SceneEntry entry)
    {
        if (entry.Visual is PoserSurfaceVisual patch)
            return entry.Item with { Surface = patch.Snapshot() };
        if (entry.Visual is PoserEffectVisual weather && entry.Item.Effect is { Kind: PoserEffectKind.Rain or PoserEffectKind.Snow } effect)
            return entry.Item with { Effect = effect with { Time = weather.Elapsed, MotionTime = weather.MotionTime } };

        return entry.Item;
    }

    private static PoserItem RemapSurfaceTarget(PoserItem item, Dictionary<Guid, Guid> ids)
    {
        if (item.Effect is { } weather && ids.TryGetValue(weather.SurfaceTarget, out var target))
            return item with { Effect = weather with { SurfaceTarget = target } };

        return item;
    }

    private void ForgetItem(SceneEntry entry)
    {
        RemoveProp(entry);
        if (entry.Visual is PoserSurfaceVisual patch)
            _surfaces.Remove(patch);
        _linkedWeather.Remove(entry);
        if (entry.Item.Kind == PoserItemKind.Character)
            _sceneCharacters.Remove(entry);
        _byId.Remove(entry.Item.Id);
    }

    private void RemoveForHistory(SceneEdit edit, SceneEntry branch)
    {
        var remaining = _performance;
        edit.RemovedPerformance = null;
        if (remaining is { } performance)
        {
            foreach (var actor in performance.Performers.Keys)
            {
                var performer = _byId[actor];
                if (performer == branch || branch.Pivot.IsAncestorOf(performer.Pivot))
                    remaining = remaining with { Performers = remaining.Performers.Remove(actor) };
            }
            if (remaining != performance)
                edit.RemovedPerformance = performance;
        }
        edit.RemovedRoot = SnapshotItem(branch);
        edit.Descendants = branch.Row.GetFirstChild() is null ? null : SnapshotChildren(branch.Row);
        edit.UnlinkedWeather = null;
        foreach (var emitter in _linkedWeather)
        {
            var target = _byId[emitter.Item.Effect!.SurfaceTarget];
            if ((target == branch || branch.Pivot.IsAncestorOf(target.Pivot)) && emitter != branch && !branch.Pivot.IsAncestorOf(emitter.Pivot))
                (edit.UnlinkedWeather ??= []).Add(new(emitter.Item.Id, target.Item.Id));
        }
        if (edit.UnlinkedWeather is not null)
            foreach (var link in edit.UnlinkedWeather)
                SetWeatherTarget(link.Emitter, Guid.Empty);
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
        if (_selected?.Item.Effect?.Kind is PoserEffectKind.Rain or PoserEffectKind.Snow)
            RefreshInspector();
    }

    private void RestoreWeatherLinks(List<WeatherLink>? links)
    {
        if (links is not null)
            foreach (var link in links)
                SetWeatherTarget(link.Emitter, link.Target);
    }

    private void SetWeatherTarget(Guid emitter, Guid target)
    {
        var entry = _byId[emitter];
        UpdateEntry(entry, entry.Item with { Effect = entry.Item.Effect! with { SurfaceTarget = target } });
    }

    private static PoserSurfaceVisual CreateSurface(PoserSurfaceSettings settings)
    {
        var visual = new PoserSurfaceVisual();
        visual.Apply(settings);

        return visual;
    }

    private void AddSurface(PoserSurfaceKind kind)
    {
        CloseHierarchyMenu();
        AddItem(new PoserItem { Kind = PoserItemKind.Surface, Surface = PoserSurfaceSettings.Create(kind), ParentId = _menuParent, Name = PoserSurfaceSettings.Caption(kind), Scale = new(5, 1, 5) });
    }

    private void PrepareSurfaceReflections(Camera3D eye)
    {
        if (_surfaces.Count == 0 || !PoserSurfaceVisual.SupportsSceneReflection)
            return;
        var projection = eye.GetCameraProjection();
        var camera = eye.GetCameraTransform();
        Span<Plane> frustum = stackalloc Plane[6];
        for (int index = 0; index < frustum.Length; index++)
            frustum[index] = camera * projection.GetProjectionPlane((Projection.Planes)index);
        foreach (var surface in _surfaces)
            surface.PrepareReflection(eye, CameraCullMask & ~OpticsLayer, frustum);
    }

    private void AdvanceWeather(double delta)
    {
        if (_linkedWeather.Count == 0)
        {
            _weatherElapsed = 0;
            return;
        }
        _weatherElapsed += delta;
        if (_weatherElapsed < DepositInterval)
            return;
        foreach (var emitter in _linkedWeather)
        {
            var effect = emitter.Item.Effect!;
            if (effect.Frozen || effect.Speed == 0 || effect.BuildupRate == 0 || !emitter.Pivot.IsVisibleInTree() ||
                !_byId.TryGetValue(effect.SurfaceTarget, out var target) || target.Visual is not PoserSurfaceVisual patch ||
                !PoserSurfaceSettings.CanAccumulate(effect.Kind, target.Item.Surface!.Kind) || !patch.IsVisibleInTree())
                continue;
            emitter.BuildupRemainder += _weatherElapsed * effect.BuildupRate * byte.MaxValue;
            int amount = (int)Math.Min(byte.MaxValue, Math.Floor(emitter.BuildupRemainder));
            if (amount == 0)
                continue;
            emitter.BuildupRemainder -= Math.Floor(emitter.BuildupRemainder);
            if (patch.Accumulate(emitter.Pivot.GlobalTransform.AffineInverse(), effect.Spread, effect.Height, amount))
                _unsavedDeposit = true;
        }
        _weatherElapsed = 0;
    }

    private void SurfaceInspector(PoserSurfaceSettings settings)
    {
        CreatorScreen.BuildColorField(_properties, "Tint", new("Surface tint", settings.Tint, ChangeTint), OpenLightPicker);
        SliderField("Starting coverage", settings.Coverage, new(0, 1, .01), amount => EditSurface(CurrentSurface with { Coverage = (float)amount }));
        if (!settings.IsWater)
            return;
        SliderField("Reflection strength", settings.Reflection, new(0, 1, .01), amount => EditSurface(CurrentSurface with { Reflection = (float)amount }));
        if (PoserSurfaceVisual.SupportsSceneReflection)
        {
            _properties.AddChild(new Label { Text = "Reflection resolution" });
            var resolutions = new OptionButton { AccessibilityName = "Reflection resolution", TooltipText = "Pixels along the longest edge of this surface’s reflection." };
            foreach (var resolution in Enum.GetValues<PoserReflectionResolution>())
                resolutions.AddItem($"{(int)resolution} px", (int)resolution);
            resolutions.Select(resolutions.GetItemIndex((int)settings.ReflectionResolution));
            _properties.AddChild(resolutions);
            resolutions.ItemSelected += ChangeResolution;

            void ChangeResolution(long index)
            {
                EditSurface(CurrentSurface with { ReflectionResolution = (PoserReflectionResolution)resolutions.GetItemId((int)index) });
            }
        }
        Wrapped(PoserSurfaceVisual.SupportsSceneReflection ? "Reflections include the sky, characters and props." : "This renderer reflects the sky only.");
        SliderField("Ripple strength", settings.RippleStrength, new(0, 1, .01), amount => EditSurface(CurrentSurface with { RippleStrength = (float)amount }));
        SliderField("Ripple scale", settings.RippleScale, new(PoserSurfaceSettings.MinimumRippleScale, PoserSurfaceSettings.MaximumRippleScale, .05), amount => EditSurface(CurrentSurface with { RippleScale = (float)amount }));
        SliderField("Ripple speed", settings.RippleSpeed, new(0, PoserSurfaceSettings.MaximumRippleSpeed, .05), amount => EditSurface(CurrentSurface with { RippleSpeed = (float)amount }));
        var freeze = new CheckButton { Text = "Freeze ripples", ButtonPressed = settings.Frozen };
        _properties.AddChild(freeze);
        freeze.Toggled += Freeze;

        void ChangeTint(Color tint)
        {
            EditSurface(CurrentSurface with { Tint = tint });
        }

        void Freeze(bool frozen)
        {
            var patch = (PoserSurfaceVisual)_selected!.Visual!;
            EditSurface(CurrentSurface with { Frozen = frozen, Phase = patch.Phase });
        }
    }

    private void EditSurface(PoserSurfaceSettings settings)
    {
        EditItem(CurrentItem with { Surface = settings });
    }

    private void AccumulationInspector(PoserEffectSettings effect)
    {
        _properties.AddChild(new Label { Text = "Accumulation" });
        var targets = new OptionButton { AccessibilityName = "Accumulation target" };
        var ids = new List<Guid> { Guid.Empty };
        targets.AddItem("Off");
        foreach (var entry in _byId.Values)
        {
            if (entry.Item.Surface is not { } surface || !PoserSurfaceSettings.CanAccumulate(effect.Kind, surface.Kind))
                continue;
            targets.AddItem(entry.Item.Name);
            ids.Add(entry.Item.Id);
            if (effect.SurfaceTarget == entry.Item.Id)
                targets.Select(ids.Count - 1);
        }
        _properties.AddChild(targets);
        targets.ItemSelected += ChooseTarget;
        if (effect.Kind == PoserEffectKind.Rain)
        {
            ActionButton("Create puddle", () => CreateTarget(PoserSurfaceKind.Puddle));
        }
        else
        {
            ActionButton("Create ground snow", () => CreateTarget(PoserSurfaceKind.GroundSnow));
            ActionButton("Create ice", () => CreateTarget(PoserSurfaceKind.Ice));
        }
        if (targets.Selected > 0)
            SliderField("Buildup (% per second)", effect.BuildupRate * 100, new(0, 100, .1), amount => EditEffect(CurrentEffect with { BuildupRate = (float)(amount / 100) }));

        void ChooseTarget(long index)
        {
            EditEffect(CurrentEffect with { SurfaceTarget = ids[(int)index] });
            RefreshInspector();
        }
    }

    private void CreateTarget(PoserSurfaceKind kind)
    {
        var emitter = CurrentItem;
        var effect = emitter.Effect!;
        var patch = new PoserItem { Kind = PoserItemKind.Surface, Name = PoserSurfaceSettings.Caption(kind), Surface = PoserSurfaceSettings.Create(kind) with { Coverage = 0 } };
        patch = patch.RelativeTo(emitter.ParentId, emitter.LocalTransform.ScaledLocal(new(effect.Spread, 1, effect.Spread)));
        var linked = emitter with { Effect = effect with { SurfaceTarget = patch.Id } };
        var edit = new CreatedSurfaceEdit(emitter, linked, patch);
        Record(edit);
        RestoreCreatedSurface(edit, true);
    }

    private void RestoreCreatedSurface(CreatedSurfaceEdit edit, bool linked)
    {
        if (linked)
        {
            Insert(edit.RemovedRoot ?? edit.Patch, -1);
            RestoreWeatherLinks(edit.UnlinkedWeather);
        }
        else
        {
            RemoveForHistory(edit, _byId[edit.Patch.Id]);
        }
        var emitter = _byId[edit.Emitter.Id];
        UpdateEntry(emitter, linked ? edit.LinkedEmitter : edit.Emitter);
        RefreshFilteredHierarchy();
        Select(emitter);
        RefreshHistory();
    }
}
