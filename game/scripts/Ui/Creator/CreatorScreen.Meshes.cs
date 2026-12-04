using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private sealed class OutfitGroupState
    {
        internal string SelectedModel { get; set; } = "";
        internal bool Folded { get; set; }
        internal bool ShowInPreview { get; set; } = true;
    }

    private sealed record DetailedMeshRows(string Model, Dictionary<string, CheckBox> ByPath);

    private readonly List<OutfitGroupState> _outfitGroups = [];
    private readonly Dictionary<XxFrame, MeshRegion> _meshRegions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, DetailedMeshRows> _detailedMeshRows = [];
    private ILookup<int, CharacterMeshPart>? _campusMeshDefaults;
    private ILookup<int, CharacterMeshPart>? _detailedMeshParts;
    private int _clothingOptionsRevision;
    private bool _meshListPending;
    private bool _outfitVisibilityNeedsSync;

    private void BuildOutfitGroups(Action<int, int> buildContents)
    {
        var useCase = (WardrobeSlot)_useCase;
        var additions = Document.Appearance?.OutfitsFor(useCase) ?? [];
        for (int outfitIndex = 0; outfitIndex <= additions.Length; outfitIndex++)
        {
            int style = outfitIndex == 0 ? Document.Wardrobe[_useCase].Style : additions[outfitIndex - 1].Style;
            BuildOutfitGroup(_properties, outfitIndex, style, buildContents);
        }
        int outfitCount = additions.Length + 1;
        if (_outfitGroups.Count > outfitCount)
            _outfitGroups.RemoveRange(outfitCount, _outfitGroups.Count - outfitCount);
    }

    private void BuildOutfitGroup(VBoxContainer parent, int outfitIndex, int style, Action<int, int> buildContents)
    {
        var state = OutfitGroup(outfitIndex);
        var group = new FoldableContainer
        {
            Title = $"Outfit {outfitIndex + 1}",
            TooltipText = $"Style {style:00}",
            Folded = state.Folded
        };
        group.FoldingChanged += folded => state.Folded = folded;
        parent.AddChild(group);
        var previousParent = _properties;
        _properties = new VBoxContainer();
        _properties.AddThemeConstantOverride("separation", PropertiesSeparation);
        group.AddChild(_properties);
        try
        {
            _properties.AddChild(OutfitPreviewToggle(outfitIndex, state));
            buildContents(outfitIndex, style);
        }
        finally
        {
            _properties = previousParent;
        }
    }

    private OutfitGroupState OutfitGroup(int outfitIndex)
    {
        if (outfitIndex == _outfitGroups.Count)
            _outfitGroups.Add(new());

        return _outfitGroups[outfitIndex];
    }

    private CheckButton OutfitPreviewToggle(int outfitIndex, OutfitGroupState state)
    {
        int revision = _clothingOptionsRevision;
        var toggle = new CheckButton
        {
            Text = "Show in preview",
            AccessibilityName = $"Show outfit {outfitIndex + 1} in preview",
            TooltipText = "Show or hide this outfit in the editor preview.",
            ButtonPressed = state.ShowInPreview
        };
        toggle.Toggled += SetVisible;

        return toggle;

        void SetVisible(bool visible)
        {
            if (revision != _clothingOptionsRevision || !toggle.IsInsideTree())
                return;

            state.ShowInPreview = visible;
            _preview.SetOutfitPreviewVisible(outfitIndex, visible);
        }
    }

    private void BuildClothingMeshes()
    {
        _meshListPending = _refreshDelay >= 0 || _previewMember is null || _renderedUseCase != _useCase || _renderedClothingState != _clothingState;
        if (_meshListPending)
        {
            Hint("Updating outfit meshes…");
        }
        else
        {
            _detailedMeshParts ??= _preview.MeshParts.ToLookup(static part => part.OutfitIndex);
            _campusMeshDefaults ??= ReadCampusMeshDefaults();
            if (_campusMeshDefaults.Count == 0)
                Hint("Campus meshes are unavailable for this clothing state.");
        }

        BuildOutfitGroups(BuildOutfitMeshGroup);
    }

    private void BuildOutfitMeshGroup(int outfitIndex, int styleId)
    {
        int revision = _clothingOptionsRevision;
        var useCase = (WardrobeSlot)_useCase;
        if (_meshListPending)
            return;

        var models = new List<string>();
        var choices = new List<CreatorCatalog.Choice>();
        AddModels(_detailedMeshParts![outfitIndex], "Detailed");
        int detailedCount = models.Count;
        AddModels(_campusMeshDefaults![outfitIndex], "Campus");
        if (models.Count == 0)
        {
            Hint($"No meshes are available for style {styleId:00} in this clothing state.");

            return;
        }

        var state = _outfitGroups[outfitIndex];
        int selected = Math.Max(0, models.FindIndex(name => name.Equals(state.SelectedModel, StringComparison.OrdinalIgnoreCase)));
        var rows = new Dictionary<string, CheckBox>(StringComparer.Ordinal);
        var meshList = new VBoxContainer();
        Choice("Model", choices, selected, SelectModel);
        ActionButton("Restore original visibility", ResetModel);
        _properties.AddChild(meshList);
        SelectModel(selected);

        void AddModels(IEnumerable<CharacterMeshPart> parts, string kind)
        {
            foreach (string model in parts.Select(static part => part.Model).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                choices.Add(new(models.Count, $"{kind} · {model}"));
                models.Add(model);
            }
        }

        void SelectModel(int modelIndex)
        {
            if (revision != _clothingOptionsRevision)
                return;

            foreach (var child in meshList.GetChildren())
            {
                meshList.RemoveChild(child);
                child.QueueFree();
            }
            rows.Clear();
            selected = modelIndex;
            state.SelectedModel = models[selected];
            bool campus = selected >= detailedCount;
            if (campus)
            {
                _detailedMeshRows.Remove(outfitIndex);
            }
            else
            {
                _detailedMeshParts ??= _preview.MeshParts.ToLookup(static part => part.OutfitIndex);
                _detailedMeshRows[outfitIndex] = new(state.SelectedModel, rows);
            }

            var parts = campus ? _campusMeshDefaults![outfitIndex] : _detailedMeshParts![outfitIndex];
            var regions = new Dictionary<MeshRegion, VBoxContainer>();
            foreach (var part in parts)
            {
                if (!state.SelectedModel.Equals(part.Model, StringComparison.OrdinalIgnoreCase) || rows.ContainsKey(part.Path))
                    continue;

                var toggle = new CheckBox
                {
                    Text = part.Frame.Name,
                    ButtonPressed = part.Visible,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                    AccessibilityName = "Show " + part.Frame.Name,
                    TooltipText = part.Path
                };
                var region = CreatorMeshRegion.Classify(part, _meshRegions);
                if (!regions.TryGetValue(region, out var regionRows))
                {
                    regionRows = new VBoxContainer();
                    regions.Add(region, regionRows);
                }
                regionRows.AddChild(toggle);
                rows.Add(part.Path, toggle);
                toggle.Toggled += SetVisible;

                void SetVisible(bool visible)
                {
                    if (revision == _clothingOptionsRevision && toggle.IsInsideTree())
                        Change(document => document.SetMeshVisibility(part, useCase, visible));
                }
            }
            foreach (var region in CreatorMeshRegion.DisplayOrder)
            {
                if (!regions.TryGetValue(region, out var regionRows))
                    continue;

                var group = new FoldableContainer { Title = CreatorMeshRegion.Title(region) };
                meshList.AddChild(group);
                group.AddChild(regionRows);
            }
            if (campus && Document.Appearance is { } appearance)
            {
                foreach (var rule in appearance.VisibilityFor(useCase, outfitIndex))
                {
                    if ((outfitIndex != 0 || rule.UseCase == useCase) && state.SelectedModel.Equals(rule.Model, StringComparison.OrdinalIgnoreCase) && rows.TryGetValue(rule.Frame, out var toggle))
                        toggle.SetPressedNoSignal(rule.Visible);
                }
            }
        }

        void ResetModel()
        {
            if (revision != _clothingOptionsRevision)
                return;

            Change(document => document.ResetMeshVisibility(state.SelectedModel, useCase, outfitIndex));
            if (selected >= detailedCount)
            {
                foreach (var part in _campusMeshDefaults![outfitIndex])
                {
                    if (state.SelectedModel.Equals(part.Model, StringComparison.OrdinalIgnoreCase) && rows.TryGetValue(part.Path, out var toggle))
                        toggle.SetPressedNoSignal(part.Visible);
                }
            }
        }
    }

    private ILookup<int, CharacterMeshPart> ReadCampusMeshDefaults()
    {
        IReadOnlyList<CharacterMeshPart> parts;
        try
        {
            var footwear = _previewOutdoorShoes ? CampusFootwearMode.Outdoor : CampusFootwearMode.Indoor;
            parts = CampusAvatar.DescribeOutfitMeshes(_previewMember!, new((WardrobeSlot)_useCase, (ClothingPreviewState)_clothingState), applyOverrides: false, footwear: footwear);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
        {
            parts = [];
        }

        return parts.ToLookup(static part => part.OutfitIndex);
    }

    private void RefreshDetailedMeshRows()
    {
        _detailedMeshParts = null;
        if (_detailedMeshRows.Count == 0)
            return;

        _detailedMeshParts = _preview.MeshParts.ToLookup(static part => part.OutfitIndex);
        foreach (var (outfitIndex, rows) in _detailedMeshRows)
        {
            foreach (var part in _detailedMeshParts[outfitIndex])
            {
                if (rows.Model.Equals(part.Model, StringComparison.OrdinalIgnoreCase) && rows.ByPath.TryGetValue(part.Path, out var toggle))
                    toggle.SetPressedNoSignal(part.Visible);
            }
        }
    }
}
