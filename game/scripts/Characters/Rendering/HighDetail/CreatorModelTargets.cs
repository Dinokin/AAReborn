using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed record CreatorModelTargets(string Model, string[] Frames, string[] Bones, IReadOnlyDictionary<string, string[]> MaterialsByFrame)
{
    internal static Lazy<CreatorModelTargets> Defer(XxModel model)
    {
        // Keep only the decoded hierarchy and material table until the picker first opens.
        var root = model.Root;
        var table = model.Materials;
        string filename = model.Name;

        return new(() => Read(filename, root, table), LazyThreadSafetyMode.None);
    }

    private static CreatorModelTargets Read(string filename, XxFrame root, XxMaterial[] table)
    {
        var frames = new HashSet<string>(StringComparer.Ordinal);
        var bones = new HashSet<string>(StringComparer.Ordinal);
        var materials = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        Visit(root);

        var materialsByFrame = materials.ToDictionary(static pair => pair.Key,
            static pair => pair.Value.ToArray(), StringComparer.Ordinal);

        return new(Path.GetFileNameWithoutExtension(filename), [.. frames], [.. bones], materialsByFrame);

        void Visit(XxFrame frame)
        {
            if (!frame.AauTransformParent)
                frames.Add(frame.Name);

            foreach (var bone in frame.Bones)
                bones.Add(bone.Name);

            foreach (var surface in frame.Surfaces)
            {
                if (surface.MaterialIndex < 0)
                    continue;

                if (!materials.TryGetValue(frame.Name, out var names))
                {
                    names = new(StringComparer.Ordinal);
                    materials.Add(frame.Name, names);
                }
                names.Add(table[surface.MaterialIndex].Name);
            }

            foreach (var child in frame.Children)
                Visit(child);
        }
    }
}
