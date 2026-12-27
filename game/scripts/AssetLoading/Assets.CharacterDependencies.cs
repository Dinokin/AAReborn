using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Hashing;
using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Textures;

namespace AAReborn.AssetLoading;

public partial class Assets
{
    [ThreadStatic] private static CharacterDependencies? Recording;

    internal sealed class CharacterDependencies
    {
        private const int MaximumEntries = 32768;
        private readonly Dictionary<Source, UInt128> _inputs = [];

        internal static void Track(CharacterDependencies? dependencies)
        {
            Recording = dependencies;
        }

        internal void RecordMember(string pack, string name, byte[]? bytes, UInt128? indexed)
        {
            Record(new Source(Kind.Archive, pack, name), bytes, indexed);
        }

        internal void RecordData(string relative, byte[]? bytes)
        {
            Record(new Source(Kind.Data, "", relative), bytes);
        }

        internal static void InvalidateLooseFiles()
        {
            if (Instance?._installation is not { } installation)
                return;

            // Imports only add missing files. The caller's path casing can differ from a card's.
            foreach (KeyValuePair<Source, Lazy<UInt128>> entry in installation.Revisions)
            {
                if (entry.Key.Kind == Kind.Data && (!entry.Value.IsValueCreated || entry.Value.Value == 0))
                    installation.Revisions.TryRemove(entry);
            }
        }

        internal IEnumerable<string> RecordPacks(string prefix, string member, IEnumerable<string> packs)
        {
            var source = new Source(Kind.Packs, prefix, member);

            if (_inputs.ContainsKey(source))
                return packs;

            string[] names = [.. packs];
            Record(source, null, PackDigest(names));

            return names;
        }

        internal void RecordPattern(int slot, int pattern, bool skirt, AssetFile? file)
        {
            Record(new Source(skirt ? Kind.Skirt : Kind.Underwear, slot.ToString(CultureInfo.InvariantCulture), pattern.ToString(CultureInfo.InvariantCulture)), null, PatternDigest(file));
        }

        private void Record(Source source, byte[]? bytes, UInt128? indexed = null)
        {
            ref UInt128 revision = ref CollectionsMarshal.GetValueRefOrAddDefault(_inputs, source, out bool recorded);

            if (recorded)
                return;

            revision = indexed ?? Digest(bytes);

            // A file may be installed between the loose read and recording its absence.
            if (source.Kind == Kind.Data && bytes is null)
                return;

            Instance._installation!.Revisions.GetOrAdd(source, static (_, digest) => new Lazy<UInt128>(digest), revision);
        }

        internal static UInt128 PatternDigest(AssetFile? file) =>
            // Images without a signature use the winning file's extension to select the decoder.
            file is null ? 0 : XxHash128.HashToUInt128(file.Bytes, TextureFormat.ExtensionPriority(Path.GetExtension(file.Name.AsSpan())));

        internal static UInt128 PackDigest(IEnumerable<string> packs)
        {
            var hash = new XxHash128();

            foreach (string pack in packs)
            {
                hash.Append(MemoryMarshal.AsBytes(pack.AsSpan()));
                hash.Append("\0\0"u8);
            }

            return hash.GetCurrentHashAsUInt128();
        }

        internal static UInt128 Digest(byte[]? bytes) => bytes is null ? 0 : XxHash128.HashToUInt128(bytes);

        internal void Write(BinaryWriter writer)
        {
            if (_inputs.Count > MaximumEntries)
                throw new InvalidDataException("Too many character asset dependencies.");

            writer.Write(_inputs.Count);

            foreach ((Source source, UInt128 revision) in _inputs)
            {
                writer.Write((byte)source.Kind);
                writer.Write(source.Pack);
                writer.Write(source.Name);
                writer.Write((ulong)revision);
                writer.Write((ulong)(revision >> 64));
            }
        }

        internal static void Validate(BinaryReader reader)
        {
            Installation installation = Instance._installation!;
            int count = reader.ReadInt32();

            if ((uint)count > MaximumEntries)
                throw new InvalidDataException();

            for (var index = 0; index < count; index++)
            {
                var source = new Source((Kind)reader.ReadByte(), reader.ReadString(), reader.ReadString());
                UInt128 saved = reader.ReadUInt64() | ((UInt128)reader.ReadUInt64() << 64);

                Lazy<UInt128> revision = installation.Revisions.GetOrAdd(source, FirstUse, installation);
                UInt128 current;

                try
                {
                    current = revision.Value;
                }
                catch
                {
                    // A transient read failure must not poison later attempts for this installation.
                    installation.Revisions.TryRemove(new KeyValuePair<Source, Lazy<UInt128>>(source, revision));

                    throw;
                }

                if (current != saved)
                    throw new InvalidDataException("Character asset changed.");
            }

            // Concurrent Campus workers may encounter the same archive member on their first load.
            static Lazy<UInt128> FirstUse(Source key, Installation mounted)
            {
                return new Lazy<UInt128>(() => mounted.Revision(key));
            }
        }

        internal enum Kind : byte
        {
            Archive = 1,
            Data = 2,
            Packs = 3,
            Skirt = 4,
            Underwear = 5
        }

        internal readonly record struct Source(Kind Kind, string Pack, string Name);
    }

    private sealed partial class Installation
    {
        internal ConcurrentDictionary<CharacterDependencies.Source, Lazy<UInt128>> Revisions { get; }

        private void InvalidatePatternRevisions()
        {
            foreach (KeyValuePair<CharacterDependencies.Source, Lazy<UInt128>> revision in Revisions)
            {
                if (revision.Key.Kind is CharacterDependencies.Kind.Skirt or CharacterDependencies.Kind.Underwear)
                    Revisions.TryRemove(revision);
            }
        }

        internal UInt128 Revision(CharacterDependencies.Source source)
        {
            switch (source.Kind)
            {
                case CharacterDependencies.Kind.Archive:
                    // The PPX index carries the decoded member digest. Loose files still take priority.
                    if (ReadLooseOrBackground(source.Pack, source.Name, true) is { } loose)
                        return CharacterDependencies.Digest(loose);

                    return _packed.MemberDigest(source.Pack, source.Name) ?? CharacterDependencies.Digest(_retail.Read(source.Pack, source.Name, true));

                case CharacterDependencies.Kind.Data:
                    return CharacterDependencies.Digest(ReadDataFile(source.Name, true));

                case CharacterDependencies.Kind.Packs:
                    return CharacterDependencies.PackDigest(MemberPacks(source.Pack, source.Name));

                case CharacterDependencies.Kind.Skirt:
                case CharacterDependencies.Kind.Underwear:
                    var slot = int.Parse(source.Pack, CultureInfo.InvariantCulture);
                    var pattern = int.Parse(source.Name, CultureInfo.InvariantCulture);

                    return CharacterDependencies.PatternDigest(ReadClothingPattern(slot, pattern, source.Kind == CharacterDependencies.Kind.Skirt, true));

                default:
                    throw new InvalidDataException();
            }
        }
    }
}