namespace AAReborn.AssetLoading;

public partial class Assets
{
    internal sealed class BackgroundReadScope : IDisposable
    {
        private readonly Assets _assets;

        internal BackgroundReadScope(string installationPath) : this(new Installation(installationPath))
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
