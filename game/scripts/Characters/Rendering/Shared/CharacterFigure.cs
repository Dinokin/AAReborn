using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal static class CharacterFigure
{
    private const int ChestSizeMidpoint = 50;

    internal static ApplyResult Apply(XxModel model, byte[]? carrier, CardModelOverrides? overrides)
    {
        if (carrier is null)
            return new ApplyResult(model, false);

        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        var bindings = new Dictionary<XxFrame, XxBone[]>(ReferenceEqualityComparer.Instance);
        var allSectionsMatched = true;
        CardModelOverrides.BoneModifiers? modifiers = null;
        Register(model.Root);

        foreach (SviFigureFormat.Section section in SviFigureFormat.ReadSections(carrier))
        {
            if (!frames.TryGetValue(section.Name, out XxFrame? frame) || Vertices(frame, section) is not { } vertices)
            {
                allSectionsMatched = false;

                continue;
            }

            for (var sectionVertexIndex = 0; sectionVertexIndex < section.Indices.Length; sectionVertexIndex++)
            {
                int meshVertexIndex = section.Indices[sectionVertexIndex];
                XxVertex vertex = vertices[meshVertexIndex];

                vertices[meshVertexIndex] = vertex with
                {
                    Position = section.Positions?[sectionVertexIndex] ?? vertex.Position,
                    Normal = section.Normals?[sectionVertexIndex] ?? vertex.Normal,
                    Uv = section.Uvs?[sectionVertexIndex] ?? vertex.Uv,
                    Weights = section.Weights?[sectionVertexIndex] ?? vertex.Weights,
                    BoneIndices = section.BoneIndices?[sectionVertexIndex] ?? vertex.BoneIndices
                };
            }

            if (section.Bones is { } bones)
            {
                if (bones.Length > 0 && overrides is not null)
                    modifiers ??= overrides.ReadBoneModifiers(model.Name);

                bindings[frame] = modifiers?.Apply(bones) ?? bones;
            }
        }

        if (bindings.Count > 0)
            model = model with
            {
                Root = Rebind(model.Root)
            };

        return new ApplyResult(model, allSectionsMatched);

        void Register(XxFrame frame)
        {
            frames.TryAdd(frame.Name, frame);

            foreach (XxFrame childFrame in frame.Children)
                Register(childFrame);
        }

        XxFrame Rebind(XxFrame frame)
        {
            XxFrame[] children = frame.Children;

            for (var index = 0; index < children.Length; index++)
            {
                XxFrame child = Rebind(children[index]);

                if (ReferenceEquals(child, children[index]))
                    continue;

                if (ReferenceEquals(children, frame.Children))
                    children = (XxFrame[])children.Clone();

                children[index] = child;
            }

            XxBone[] bones = bindings.GetValueOrDefault(frame, frame.Bones);

            if (ReferenceEquals(children, frame.Children) && ReferenceEquals(bones, frame.Bones))
                return frame;

            XxFrame rebound = frame with
            {
                Bones = bones,
                Children = children
            };

            if (AauSliderTransform.ForFrame(frame) is { } slider)
                AauSliderTransform.BindFrame(rebound, slider);

            return rebound;
        }
    }

    public static unsafe void ApplyChestSurface(XxModel model, byte[]? small, byte[]? large, int chestSize, bool blendNormals = true)
    {
        if (large is null || (chestSize <= ChestSizeMidpoint && small is null))
            return;

        var upper = new Dictionary<(string, int), SviFigureFormat.Section>();

        foreach (SviFigureFormat.Section section in SviFigureFormat.ReadSections(large))
        {
            (string Name, int Surface) sectionKey = (section.Name, section.Surface);
            upper.TryAdd(sectionKey, section);
        }

        IEnumerable<SviFigureFormat.Section> lower = chestSize <= ChestSizeMidpoint ? SviFigureFormat.ReadSections(small!) : upper.Values;
        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        Register(model.Root);

        NativeFace.FigureSection* sections = stackalloc NativeFace.FigureSection[2];

        foreach (SviFigureFormat.Section from in lower)
        {
            (string Name, int Surface) sectionKey = (from.Name, from.Surface);

            if (!upper.TryGetValue(sectionKey, out SviFigureFormat.Section? to) || !from.Indices.AsSpan().SequenceEqual(to.Indices) || !frames.TryGetValue(from.Name, out XxFrame? frame) || Vertices(frame, from) is not { } vertices)
                continue;

            fixed (XxVertex* output = vertices)
            {
                fixed (ushort* indices = from.Indices)
                {
                    fixed (Vector3* firstNormals = from.Normals, lastNormals = to.Normals)
                    {
                        fixed (Vector2* firstUvs = from.Uvs, lastUvs = to.Uvs)
                        {
                            sections[0] = new NativeFace.FigureSection((nint)indices, blendNormals ? (nint)firstNormals : 0, (nint)firstUvs);
                            sections[1] = new NativeFace.FigureSection(0, (nint)lastNormals, (nint)lastUvs);
                            NativeFace.Runtime->FitSection(output, sections, from.Indices.Length, chestSize);
                        }
                    }
                }
            }
        }

        void Register(XxFrame frame)
        {
            frames.TryAdd(frame.Name, frame);

            foreach (XxFrame childFrame in frame.Children)
                Register(childFrame);
        }
    }

    private static XxVertex[]? Vertices(XxFrame frame, SviFigureFormat.Section section)
    {
        // Card overrides can change a surface's topology.
        if ((uint)section.Surface >= frame.Surfaces.Length)
            return null;

        XxVertex[] vertices = frame.Surfaces[section.Surface].Vertices;

        return section.Indices.Length == vertices.Length && section.Indices.All(meshVertexIndex => meshVertexIndex < vertices.Length) ? vertices : null;
    }

    internal readonly record struct ApplyResult(XxModel Model, bool AllSectionsMatched);
}