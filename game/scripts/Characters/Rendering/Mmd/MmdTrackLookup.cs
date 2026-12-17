using System.Runtime.InteropServices;
using System.Text;
using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal enum MmdChannelKind
{
    Bone,
    Morph,
    Ik
}

internal readonly record struct MmdSourceChannel(MmdChannelKind Kind, string Name);

internal sealed class MmdTrackLookup(VmdMotion motion)
{
    private const int NormalizedPriority = 4;
    private const int InactivePriority = 8;
    private readonly HashSet<MmdSourceChannel> _conflicts = [];
    private readonly HashSet<MmdSourceChannel> _resolved = [];
    private Catalog<VmdMotion.Track>? _bones;
    private Catalog<VmdMotion.IkTrack>? _ik;
    private Catalog<VmdMotion.MorphTrack>? _morphs;

    internal IReadOnlySet<MmdSourceChannel> Resolved => _resolved;
    internal IReadOnlySet<MmdSourceChannel> Conflicts => _conflicts;
    internal string ModelName => motion.ModelName;

    internal VmdMotion.Track? Bone(string name, string? alias = null, string? alternate = null)
    {
        _bones ??= new Catalog<VmdMotion.Track>(motion.Bones, IsActive, SameBone);

        return Find(_bones, MmdChannelKind.Bone, new Names(name, alias, alternate, EnglishBone(name)));
    }

    internal VmdMotion.MorphTrack? Morph(string name, string? alias = null, string? alternate = null)
    {
        _morphs ??= new Catalog<VmdMotion.MorphTrack>(motion.Morphs, IsActive, SameMorph);

        return Find(_morphs, MmdChannelKind.Morph, new Names(name, alias, alternate, null));
    }

    internal VmdMotion.IkTrack? Ik(string name, string? alias = null, string? alternate = null)
    {
        _ik ??= new Catalog<VmdMotion.IkTrack>(motion.Ik, IsActive, SameIk);

        return Find(_ik, MmdChannelKind.Ik, new Names(name, alias, alternate, EnglishBone(name)));
    }

    private T? Find<T>(Catalog<T> catalog, MmdChannelKind kind, Names names) where T : class
    {
        ReadOnlySpan<string?> declared = [names.Name, names.Alias, names.Alternate, names.English];
        Span<int> heads = stackalloc int[declared.Length];
        var headCount = 0;

        foreach (string? declaredName in declared)
        {
            if (declaredName is not null && catalog.Heads.TryGetValue(Normalize(declaredName), out int head) && !heads[..headCount].Contains(head))
                heads[headCount++] = head;
        }

        Candidate<T> best = default;
        int bestPriority = int.MaxValue;

        foreach (int head in heads[..headCount])
        {
            for (int index = head; index >= 0; index = catalog.Channels[index].Next)
            {
                ref readonly Candidate<T> candidate = ref catalog.Channels[index];
                int spelling = declared.IndexOf(candidate.Name);
                int priority = (spelling < 0 ? NormalizedPriority : spelling) + (candidate.Active ? 0 : InactivePriority);

                if (priority < bestPriority || (priority == bestPriority && string.CompareOrdinal(candidate.Name, best.Name) < 0))
                {
                    best = candidate;
                    bestPriority = priority;
                }
            }
        }

        if (best.Track is null)
            return null;

        foreach (int head in heads[..headCount])
        {
            for (int index = head; index >= 0; index = catalog.Channels[index].Next)
            {
                ref readonly Candidate<T> candidate = ref catalog.Channels[index];
                var source = new MmdSourceChannel(kind, candidate.Name);

                if (_resolved.Add(source) && candidate.Active && candidate.Name != best.Name && !catalog.Equivalent(best.Track, candidate.Track))
                    _conflicts.Add(source);
            }
        }

        return best.Track;
    }

    internal static string Normalize(string name)
    {
        for (var index = 0; index < name.Length; index++)
        {
            if (WidthVariant(name[index]))
                return NormalizeWidth(name, index);
        }

        return name;
    }

