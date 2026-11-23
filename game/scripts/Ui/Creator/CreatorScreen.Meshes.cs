using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.Shared;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private string _meshModel = "";
    private readonly Dictionary<CheckBox, CharacterMeshPart> _meshToggles = [];

    private void BuildClothingMeshes()
    {
        _meshToggles.Clear();
        Hint("Visibility choices are saved for this use case and used in game.");
        if (!_preview.PreviewAvailable || _renderedDocument is null || _renderedUseCase != _useCase ||
            _renderedClothingState != _clothingState)
        {
            Hint("The mesh list will appear when the preview is available.");

            return;
        }
        var parts = _preview.MeshParts;
        var models = parts.Select(
            part => part.Model).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (models.Count == 0)
        {
            Hint("This preview has no outfit meshes to edit. Saved visibility choices are preserved.");

            return;
        }
        int selected = models.FindIndex(
            model => model.Equals(_meshModel, StringComparison.OrdinalIgnoreCase));
        if (selected < 0)
        {
            selected = 0;
            _meshModel = models[selected];
        }
        var modelChoices = models.Select(
            (name, modelIndex) => new CreatorCatalog.Choice(modelIndex, name)).ToList();
        var useCase = (WardrobeSlot)_useCase;
        Choice(
            "Model",
            modelChoices,
            selected,
            modelIndex =>
            {
                _meshModel = models[modelIndex];
                RefreshClothingOptions();
            });
        ActionButton(
            "Restore original visibility",
            () => Change(
                document => document.ResetMeshVisibility(_meshModel, useCase)));
        foreach (var part in parts.Where(
            part => part.Model.Equals(_meshModel, StringComparison.OrdinalIgnoreCase)))
        {
            var toggle = new CheckBox
            {
                Text = part.Frame.Name,
                ButtonPressed = Document.GetMeshVisibility(part, useCase) ?? part.Visible,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                AccessibilityName = "Show " + part.Frame.Name,
                TooltipText = part.Path
            };
            _properties.AddChild(toggle);
            _meshToggles.Add(toggle, part);
            toggle.Toggled += visible => Change(
                document => document.SetMeshVisibility(part, useCase, visible));
        }
    }

    private void RefreshMeshToggles()
    {
        if (_category != CreatorCategory.Clothing || Section != CreatorSection.Meshes)
        {
            return;
        }

        var parts = _preview.MeshParts;
        foreach (var meshToggle in _meshToggles)
        {
            var part = parts.First(
                part => part.Model == meshToggle.Value.Model && part.Path == meshToggle.Value.Path);
            bool visible = Document.GetMeshVisibility(part, (WardrobeSlot)_useCase) ?? part.Visible;
            meshToggle.Key.SetPressedNoSignal(visible);
        }
    }
}
