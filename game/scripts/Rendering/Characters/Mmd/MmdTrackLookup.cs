using System.Runtime.InteropServices;
using AAReborn.Formats.Mmd;

namespace AAReborn.Rendering.Characters.Mmd;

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
    internal bool HasMorphs => motion.Morphs.Count != 0;

    internal VmdMotion.Track? Bone(string name, string? alias = null, string? alternate = null)
    {
        _bones ??= new Catalog<VmdMotion.Track>(motion.Bones, IsActive, Equivalent);

        return Find(_bones, MmdChannelKind.Bone, new Names(name, alias, alternate));
    }

    internal VmdMotion.MorphTrack? Morph(string name, string? alias = null, string? alternate = null)
    {
        _morphs ??= new Catalog<VmdMotion.MorphTrack>(motion.Morphs, IsActive, Equivalent);

        return Find(_morphs, MmdChannelKind.Morph, new Names(name, alias, alternate));
    }

    internal VmdMotion.IkTrack? Ik(string name, string? alias = null, string? alternate = null)
    {
        _ik ??= new Catalog<VmdMotion.IkTrack>(motion.Ik, IsActive, Equivalent);

        return Find(_ik, MmdChannelKind.Ik, new Names(name, alias, alternate));
    }

    private T? Find<T>(Catalog<T> catalog, MmdChannelKind kind, Names names) where T : class
    {
        string normalized = MmdTrackNames.Normalize(names.Name);

        string? english = kind switch
        {
            MmdChannelKind.Bone or MmdChannelKind.Ik => MmdTrackNames.EnglishBone(normalized),
            MmdChannelKind.Morph => null,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        ReadOnlySpan<string?> declared =
        [
            names.Name,
            names.Alias,
            names.Alternate,
            english
        ];

        Span<int> heads = stackalloc int[declared.Length];
        var headCount = 0;

        if (catalog.Heads.TryGetValue(normalized, out int primaryHead))
            heads[headCount++] = primaryHead;

        foreach (string? alternative in declared[1..])
        {
            if (alternative is not null && catalog.Heads.TryGetValue(MmdTrackNames.Normalize(alternative), out int head) && !heads[..headCount].Contains(head))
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

    internal static bool IsActive(VmdMotion.Track track) => track.HasRotation || track.HasTranslation;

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

    private static bool Equivalent(VmdMotion.Track left, VmdMotion.Track right)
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

    private static unsafe bool Equivalent(VmdMotion.MorphTrack left, VmdMotion.MorphTrack right)
    {
        fixed (VmdMotion.Key<float>* first = left.Keys)
        {
            fixed (VmdMotion.Key<float>* second = right.Keys)
            {
                return NativeMmd.Runtime->SameMorph(new VmdMotion.TrackView((nint)first, left.Keys.Length), new VmdMotion.TrackView((nint)second, right.Keys.Length)) != 0;
            }
        }
    }

    private static unsafe bool Equivalent(VmdMotion.IkTrack left, VmdMotion.IkTrack right)
    {
        fixed (VmdMotion.Key<bool>* first = left.Keys)
        {
            fixed (VmdMotion.Key<bool>* second = right.Keys)
            {
                return NativeMmd.Runtime->SameIk(new VmdMotion.TrackView((nint)first, left.Keys.Length), new VmdMotion.TrackView((nint)second, right.Keys.Length)) != 0;
            }
        }
    }

    private readonly record struct Names(string Name, string? Alias, string? Alternate);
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
                string normalized = MmdTrackNames.Normalize(name);
                ref int head = ref CollectionsMarshal.GetValueRefOrAddDefault(Heads, normalized, out bool exists);
                Channels[index] = new Candidate<T>(name, track, isActive(track), exists ? head : -1);
                head = index++;
            }
        }
    }
}