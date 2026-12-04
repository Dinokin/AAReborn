using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Ui.Creator;

internal enum MeshRegion : byte
{
    Unclassified,
    Head,
    Neck,
    Torso,
    Arms,
    Hands,
    Hips,
    Legs,
    Feet,
    ArmsAndHands,
    LegsAndFeet,
    Multiple
}

internal static class CreatorMeshRegion
{
    internal static ReadOnlySpan<MeshRegion> DisplayOrder => [MeshRegion.Head, MeshRegion.Neck, MeshRegion.Torso, MeshRegion.Arms, MeshRegion.Hands, MeshRegion.ArmsAndHands, MeshRegion.Hips, MeshRegion.Legs, MeshRegion.Feet, MeshRegion.LegsAndFeet, MeshRegion.Multiple, MeshRegion.Unclassified];

    internal static string Title(MeshRegion region)
    {
        return region switch
        {
            MeshRegion.Head => "Head",
            MeshRegion.Neck => "Neck",
            MeshRegion.Torso => "Torso",
            MeshRegion.Arms => "Arms",
            MeshRegion.Hands => "Hands",
            MeshRegion.ArmsAndHands => "Arms and hands",
            MeshRegion.Hips => "Hips",
            MeshRegion.Legs => "Legs",
            MeshRegion.Feet => "Feet",
            MeshRegion.LegsAndFeet => "Legs and feet",
            MeshRegion.Multiple => "Multiple regions",
            MeshRegion.Unclassified => "Unclassified",
            _ => throw new ArgumentOutOfRangeException(nameof(region))
        };
    }

    internal static MeshRegion Classify(CharacterMeshPart part, Dictionary<XxFrame, MeshRegion> frameRegions)
    {
        if (!frameRegions.TryGetValue(part.Frame, out var region))
        {
            region = NamedRegion(part.Frame.Name);
            if (region == MeshRegion.Unclassified && part.Frame.Bones.Length > 0)
                region = WeightedRegion(part.Frame);
            frameRegions.Add(part.Frame, region);
        }

        var path = part.Path.AsSpan();
        while (region == MeshRegion.Unclassified)
        {
            int separator = path.LastIndexOf('/');
            if (separator < 0)
                break;

            path = path[..separator];
            region = NamedRegion(path[(path.LastIndexOf('/') + 1)..]);
        }

        return region;
    }

    private static MeshRegion WeightedRegion(XxFrame frame)
    {
        const float minimumKnownShare = 0.5f;
        const float dominantShare = 0.75f;
        const float pairedShare = 0.9f;
        const int influencesPerVertex = 4;
        const int boneIndexBits = 8;
        Span<MeshRegion> slots = stackalloc MeshRegion[byte.MaxValue + 1];
        slots.Clear();
        foreach (var bone in frame.Bones)
            if ((uint)bone.VertexBoneIndex < byte.MaxValue)
                slots[bone.VertexBoneIndex] = NamedRegion(bone.Name);

        Span<float> weights = stackalloc float[(int)MeshRegion.Feet + 1];
        weights.Clear();
        foreach (var surface in frame.Surfaces)
        {
            if (surface.Disabled)
                continue;

            foreach (var vertex in surface.Vertices)
            {
                for (int influence = 0; influence < influencesPerVertex; influence++)
                {
                    int slot = (byte)(vertex.BoneIndices >> (boneIndexBits * influence));
                    float weight = influence == influencesPerVertex - 1 ? 1 - vertex.Weights.X - vertex.Weights.Y - vertex.Weights.Z : vertex.Weights[influence];
                    if (slot != byte.MaxValue && weight > 0)
                        weights[(int)slots[slot]] += weight;
                }
            }
        }

        float known = 0;
        int strongest = (int)MeshRegion.Head;
        for (int region = strongest; region < weights.Length; region++)
        {
            known += weights[region];
            if (weights[region] > weights[strongest])
                strongest = region;
        }
        if (known == 0 || known < (known + weights[(int)MeshRegion.Unclassified]) * minimumKnownShare)
            return MeshRegion.Unclassified;
        if (weights[strongest] >= known * dominantShare)
            return (MeshRegion)strongest;
        if (weights[(int)MeshRegion.Legs] + weights[(int)MeshRegion.Feet] >= known * pairedShare)
            return MeshRegion.LegsAndFeet;
        if (weights[(int)MeshRegion.Arms] + weights[(int)MeshRegion.Hands] >= known * pairedShare)
            return MeshRegion.ArmsAndHands;

        return MeshRegion.Multiple;
    }

    private static MeshRegion NamedRegion(ReadOnlySpan<char> name)
    {
        bool joint = false;
        int marker = name.IndexOf('_');
        if (marker >= 0)
        {
            var suffix = name[(marker + 1)..];
            if (suffix.StartsWith("null_", StringComparison.OrdinalIgnoreCase))
                name = suffix[5..];
            else if (suffix.Length >= 2 && suffix[1] == '_' && suffix[0] is 'J' or 'O' or 'N')
            {
                joint = suffix[0] == 'J';
                name = suffix[2..];
            }
        }
        int length = 0;
        while (length < name.Length && char.IsAsciiLetter(name[length]))
            length++;
        if (length == 0 || length > 32)
            return MeshRegion.Unclassified;

        var token = name[..length];
        if (token[^1] is 'L' or 'R')
            token = token[..^1];
        Span<char> lower = stackalloc char[token.Length];
        token.ToLowerInvariant(lower);

        return (ReadOnlySpan<char>)lower switch
        {
            "head" or "face" or "hat" or "hair" or "kami" or "kao" or "atama" or "eye" or "ear" => MeshRegion.Head,
            "neck" or "kubi" or "eri" or "collar" or "necktie" or "scarf" => MeshRegion.Neck,
            "spin" or "spine" or "chest" or "mune" or "chiku" or "tikubi" or "torso" or "bura" or "bra" or "vest" or "shirt" or "sailor" or "blazer" => MeshRegion.Torso,
            "arm" or "upperarm" or "forearm" or "ude" or "hiji" or "kata" or "sode" or "sleeve" or "elbow" or "shoulder" => MeshRegion.Arms,
            "ko" when joint => MeshRegion.Hands,
            "hand" or "glove" or "finger" or "thumb" or "hito" or "naka" or "kusuri" or "oya" or "tekubi" => MeshRegion.Hands,
            "hip" or "hips" or "pelvis" or "kosi" or "koshi" or "kokan" or "siri" or "pantu" or "dan" or "ana" or "sk" or "sa" or "skirt" or "sukato" => MeshRegion.Hips,
            "leg" or "upleg" or "uplegdd" or "thigh" or "calf" or "shin" or "knee" or "hagi" or "hiza" or "momo" or "zubon" or "pants" or "asi" or "sock" or "socks" => MeshRegion.Legs,
            "foot" or "feet" or "toe" or "toes" or "shoe" or "shoes" or "boot" or "kutu" => MeshRegion.Feet,
            _ => MeshRegion.Unclassified
        };
    }
}
