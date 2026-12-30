using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.Mmd;

namespace AAReborn.Rendering.Poser.Motion;

internal sealed class MmdCoverage
{
    private readonly Dictionary<PoserTrackAsset, Source> _sources = [];

    internal void UseBody(PoserTrackAsset asset, MmdTrackLookup lookup)
    {
        _sources.Add(asset, new Source
        {
            Assigned = MotionChannels.Body,
            Body = lookup
        });
    }

    internal MmdTrackLookup UseFace(PoserTrackAsset asset, MotionChannels channel)
    {
        if (!_sources.TryGetValue(asset, out Source? source))
        {
            source = new Source();
            _sources.Add(asset, source);
        }

        source.Assigned |= channel;

        return source.Face ??= new MmdTrackLookup(asset.Motion!);
    }

    internal string[] Report()
    {
        var report = new List<string>();

        foreach ((PoserTrackAsset asset, Source source) in _sources)
            AddCoverage(report, asset, source);

        return [.. report];
    }

    private static void AddCoverage(List<string> report, PoserTrackAsset asset, Source source)
    {
        SortedDictionary<MmdCoverageKind, SortedSet<string>>? grouped = null;
        VmdMotion motion = asset.Motion!;

        foreach ((string name, VmdMotion.Track track) in motion.Bones)
        {
            if (MmdTrackLookup.IsActive(track))
                Add(new MmdSourceChannel(MmdChannelKind.Bone, name));
        }

        foreach ((string name, VmdMotion.MorphTrack track) in motion.Morphs)
        {
            if (MmdTrackLookup.IsActive(track))
                Add(new MmdSourceChannel(MmdChannelKind.Morph, name));
        }

        foreach ((string name, VmdMotion.IkTrack track) in motion.Ik)
        {
            if (MmdTrackLookup.IsActive(track))
                Add(new MmdSourceChannel(MmdChannelKind.Ik, name));
        }

        if (grouped == null)
            return;

        string file = Path.GetFileName(asset.Source);

        foreach ((MmdCoverageKind kind, SortedSet<string> names) in grouped)
        {
            string label = kind switch
            {
                MmdCoverageKind.Unrecognized => "Unrecognized tracks",
                MmdCoverageKind.MissingChannel => "No compatible character channel",
                MmdCoverageKind.ConflictingAliases => "Conflicting aliases",
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };

            report.Add($"{label} in {file}: {string.Join(", ", names)}");
        }

        void Add(MmdSourceChannel channel)
        {
            MmdCoverageKind kind;

            if (source.Body?.Conflicts.Contains(channel) == true || source.Face?.Conflicts.Contains(channel) == true)
                kind = MmdCoverageKind.ConflictingAliases;
            else if (source.Body?.Resolved.Contains(channel) == true || source.Face?.Resolved.Contains(channel) == true || (channel.Kind != MmdChannelKind.Morph && IsPhysicsChannel(channel.Name)))
                return;
            else if (ClassifyUnbound(channel, source.Assigned) is { } unbound)
                kind = unbound;
            else
                return;

            grouped ??= [];

            if (!grouped.TryGetValue(kind, out SortedSet<string>? names))
            {
                names = new SortedSet<string>(StringComparer.Ordinal);
                grouped.Add(kind, names);
            }

            names.Add(channel.Name.Length != 0
                ? channel.Name
                : channel.Kind switch
                {
                    MmdChannelKind.Bone => "(unnamed bone)",
                    MmdChannelKind.Morph => "(unnamed morph)",
                    MmdChannelKind.Ik => "(unnamed IK switch)",
                    _ => throw new ArgumentOutOfRangeException(nameof(channel))
                });
        }
    }

    private static MmdCoverageKind? ClassifyUnbound(MmdSourceChannel channel, MotionChannels assigned)
    {
        if (channel.Kind == MmdChannelKind.Morph)
        {
            bool lip = MmdFaceMotion.IsKnownLip(channel.Name);
            bool expression = MmdFaceMotion.IsKnownExpression(channel.Name);

            if ((lip && (assigned & MotionChannels.Lips) != 0) || (expression && (assigned & MotionChannels.Expression) != 0))
                return MmdCoverageKind.MissingChannel;

            return lip || expression ? null : MmdCoverageKind.Unrecognized;
        }

        if (channel.Kind == MmdChannelKind.Bone && MmdFaceMotion.IsKnownGaze(channel.Name))
            return (assigned & MotionChannels.Gaze) != 0 ? MmdCoverageKind.MissingChannel : null;

        if (channel.Kind == MmdChannelKind.Ik ? MmdTrackNames.IsKnownIk(channel.Name) : MmdTrackNames.IsKnownBody(channel.Name))
            return (assigned & MotionChannels.Body) != 0 ? MmdCoverageKind.MissingChannel : null;

        return MmdCoverageKind.Unrecognized;
    }

    private static bool IsPhysicsChannel(string name)
    {
        string normalized = MmdTrackNames.Normalize(name);

        if (normalized == "タイ" || normalized.AsSpan().IndexOfAny("髪袖") >= 0)
            return true;

        ReadOnlySpan<string> japanese =
        [
            "スカート",
            "リボン",
            "ケープ",
            "マント",
            "アクセサリ"
        ];

        foreach (string family in japanese)
        {
            if (normalized.Contains(family, StringComparison.Ordinal))
                return true;
        }

        ReadOnlySpan<string> english =
        [
            "hair",
            "skirt",
            "ribbon",
            "cape",
            "cloak",
            "sleeve",
            "accessory",
            "outfit"
        ];

        foreach (string family in english)
        {
            if (HasFamilyName(normalized, family))
                return true;
        }

        return false;
    }

    private static bool HasFamilyName(string name, string family)
    {
        for (var start = 0; start <= name.Length - family.Length;)
        {
            int index = name.IndexOf(family, start, StringComparison.OrdinalIgnoreCase);

            if (index < 0)
                return false;

            int end = index + family.Length;
            bool beginsPart = index == 0 || !char.IsAsciiLetter(name[index - 1]) || (char.IsAsciiLetterLower(name[index - 1]) && char.IsAsciiLetterUpper(name[index]));
            bool endsPart = end == name.Length || !char.IsAsciiLetter(name[end]) || (char.IsAsciiLetterUpper(name[end]) && char.IsAsciiLetterLower(name[end - 1]));

            if (beginsPart && endsPart)
                return true;

            start = index + 1;
        }

        return false;
    }

    private enum MmdCoverageKind
    {
        Unrecognized,
        MissingChannel,
        ConflictingAliases
    }

    private sealed class Source
    {
        internal MotionChannels Assigned;
        internal MmdTrackLookup? Body;
        internal MmdTrackLookup? Face;
    }
}