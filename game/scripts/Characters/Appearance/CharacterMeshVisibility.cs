using Godot;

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

    internal static List<CharacterMeshPart> Describe(XxModel source)
    {
        var parts = new List<CharacterMeshPart>();
        Visit(source.Root, "");

        return parts;

        void Visit(XxFrame frame, string parent)
        {
            string segment = Uri.EscapeDataString(frame.Name);
            string path = parent.Length == 0 ? segment : parent + "/" + segment;
            if (frame.Surfaces.Length > 0)
            {
                parts.Add(new CharacterMeshPart(source.Name, path, frame) { Visible = !frame.Hidden });
            }
            foreach (var child in frame.Children)
            {
                Visit(child, path);
            }
        }
    }

    internal static Dictionary<XxFrame, bool> Resolve(XxModel source, CharacterAppearanceSettings? appearance, WardrobeSlot useCase)
    {
        var result = new Dictionary<XxFrame, bool>(ReferenceEqualityComparer.Instance);
        if (appearance?.MeshVisibility is not { Length: > 0 } rules)
        {
            return result;
        }
        var matching = rules.Where(
            rule => rule.UseCase == useCase && rule.Model.Equals(source.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matching.Length == 0)
        {
            return result;
        }
        foreach (var part in Describe(source))
        {
            var rule = matching.LastOrDefault(
                rule => rule.Frame == part.Path);
            if (rule is not null)
            {
                result[part.Frame] = rule.Visible;
            }
        }

        return result;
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
        Visit(model, true);

        return parts.Select(
            part => part with { Visible = visible.Contains(Key(part.Model, part.Path)) }).ToList();

        void Visit(Node node, bool parentVisible)
        {
            bool shown = parentVisible && (node is not Node3D spatial || spatial.Visible);
            if (shown && node.HasMeta(ModelMetadata))
            {
                string source = node.GetMeta(ModelMetadata).AsString();
                string path = node.GetMeta(PathMetadata).AsString();
                visible.Add(Key(source, path));
            }
            foreach (var child in node.GetChildren())
            {
                Visit(child, shown);
            }
        }
    }

    private static string Key(string model, string path)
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
