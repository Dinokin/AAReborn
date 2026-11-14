using System.Text;

public partial class Assets
{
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

        var result = packs.ToArray();
        global::Assets.CreatorDependencyCapture receiverCreatorCapture = _creatorCapture;
        string computedPack = prefix;
        string computedMember = member;
        global::System.Text.Encoding receiverUTF8 = Encoding.UTF8;
        string computedS3 = string.Join("\n", result);
        byte[] computedBytes = receiverUTF8.GetBytes(computedS3);
        receiverCreatorCapture.Record(
            "packs",
            computedPack,
            computedMember,
            computedBytes);

        return result;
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