    internal static bool IsKnownBody(string name)
    {
        string normalized = Normalize(name);

        if (normalized.Length == 0)
            return false;

        if (EnglishBone(normalized) is not null)
            return true;

        if (normalized is not [.., '_', 'L' or 'R'])
            return normalized is "master" or "center" or "groove" or "waist" or "lower body" or "upper body" or "upper body2" or "upper body3" or "neck" or "head";

        return normalized[..^2] switch
        {
            "shoulder" or "shoulderP" or "shoulderC" or "arm" or "arm twist" or "arm twist1" or "arm twist2" or "arm twist3" or "elbow" or "wrist" => true,
            "wrist twist" or "wrist twist1" or "wrist twist2" or "wrist twist3" or "leg" or "leg D" or "knee" or "knee D" or "ankle" or "ankle D" => true,
            "waist cancel" or "leg IK parent" or "leg IK" or "toe IK" or "toe EX" or "toe" or "elbow_IK" => true,
            "thumb0" or "thumb1" or "thumb2" or "fore1" or "fore2" or "fore3" or "middle1" or "middle2" or "middle3" or "ring1" or "ring2" or "ring3" or "little1" or "little2" or "little3" => true,
            _ => false
        };
    }

    internal static bool IsKnownIk(string name)
    {
        string normalized = Normalize(name);

        return normalized switch
        {
            ['左' or '右', ..] => normalized[1..] is "足IK" or "つま先IK",
            [.., '_', 'L' or 'R'] => normalized[..^2] is "leg IK" or "toe IK" or "elbow_IK",
            _ => false
        };
    }

    private static bool WidthVariant(char character) => character is >= '０' and <= '９' or >= 'Ａ' and <= 'Ｚ' or >= 'ａ' and <= 'ｚ' or >= 'ｦ' and <= 'ﾟ';

