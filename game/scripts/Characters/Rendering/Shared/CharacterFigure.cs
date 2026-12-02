using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal static class CharacterFigure
{
    private const int ChestSizeMidpoint = 50;
    private const float ChestHalfReciprocal = 0.02f;

    internal readonly record struct ApplyResult(XxModel Model, bool AllSectionsMatched);

    internal static ApplyResult Apply(XxModel model, byte[]? carrier, CardModelOverrides? overrides)
    {
        if (carrier is null)
            return new(model, false);

        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        var bindings = new Dictionary<XxFrame, XxBone[]>(ReferenceEqualityComparer.Instance);
        bool allSectionsMatched = true;
        Register(model.Root);
        foreach (var section in SviFigureFormat.ReadSections(carrier))
        {
            if (!frames.TryGetValue(section.Name, out var frame) || Vertices(frame, section) is not { } vertices)
            {
                allSectionsMatched = false;
                continue;
            }

            for (int sectionVertexIndex = 0; sectionVertexIndex < section.Indices.Length; sectionVertexIndex++)
            {
                int meshVertexIndex = section.Indices[sectionVertexIndex];
                var vertex = vertices[meshVertexIndex];
                vertices[meshVertexIndex] = vertex with
                {
                    Position = section.Positions?[sectionVertexIndex] ?? vertex.Position,
                    Normal = section.Normals?[sectionVertexIndex] ?? vertex.Normal,
                    Uv = section.Uvs?[sectionVertexIndex] ?? vertex.Uv,
                    Weights = section.Weights?[sectionVertexIndex] ?? vertex.Weights,
                    BoneIndices = section.BoneIndices?[sectionVertexIndex] ?? vertex.BoneIndices,
                };
            }
            if (section.Bones is not null)
            {
                bindings[frame] = overrides?.ApplyBoneTransforms(section.Bones, model.Name) ?? section.Bones;
            }
        }

        if (bindings.Count > 0)
            model = model with
            {
                Root = Rebind(model.Root)
            };

        return new(model, allSectionsMatched);

        void Register(XxFrame frame)
        {
            frames.TryAdd(frame.Name, frame);
            foreach (var childFrame in frame.Children)
            {
                Register(childFrame);
            }
        }

        XxFrame Rebind(XxFrame frame)
        {
            var rebound = frame with
            {
                Bones = bindings.GetValueOrDefault(frame, frame.Bones),
                Children = Array.ConvertAll(
                    frame.Children,
                    Rebind),
            };
            if (AauSliderTransform.ForFrame(frame) is { } slider)
                AauSliderTransform.BindFrame(rebound, slider);

            return rebound;
        }
    }

    public static void ApplyChestSurface(
        XxModel model,
        byte[]? small,
        byte[]? large,
        int chestSize,
        bool blendNormals = true)
    {
        if (large is null || (chestSize <= ChestSizeMidpoint && small is null))
        {
            return;
        }

        var upper = new Dictionary<(string, int), SviFigureFormat.Section>();
        foreach (var section in SviFigureFormat.ReadSections(large))
        {
            var sectionKey = (section.Name, section.Surface);
            upper.TryAdd(sectionKey, section);
        }

        var lower = chestSize <= ChestSizeMidpoint ? SviFigureFormat.ReadSections(small!) : upper.Values;
        float chestInterpolationWeight = chestSize <= ChestSizeMidpoint ? chestSize * ChestHalfReciprocal : 1;
        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        Register(model.Root);
        foreach (var from in lower)
        {
            var sectionKey = (from.Name, from.Surface);
            if (!upper.TryGetValue(sectionKey, out var to) ||
                !from.Indices.AsSpan().SequenceEqual(to.Indices) ||
                !frames.TryGetValue(from.Name, out var frame) || Vertices(frame, from) is not { } vertices)
            {
                continue;
            }

            for (int sectionVertexIndex = 0; sectionVertexIndex < from.Indices.Length; sectionVertexIndex++)
            {
                int meshVertexIndex = from.Indices[sectionVertexIndex];
                var vertex = vertices[meshVertexIndex];
                vertices[meshVertexIndex] = vertex with
                {
                    Normal = blendNormals && from.Normals is not null && to.Normals is not null
                        ? from.Normals[sectionVertexIndex].Lerp(to.Normals[sectionVertexIndex], chestInterpolationWeight) : vertex.Normal,
                    Uv = from.Uvs is not null && to.Uvs is not null
                        ? from.Uvs[sectionVertexIndex].Lerp(to.Uvs[sectionVertexIndex], chestInterpolationWeight) : vertex.Uv,
                };
            }
        }

        void Register(XxFrame frame)
        {
            frames.TryAdd(frame.Name, frame);
            foreach (var childFrame in frame.Children)
            {
                Register(childFrame);
            }
        }
    }

    private static XxVertex[]? Vertices(XxFrame frame, SviFigureFormat.Section section)
    {
        // Card overrides can change a surface's topology.
        if ((uint)section.Surface >= frame.Surfaces.Length)
        {
            return null;
        }

        var vertices = frame.Surfaces[section.Surface].Vertices;

        return section.Indices.Length == vertices.Length && section.Indices.All(
            meshVertexIndex => meshVertexIndex < vertices.Length)
            ? vertices : null;
    }
}
