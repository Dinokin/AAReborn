namespace AAReborn.AssetLoading;

public partial class Assets
{
    internal sealed class BackgroundReadScope : IDisposable
    {
        private readonly Assets _assets;

        internal BackgroundReadScope(Assets source)
        {
            _assets = new Assets
            {
                _installation = source.CopyInstallation()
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
