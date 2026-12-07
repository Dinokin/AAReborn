using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private sealed record MmdBindingUsage(IReadOnlySet<MmdSourceChannel> Resolved, IReadOnlySet<MmdSourceChannel> Conflicts);

    private enum MmdCoverageKind
    {
        Unrecognized,
        MissingChannel,
        UnassignedSlot,
        ConflictingAliases,
        PhysicsOwned
    }

    private sealed class MmdSourceCoverage
    {
        internal readonly HashSet<PerformanceTrack> Assigned = [];
        internal readonly HashSet<MmdSourceChannel> Used = [];
        internal readonly HashSet<MmdSourceChannel> Conflicts = [];
    }

    private void UpdateMmdCoverage(Performer performer)
    {
        var sources = new Dictionary<string, Dictionary<VmdMotion, MmdSourceCoverage>>(StringComparer.Ordinal);
        foreach (var (slot, usage) in performer.TrackUsage)
        {
            var asset = _tracks[new(performer.Entry.Item.Id, slot)];
            if (!sources.TryGetValue(asset.Source, out var revisions))
            {
                revisions = [];
                sources.Add(asset.Source, revisions);
            }
            if (!revisions.TryGetValue(asset.Motion!, out var source))
            {
                source = new();
                revisions.Add(asset.Motion!, source);
            }

            source.Assigned.Add(slot);
            source.Used.UnionWith(usage.Resolved);
            source.Conflicts.UnionWith(usage.Conflicts);
        }

        var report = new List<string>();
        foreach (var (path, revisions) in sources)
            AddCoverage(report, Path.GetFileName(path), revisions);

        performer.Coverage = [.. report];
    }

    private static void AddCoverage(List<string> report, string file, Dictionary<VmdMotion, MmdSourceCoverage> revisions)
    {
        var grouped = new SortedDictionary<MmdCoverageKind, SortedSet<string>>();
        foreach (var (motion, source) in revisions)
        {
            foreach (var (name, track) in motion.Bones)
                if (MmdTrackLookup.IsActive(track))
                    Add(new(MmdChannelKind.Bone, name), source);
            foreach (var (name, track) in motion.Morphs)
                if (MmdTrackLookup.IsActive(track))
                    Add(new(MmdChannelKind.Morph, name), source);
            foreach (var (name, track) in motion.Ik)
                if (MmdTrackLookup.IsActive(track))
                    Add(new(MmdChannelKind.Ik, name), source);
        }

        foreach (var (kind, names) in grouped)
        {
            string label = kind switch
            {
                MmdCoverageKind.Unrecognized => "Unrecognized tracks",
                MmdCoverageKind.MissingChannel => "No compatible character channel",
                MmdCoverageKind.UnassignedSlot => "Tracks for an unassigned MMD slot",
                MmdCoverageKind.ConflictingAliases => "Conflicting aliases",
                MmdCoverageKind.PhysicsOwned => "Tracks left to Poser physics",
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            report.Add($"{label} in {file}: {string.Join(", ", names)}");
        }

        void Add(MmdSourceChannel channel, MmdSourceCoverage source)
        {
            MmdCoverageKind kind;
            if (source.Conflicts.Contains(channel))
                kind = MmdCoverageKind.ConflictingAliases;
            else if (source.Used.Contains(channel))
                return;
            else if (channel.Kind != MmdChannelKind.Morph && IsPhysicsChannel(channel.Name))
                kind = MmdCoverageKind.PhysicsOwned;
            else
                kind = ClassifyUnbound(channel, source.Assigned);

            if (!grouped.TryGetValue(kind, out var names))
            {
                names = new(StringComparer.Ordinal);
                grouped.Add(kind, names);
            }

            names.Add(channel.Name.Length != 0 ? channel.Name : channel.Kind switch
            {
                MmdChannelKind.Bone => "(unnamed bone)",
                MmdChannelKind.Morph => "(unnamed morph)",
                MmdChannelKind.Ik => "(unnamed IK switch)",
                _ => throw new ArgumentOutOfRangeException(nameof(channel))
            });
        }
    }

    private static MmdCoverageKind ClassifyUnbound(MmdSourceChannel channel, HashSet<PerformanceTrack> assigned)
    {
        if (channel.Kind == MmdChannelKind.Morph)
        {
            bool lip = MmdFaceMotion.IsKnownLip(channel.Name);
            bool expression = MmdFaceMotion.IsKnownExpression(channel.Name);
            if (lip && assigned.Contains(PerformanceTrack.Lips) || expression && assigned.Contains(PerformanceTrack.Expression))
                return MmdCoverageKind.MissingChannel;

            return lip || expression ? MmdCoverageKind.UnassignedSlot : MmdCoverageKind.Unrecognized;
        }
        if (channel.Kind == MmdChannelKind.Bone && MmdFaceMotion.IsKnownGaze(channel.Name))
            return assigned.Contains(PerformanceTrack.Gaze) ? MmdCoverageKind.MissingChannel : MmdCoverageKind.UnassignedSlot;
        if (channel.Kind == MmdChannelKind.Ik ? MmdTrackLookup.IsKnownIk(channel.Name) : MmdTrackLookup.IsKnownBody(channel.Name))
            return assigned.Contains(PerformanceTrack.Body) ? MmdCoverageKind.MissingChannel : MmdCoverageKind.UnassignedSlot;

        return MmdCoverageKind.Unrecognized;
    }

    private static bool IsPhysicsChannel(string name)
    {
        string normalized = MmdTrackLookup.Normalize(name);
        if (normalized.AsSpan().IndexOfAny("髪袖") >= 0)
            return true;

        ReadOnlySpan<string> japanese = ["スカート", "リボン", "ケープ", "マント", "アクセサリ"];
        foreach (string family in japanese)
            if (normalized.Contains(family, StringComparison.Ordinal))
                return true;

        ReadOnlySpan<string> english = ["hair", "skirt", "ribbon", "cape", "cloak", "sleeve", "accessory", "outfit"];
        foreach (string family in english)
            if (HasFamilyName(normalized, family))
                return true;

        return false;
    }

    private static bool HasFamilyName(string name, string family)
    {
        for (int start = 0; start <= name.Length - family.Length;)
        {
            int index = name.IndexOf(family, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                return false;
            int end = index + family.Length;
            bool beginsPart = index == 0 || !char.IsAsciiLetter(name[index - 1]) || char.IsAsciiLetterLower(name[index - 1]) && char.IsAsciiLetterUpper(name[index]);
            bool endsPart = end == name.Length || !char.IsAsciiLetter(name[end]) || char.IsAsciiLetterUpper(name[end]) && char.IsAsciiLetterLower(name[end - 1]);
            if (beginsPart && endsPart)
                return true;

            start = index + 1;
        }

        return false;
    }
}
