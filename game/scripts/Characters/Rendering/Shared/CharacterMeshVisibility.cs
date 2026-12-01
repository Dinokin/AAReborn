using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed record CharacterMeshPart(string Model, string Path, XxFrame Frame)
{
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

    internal static List<CharacterMeshPart> Describe(XxModel sourceModel)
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
                parts.Add(new CharacterMeshPart(sourceModel.Name, path, frame) { Visible = !frame.Hidden });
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
        if (appearance?.MeshVisibility is not { Length: > 0 } rules)
        {
            return visibilityByFrame;
        }
        var paths = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var rule in rules)
            if (rule.UseCase == useCase && rule.Model.Equals(sourceModel.Name, StringComparison.OrdinalIgnoreCase))
                paths[rule.Frame] = rule.Visible;

        if (paths.Count > 0)
            foreach (var part in parts ?? Describe(sourceModel))
                if (paths.TryGetValue(part.Path, out bool visible))
                    visibilityByFrame[part.Frame] = visible;

        return visibilityByFrame;
    }

    internal static void SetOverride(Node3D mesh, bool visible)
    {
        mesh.SetMeta(OverrideMetadata, visible);
    }

    internal static void Tag(Node3D mesh, CharacterMeshPart part)
    {
        mesh.SetMeta(ModelMetadata, part.Model);
        mesh.SetMeta(PathMetadata, part.Path);
    }

    internal static List<CharacterMeshPart> Capture(IReadOnlyList<CharacterMeshPart> parts, Node3D model)
    {
        var visible = new HashSet<string>(StringComparer.Ordinal);
        Visit(model);

        return parts.Select(
            part => part with { Visible = visible.Contains(MeshIdentityKey(part.Model, part.Path)) }).ToList();

        void Visit(Node sceneNode)
        {
            if (sceneNode is Node3D { Visible: false })
                return;

            if (sceneNode.HasMeta(ModelMetadata))
            {
                string sourceModelName = sceneNode.GetMeta(ModelMetadata).AsString();
                string path = sceneNode.GetMeta(PathMetadata).AsString();
                visible.Add(MeshIdentityKey(sourceModelName, path));
            }
            foreach (var childNode in sceneNode.GetChildren())
            {
                Visit(childNode);
            }
        }
    }

    private static string MeshIdentityKey(string model, string path)
    {
        return model.ToUpperInvariant() + "\n" + path;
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
