public partial class Assets
{
    internal sealed class ThumbnailAssetScope : IDisposable
    {
        private readonly Assets _assets;

        internal ThumbnailAssetScope(string installationPath)
        {
            var installation = new Installation(installationPath);
            _assets = new Assets
            {
                _installation = installation
            };
            _thumbnailAssets = _assets;
        }

        public void Dispose()
        {
            _assets._installation!.Dispose();
            _thumbnailAssets = null;
            _assets.Free();
        }
    }
}
