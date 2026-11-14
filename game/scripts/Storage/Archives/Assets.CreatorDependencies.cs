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
                _reads[query] = new(
                    kind,
                    pack,
                    member,
                    CreatorAssetDependency.Hash(bytes));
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
        _creatorCapture.Record(
            "packs",
            prefix,
            member,
            Encoding.UTF8.GetBytes(string.Join("\n", result)));

        return result;
    }

    internal byte[]? ReadCreatorDependency(CreatorAssetDependency dependency)
    {
        return dependency.Kind switch
        {
            "member" => _installation?.Read(dependency.Pack, dependency.Member),
            "registered" => _installation?.ReadRegisteredMember(dependency.Pack, dependency.Member),
            "packs" => Encoding.UTF8.GetBytes(string.Join("\n", _installation?.MemberPacks(dependency.Pack, dependency.Member) ?? [])),
            "pattern" => _installation?.ReadClothingPattern(int.Parse(dependency.Pack), int.Parse(dependency.Member[..^1]), dependency.Member[^1] == 's'),
            _ => null
        };
    }
}
