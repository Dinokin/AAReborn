using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Archives;
using AAReborn.Storage.Installation;

namespace AAReborn.AssetLoading;

public partial class Assets
{
    internal byte[]? ReadMember(string pack, string name) => ReadMember(pack, name, false);

    internal byte[]? ReadSharedMember(string pack, string name, bool optional = false) => ReportIfMissing(_installation?.Read(pack, name, true), name, pack, optional);

    internal byte[]? ReadOptionalMember(string pack, string name) => ReadMember(pack, name, true);

    internal byte[]? ReadMember(string pack, string name, bool optional) => ReportIfMissing(_installation?.Read(pack, name), name, pack, optional);

    internal byte[]? ReadPackedMember(string pack, string name) => ReportIfMissing(_installation?.ReadPackedMember(pack, name), name, pack);

    internal IEnumerable<string> PackedMemberNames(string pack, bool exact = true) => _installation?.PackedMemberNames(pack, exact) ?? [];

    internal byte[]? ReadPersonalityResource(int personality, PersonalityResourceKind kind) => Personalities.Resolve(personality, kind) is { } resource ? ReadSharedMember(resource.Pack, resource.Member) : null;

    internal byte[]? ReadRegisteredMember(string packPrefix, string name) => ReadRegisteredMember(packPrefix, name, false);

    internal byte[]? ReadRegisteredMember(string packPrefix, string name, bool optional) => ReportIfMissing(_installation?.ReadRegisteredMember(packPrefix, name), name, optional: optional);

    internal byte[]? ReadSharedRegisteredMember(string packPrefix, string name, bool optional = false) => ReportIfMissing(_installation?.ReadRegisteredMember(packPrefix, name, true), name, optional: optional);

    internal IEnumerable<string> MemberPacks(string packPrefix, string name) => _installation?.MemberPacks(packPrefix, name) ?? [];

    internal IEnumerable<string> MemberNames(string packPrefix) => _installation?.MemberNames(packPrefix) ?? [];

    private sealed partial class Installation
    {
        private const string StockArchive = "00_Data.ppx";
        private readonly string _backgroundDirectory;

        internal byte[]? ReadOverride(string pack, string member) => ReadLooseMember(pack, member) ?? (_packed.HasOverride(pack, member, StockArchive) ? _packed.Read(pack, member).Bytes : null);

        public byte[]? Read(string pack, string member) => Read(pack, member, false);

        private byte[]? ReadLooseOrBackground(string pack, string member, bool shareBytes)
        {
            if (ReadLooseMember(pack, member, shareBytes) is { } loose)
                return loose;

            if (pack == RoomArtworkPack && !_packed.HasOverride(pack, member, StockArchive))
            {
                string? path = ResolveLoosePath(_backgroundDirectory, Path.ChangeExtension(member, ".png"));

                if (path is not null && ReadLoose(path, shareBytes: shareBytes) is { } background)
                    return background;
            }

            return null;
        }

        internal byte[]? Read(string pack, string member, bool shareBytes)
        {
            if (ReadLooseOrBackground(pack, member, shareBytes) is { } loose)
            {
                Recording?.RecordMember(pack, member, loose, null);

                return loose;
            }

            PpxAssetIndex.MemberRead packed = _packed.Read(pack, member, shareBytes);
            byte[]? bytes = packed.Bytes ?? _retail.Read(pack, member, shareBytes);
            Recording?.RecordMember(pack, member, bytes, packed.Bytes is null ? null : packed.Md5);

            return bytes;
        }

        public byte[]? ReadPackedMember(string pack, string member) => _packed.Read(pack, member).Bytes ?? _retail.Read(pack, member);

        public byte[]? ReadRegisteredMember(string packPrefix, string name, bool shareBytes = false)
        {
            foreach (string pack in MemberPacks(packPrefix, name))
            {
                if (Read(pack, name, shareBytes) is { } bytes)
                    return bytes;
            }

            return null;
        }

        public IEnumerable<string> MemberPacks(string packPrefix, string name)
        {
            IEnumerable<string> packedPacks = _packed.FindPacks(packPrefix, name);
            IEnumerable<string> retailPacks = _retail.Packs(packPrefix);

            IEnumerable<string> packs = LooseMemberPacks(packPrefix, name).Concat(packedPacks).Concat(retailPacks).Distinct(StringComparer.OrdinalIgnoreCase);

            return Recording?.RecordPacks(packPrefix, name, packs) ?? packs;
        }

        public IEnumerable<string> MemberNames(string packPrefix)
        {
            IEnumerable<string> roots =
            [
                DataPath,
                .. EnabledSets()
            ];

            foreach (string root in roots)
            {
                foreach (string directory in Files.DirectoriesIn(root))
                {
                    if (Path.GetFileName(directory).StartsWith(packPrefix, StringComparison.OrdinalIgnoreCase))
                        foreach (string path in Files.FilesIn(directory))
                            yield return Path.GetFileName(path);
                }
            }

            foreach (string name in PackedMemberNames(packPrefix, false))
                yield return name;
        }

        public IEnumerable<string> PackedMemberNames(string packPrefix, bool exact)
        {
            foreach (string name in _packed.MemberNames(packPrefix, exact))
                yield return name;

            foreach (string name in _retail.MemberNames(packPrefix, exact))
                yield return name;
        }
    }
}