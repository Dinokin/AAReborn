using System.Globalization;
using System.Text;
using System.Text.Json;
using AAReborn.Content.Original;

namespace AAReborn.AssetLoading;

public partial class Assets
{
    private const string CreatorPersonalityDependency = "personality";
    private CreatorDependencyCapture? _creatorCapture;

    internal CreatorDependencyCapture CaptureCreatorDependencies() => new(this);

    internal OriginalPersonality? ReadCreatorPersonality(int id)
    {
        OriginalPersonality? personality = Personalities.Find(id);
        _creatorCapture?.Record(CreatorPersonalityDependency, "", id.ToString(CultureInfo.InvariantCulture), CreatorPersonalityBytes(personality));

        return personality;
    }

    private static byte[]? CreatorPersonalityBytes(OriginalPersonality? personality)
    {
        if (personality is null)
            return null;

        PersonalityFace face = personality.Face;

        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            personality.PresentationPack,
            personality.EditingPose,
            personality.CardPose,
            personality.StandingClip,
            face.Brow,
            face.Eyes,
            face.EyeOpenness,
            face.Mouth,
            face.MouthOpenness,
            face.MouthWidthMaximum,
            face.MouthWidthMinimum
        });
    }

    private byte[]? TrackCreatorRead(string kind, string pack, string member, byte[]? bytes)
    {
        _creatorCapture?.Record(kind, pack, member, bytes);

        return bytes;
    }

    private IEnumerable<string> TrackCreatorPacks(string prefix, string member, IEnumerable<string> packs)
    {
        if (_creatorCapture is null)
            return packs;

        string[] matchedPacks = packs.ToArray();
        _creatorCapture.Record("packs", prefix, member, EncodePackListing(matchedPacks));

        return matchedPacks;
    }

    internal byte[]? ReadCreatorDependency(CreatorAssetDependency dependency)
    {
        switch (dependency.Kind)
        {
            case "packedMember":
                return _installation?.ReadPackedMember(dependency.Pack, dependency.Member);
            case "member":
                return _installation?.Read(dependency.Pack, dependency.Member);
            case "registered":
                return _installation?.ReadRegisteredMember(dependency.Pack, dependency.Member);
            case "packs":
                return EncodePackListing(_installation?.MemberPacks(dependency.Pack, dependency.Member) ?? []);
            case "pattern":
                return ReadPatternDependency(dependency);
            case "loose":
                return _installation?.ReadDataFile(dependency.Member);
            case CreatorPersonalityDependency:
                return int.TryParse(dependency.Member, NumberStyles.None, CultureInfo.InvariantCulture, out int personality) ? CreatorPersonalityBytes(Personalities.Find(personality)) : null;
            default:
                return null;
        }
    }

    private static byte[] EncodePackListing(IEnumerable<string> packs) => Encoding.UTF8.GetBytes(string.Join("\n", packs));

    private byte[]? ReadPatternDependency(CreatorAssetDependency dependency)
    {
        Installation? installation = _installation;

        if (installation is null)
            return null;

        var slot = int.Parse(dependency.Pack);
        string patternName = dependency.Member[..^1];
        var pattern = int.Parse(patternName);
        bool skirt = dependency.Member[^1] == 's';

        return installation.ReadClothingPattern(slot, pattern, skirt)?.Bytes;
    }

    internal sealed class CreatorDependencyCapture : IDisposable
    {
        private readonly Assets _assets;
        private readonly CreatorDependencyCapture? _previous;
        private readonly Dictionary<(string, string, string), CreatorAssetDependency> _reads = [];

        internal CreatorDependencyCapture(Assets assets)
        {
            _assets = assets;
            _previous = assets._creatorCapture;
            assets._creatorCapture = this;
        }

        internal CreatorAssetDependency[] Dependencies => _reads.Values.ToArray();

        public void Dispose()
        {
            _assets._creatorCapture = _previous;
        }

        internal void Include(CreatorAssetDependency[] dependencies)
        {
            foreach (CreatorAssetDependency dependency in dependencies)
                _reads.TryAdd((dependency.Kind, dependency.Pack, dependency.Member), dependency);
        }

        internal void Record(string kind, string pack, string member, byte[]? bytes)
        {
            (string kind, string pack, string member) query = (kind, pack, member);

            if (!_reads.ContainsKey(query))
            {
                string hash = CreatorAssetDependency.Hash(bytes);
                _reads[query] = new CreatorAssetDependency(kind, pack, member, hash);
            }
        }
    }
}