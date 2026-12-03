using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed record CharacterMeshPart(string Model, string Path, XxFrame Frame)
{
    internal int OutfitIndex { get; init; }
    internal bool Visible
    {
        get; init;
    }
}

internal static class CharacterMeshVisibility
{
    private const string OverrideMetadata = "character_mesh_visibility_override";
    private const string ModelMetadata = "character_mesh_model";
    private const string PathMetadata = "character_mesh_path";
    private const string OutfitMetadata = "character_mesh_outfit";

    internal static List<CharacterMeshPart> Describe(XxModel sourceModel, int outfitIndex = 0)
    {
        var parts = new List<CharacterMeshPart>();
        Visit(sourceModel.Root, "");

        return parts;

        void Visit(XxFrame frame, string parentFramePath)
        {
            string segment = Uri.EscapeDataString(frame.Name);
            string path = parentFramePath.Length == 0 ? segment : parentFramePath + "/" + segment;
            if (frame.Surfaces.Length > 0)
            {
                parts.Add(new CharacterMeshPart(sourceModel.Name, path, frame) { Visible = !frame.Hidden, OutfitIndex = outfitIndex });
            }
            foreach (var childFrame in frame.Children)
            {
                Visit(childFrame, path);
            }
        }
    }

    internal static Dictionary<XxFrame, bool> Resolve(XxModel sourceModel, CharacterAppearanceSettings? appearance, WardrobeSlot useCase, IReadOnlyList<CharacterMeshPart>? parts = null)
    {
        var visibilityByFrame = new Dictionary<XxFrame, bool>(ReferenceEqualityComparer.Instance);
        if (appearance is null)
            return visibilityByFrame;

        int outfitIndex = parts is { Count: > 0 } ? parts[0].OutfitIndex : 0;
        var rules = appearance.VisibilityFor(useCase, outfitIndex);
        if (rules.IsEmpty)
            return visibilityByFrame;

        var paths = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var rule in rules)
            if ((outfitIndex != 0 || rule.UseCase == useCase) && rule.Model.Equals(sourceModel.Name, StringComparison.OrdinalIgnoreCase))
                paths[rule.Frame] = rule.Visible;

        if (paths.Count > 0)
            foreach (var part in parts ?? Describe(sourceModel))
                if (paths.TryGetValue(part.Path, out bool visible))
                    visibilityByFrame[part.Frame] = visible;

        return visibilityByFrame;
    }

    internal static bool? MeshOverride(this CharacterAppearanceSettings settings, WardrobeSlot slot, CharacterMeshPart part)
    {
        var rules = settings.VisibilityFor(slot, part.OutfitIndex);
        for (int index = rules.Length - 1; index >= 0; index--)
        {
            var rule = rules[index];
            if ((part.OutfitIndex != 0 || rule.UseCase == slot) && rule.Matches(part.Model, part.Path))
                return rule.Visible;
        }

        return null;
    }

    internal static void SetOverride(Node3D mesh, bool visible)
    {
        mesh.SetMeta(OverrideMetadata, visible);
    }

    internal static void Tag(Node3D mesh, CharacterMeshPart part)
    {
        mesh.SetMeta(ModelMetadata, part.Model);
        mesh.SetMeta(PathMetadata, part.Path);
        if (part.OutfitIndex != 0)
            mesh.SetMeta(OutfitMetadata, part.OutfitIndex);
    }

    internal static List<CharacterMeshPart> Capture(IReadOnlyList<CharacterMeshPart> parts, Node3D model, bool includeHiddenOutfits = false)
    {
        var visible = new HashSet<MeshIdentity>();
        Visit(model);

        return parts.Select(
            part => part with { Visible = visible.Contains(new(part.OutfitIndex, part.Model, part.Path)) }).ToList();

        void Visit(Node sceneNode)
        {
            if (sceneNode is Node3D { Visible: false } && !(includeHiddenOutfits && sceneNode is CharacterModel.EditorOutfitMeshes))
                return;

            if (sceneNode.HasMeta(ModelMetadata))
            {
                string sourceModelName = sceneNode.GetMeta(ModelMetadata).AsString();
                string path = sceneNode.GetMeta(PathMetadata).AsString();
                visible.Add(new(sceneNode.GetMeta(OutfitMetadata, 0).AsInt32(), sourceModelName, path));
            }
            foreach (var childNode in sceneNode.GetChildren())
            {
                Visit(childNode);
            }
        }
    }

    private readonly record struct MeshIdentity(int OutfitIndex, string Model, string Path)
    {
        public bool Equals(MeshIdentity other)
        {
            return OutfitIndex == other.OutfitIndex && Path == other.Path && Model.Equals(other.Model, StringComparison.OrdinalIgnoreCase);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(OutfitIndex, StringComparer.OrdinalIgnoreCase.GetHashCode(Model), Path);
        }
    }

    internal static bool Visible(Node3D mesh, bool original)
    {
        return mesh.HasMeta(OverrideMetadata) ? mesh.GetMeta(OverrideMetadata).AsBool() : original;
    }

    internal static void Validate(CharacterAppearanceSettings? appearance)
    {
        if (appearance?.MeshVisibility is not { } rules)
        {
            return;
        }
        foreach (var rule in rules)
        {
            if (rule is null || !Enum.IsDefined(rule.UseCase) || string.IsNullOrWhiteSpace(rule.Model) || string.IsNullOrWhiteSpace(rule.Frame))
            {
                throw new InvalidDataException("Invalid character mesh visibility override.");
            }
        }
    }
}