    private static string NormalizeWidth(string name, int start)
    {
        StringBuilder normalized = new StringBuilder(name.Length).Append(name.AsSpan(0, start));
        int index = start;

        while (index < name.Length)
        {
            if (!WidthVariant(name[index]))
            {
                normalized.Append(name[index++]);

                continue;
            }

            int end = index + 1;

            while (end < name.Length && WidthVariant(name[end]))
                end++;

            normalized.Append(name[index..end].Normalize(NormalizationForm.FormKC));
            index = end;
        }

        return normalized.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string? EnglishBone(string name)
    {
        string canonical = Normalize(name);

        string? exact = canonical switch
        {
            "全ての親" => "master",
            "センター" => "center",
            "グルーブ" => "groove",
            "腰" => "waist",
            "下半身" => "lower body",
            "上半身" => "upper body",
            "上半身2" => "upper body2",
            "上半身3" => "upper body3",
            "首" => "neck",
            "頭" => "head",
            "両目" => "eyes",
            "あご" => "jaw",
            "舌" => "tongue",
            "腰キャンセル左" => "waist cancel_L",
            "腰キャンセル右" => "waist cancel_R",
            _ => null
        };

        if (exact is not null || canonical[0] is not ('左' or '右'))
            return exact;

        string joint = canonical[1..];

        string? translated = joint switch
        {
            "目" => "eye",
            "肩P" => "shoulderP",
            "肩" => "shoulder",
            "肩C" => "shoulderC",
            "腕" => "arm",
            "腕捩" or "腕捻" => "arm twist",
            "腕捩1" => "arm twist1",
            "腕捩2" => "arm twist2",
            "腕捩3" => "arm twist3",
            "ひじ" or "肘" => "elbow",
            "手捩" or "手捻" => "wrist twist",
            "手捩1" => "wrist twist1",
            "手捩2" => "wrist twist2",
            "手捩3" => "wrist twist3",
            "手首" => "wrist",
            "足" => "leg",
            "足D" => "leg D",
            "ひざ" or "膝" => "knee",
            "ひざD" or "膝D" => "knee D",
            "足首" => "ankle",
            "足首D" => "ankle D",
            "足IK親" => "leg IK parent",
            "足IK" => "leg IK",
            "つま先IK" => "toe IK",
            "つま先" => "toe",
            "足先EX" => "toe EX",
            _ => EnglishFinger(joint)
        };

        return translated is null ? null : translated + (canonical[0] == '左' ? "_L" : "_R");
    }

    private static string? EnglishFinger(string name)
    {
        if (name is not [.., >= '0' and <= '3'])
            return null;

        string? finger = name[..^1] switch
        {
            "親指" => "thumb",
            "人指" => "fore",
            "中指" => "middle",
            "薬指" => "ring",
            "小指" => "little",
            _ => null
        };

        return finger is null ? null : finger + name[^1];
    }

    internal static bool IsActive(VmdMotion.Track track)
    {
        foreach (VmdMotion.Key<VmdMotion.BoneKey> key in track.Keys)
        {
            VmdMotion.BonePose pose = key.Sample.Pose;

            if (pose.Position != Vector3.Zero || pose.Rotation.X != 0 || pose.Rotation.Y != 0 || pose.Rotation.Z != 0)
                return true;
        }

        return false;
    }

    internal static bool IsActive(VmdMotion.MorphTrack track)
    {
        foreach (VmdMotion.Key<float> key in track.Keys)
        {
            if (key.Sample != 0)
                return true;
        }

        return false;
    }

    internal static bool IsActive(VmdMotion.IkTrack track)
    {
        foreach (VmdMotion.Key<bool> key in track.Keys)
        {
            if (!key.Sample)
                return true;
        }

        return false;
    }

    private static bool SameBone(VmdMotion.Track left, VmdMotion.Track right)
    {
        ReadOnlySpan<VmdMotion.Key<VmdMotion.BoneKey>> firstKeys = left.Keys;
        ReadOnlySpan<VmdMotion.Key<VmdMotion.BoneKey>> secondKeys = right.Keys;

        if (SamePose(firstKeys[0].Sample.Pose, secondKeys[0].Sample.Pose) && IsConstant(firstKeys) && IsConstant(secondKeys))
            return true;

        if (firstKeys.Length != secondKeys.Length)
            return false;

        for (var index = 0; index < firstKeys.Length; index++)
        {
            ref readonly VmdMotion.Key<VmdMotion.BoneKey> first = ref firstKeys[index];
            ref readonly VmdMotion.Key<VmdMotion.BoneKey> second = ref secondKeys[index];

            if (first.Frame != second.Frame || !SamePose(first.Sample.Pose, second.Sample.Pose))
                return false;

            if (index > 0 && !SamePose(firstKeys[index - 1].Sample.Pose, first.Sample.Pose) && first.Sample.Curves != second.Sample.Curves)
                return false;
        }

        return true;
    }

    private static bool IsConstant(ReadOnlySpan<VmdMotion.Key<VmdMotion.BoneKey>> keys)
    {
        foreach (ref readonly VmdMotion.Key<VmdMotion.BoneKey> key in keys[1..])
        {
            if (!SamePose(keys[0].Sample.Pose, key.Sample.Pose))
                return false;
        }

        return true;
    }

    private static bool SamePose(VmdMotion.BonePose first, VmdMotion.BonePose second) => first.Position == second.Position && (first.Rotation == second.Rotation || first.Rotation == -second.Rotation);

    private static bool SameMorph(VmdMotion.MorphTrack left, VmdMotion.MorphTrack right)
    {
        foreach (ref readonly VmdMotion.Key<float> key in left.Keys)
        {
            if (!Mathf.IsEqualApprox(key.Sample, right.Sample(key.Frame)))
                return false;
        }

        foreach (ref readonly VmdMotion.Key<float> key in right.Keys)
        {
            if (!Mathf.IsEqualApprox(key.Sample, left.Sample(key.Frame)))
                return false;
        }

        return true;
    }

    private static bool SameIk(VmdMotion.IkTrack left, VmdMotion.IkTrack right)
    {
        foreach (ref readonly VmdMotion.Key<bool> key in left.Keys)
        {
            if (key.Sample != right.Sample(key.Frame))
                return false;
        }

        foreach (ref readonly VmdMotion.Key<bool> key in right.Keys)
        {
            if (key.Sample != left.Sample(key.Frame))
                return false;
        }

        return true;
    }

    private readonly record struct Names(string Name, string? Alias, string? Alternate, string? English);
    private readonly record struct Candidate<T>(string Name, T Track, bool Active, int Next) where T : class;

    private sealed class Catalog<T> where T : class
    {
        internal readonly Candidate<T>[] Channels;
        internal readonly Func<T, T, bool> Equivalent;
        internal readonly Dictionary<string, int> Heads;

        internal Catalog(IReadOnlyDictionary<string, T> source, Func<T, bool> isActive, Func<T, T, bool> equivalent)
        {
            Equivalent = equivalent;
            Heads = new Dictionary<string, int>(source.Count, StringComparer.Ordinal);
            Channels = new Candidate<T>[source.Count];
            var index = 0;

            foreach ((string name, T track) in source)
            {
                string normalized = Normalize(name);
                ref int head = ref CollectionsMarshal.GetValueRefOrAddDefault(Heads, normalized, out bool exists);
                Channels[index] = new Candidate<T>(name, track, isActive(track), exists ? head : -1);
                head = index++;
            }
        }
    }
}