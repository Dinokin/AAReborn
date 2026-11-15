using Godot;

public partial class Assets
{
    private CreatorThumbnailWorker? _creatorThumbnails;

    internal CreatorThumbnailWorker CreatorThumbnails
    {
        get
        {
            var msaa = (RenderingServer.ViewportMsaa)ProjectSettings.GetSetting(
                "rendering/anti_aliasing/quality/msaa_3d", (int)Viewport.Msaa.Msaa8X).AsInt32();

            return _creatorThumbnails ??= new CreatorThumbnailWorker(InstallationPath!, msaa);
        }
    }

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
