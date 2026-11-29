using AAReborn.Storage.Installation;

namespace AAReborn.AssetLoading;

public partial class Assets
{
    internal sealed class BackgroundReadScope : IDisposable
    {
        private readonly Assets _assets;

        internal BackgroundReadScope(IInstallationFiles files) : this(new Installation(files))
        {
        }

        internal BackgroundReadScope(Assets source) : this(new Installation(source._installation!))
        {
        }

        private BackgroundReadScope(Installation installation)
        {
            _assets = new Assets
            {
                _installation = installation
            };
            _backgroundAssets = _assets;
        }

        public void Dispose()
        {
            _assets._installation!.Dispose();
            _backgroundAssets = null;
            _assets.Free();
        }
    }
}
