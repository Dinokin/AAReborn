using System.Globalization;
using System.Text;
using System.Text.Json;

public partial class Assets
{
    private const string CreatorPersonalityDependency = "personality";
    private CreatorDependencyCapture? _creatorCapture;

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
        internal CreatorAssetDependency[] Dependencies
        {
            get
            {
                return _reads.Values.ToArray();
            }
        }

        internal void Record(
            string kind,
            string pack,
            string member,
            byte[]? bytes)
        {
            var query = (kind, pack, member);
            if (!_reads.ContainsKey(query))
            {
                string hash = CreatorAssetDependency.Hash(bytes);
                _reads[query] = new(
                    kind,
                    pack,
                    member,
                    hash);
            }
        }

        public void Dispose()
        {
            _assets._creatorCapture = _previous;
        }
    }

    internal CreatorDependencyCapture CaptureCreatorDependencies()
    {
        return new(this);
    }

    internal OriginalPersonality? ReadCreatorPersonality(int id)
    {
        var personality = Personalities.Find(id);
        _creatorCapture?.Record(CreatorPersonalityDependency, "", id.ToString(CultureInfo.InvariantCulture), CreatorPersonalityBytes(personality));

        return personality;
    }

    private static byte[]? CreatorPersonalityBytes(OriginalPersonality? personality)
    {
        if (personality is null)
            return null;

        var face = personality.Face;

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
            face.MouthWidthMinimum,
        });
    }

    private byte[]? TrackCreatorRead(
        string kind,
        string pack,
        string member,
        byte[]? bytes)
    {
        _creatorCapture?.Record(
            kind,
            pack,
            member,
            bytes);

        return bytes;
    }

    private IEnumerable<string> TrackCreatorPacks(string prefix, string member, IEnumerable<string> packs)
    {
        if (_creatorCapture is null)
        {
            return packs;
        }

        var matchedPacks = packs.ToArray();
        global::Assets.CreatorDependencyCapture dependencyCapture = _creatorCapture;
        string packPrefix = prefix;
        string memberName = member;
        global::System.Text.Encoding utf8Encoding = Encoding.UTF8;
        string packListing = string.Join("\n", matchedPacks);
        byte[] packListingBytes = utf8Encoding.GetBytes(packListing);
        dependencyCapture.Record(
            "packs",
            packPrefix,
            memberName,
            packListingBytes);

        return matchedPacks;
    }

    internal byte[]? ReadCreatorDependency(CreatorAssetDependency dependency)
    {
        switch (dependency.Kind)
        {
            case "member":
                return _installation?.Read(dependency.Pack, dependency.Member);
            case "registered":
                return _installation?.ReadRegisteredMember(dependency.Pack, dependency.Member);
            case "packs":
                return ReadPackDependency(dependency);
            case "pattern":
                return ReadPatternDependency(dependency);
            case "loose":
                return _installation?.ReadDataFile(dependency.Member);
            case CreatorPersonalityDependency:
                return int.TryParse(dependency.Member, NumberStyles.None, CultureInfo.InvariantCulture, out int personality)
                    ? CreatorPersonalityBytes(Personalities.Find(personality)) : null;
            default:
                return null;
        }
    }

    private byte[] ReadPackDependency(CreatorAssetDependency dependency)
    {
        var encoding = Encoding.UTF8;
        var packs = _installation?.MemberPacks(dependency.Pack, dependency.Member) ?? [];
        string listing = string.Join("\n", packs);

        return encoding.GetBytes(listing);
    }

    private byte[]? ReadPatternDependency(CreatorAssetDependency dependency)
    {
        var installation = _installation;
        if (installation is null)
        {
            return null;
        }

        int slot = int.Parse(dependency.Pack);
        string patternName = dependency.Member[..^1];
        int pattern = int.Parse(patternName);
        bool skirt = dependency.Member[^1] == 's';

        return installation.ReadClothingPattern(slot, pattern, skirt);
    }

}
