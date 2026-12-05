using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.HighDetail;

namespace AAReborn.Characters.Creator.Rendering;

// AA2Edit 0x523d90/0x5256d0: independent cover and roster-portrait renders.
internal static class CreatorCardRenderer
{
    internal sealed record Images(byte[] Cover, byte[] Portrait);

    internal readonly record struct RenderOptions(int UseCase, Images? Automatic = null);

    private const int MaximumOrientation = 4;
    private const int RainbowBackground = 5;
    private const float InitialProgress = 2;
    private const float CoverProgressStart = 5;
    private const float RenderProgressRange = 40;
    private const float PortraitPreparingProgress = 50;
    private const float PortraitProgressStart = 55;
    private const float WritingProgress = 98;
    private static readonly Vector2 PreviewPosition = new(-4000, -4000);
    private static readonly Vector2I PortraitRenderSize = new(740, 900);
    internal static readonly Vector2I CoverOutputSize = new(200, 300);
    internal static readonly Vector2I PortraitOutputSize = new(74, 90);

    internal static async Task<Images> PrepareForSave(
        Node owner,
        CreatorDocument document,
        RenderOptions options,
        Action<float, string>? progress = null)
    {
        var images = await RenderMissing(owner, document, options, progress);
        document.Cover = document.CoverStyle.HasOverlay ? await DecorateCover(owner, document, images.Cover, document.CoverStyle) : images.Cover;
        document.Portrait = images.Portrait;
        progress?.Invoke(WritingProgress, "Writing card…");

        return images;
    }

    internal static async Task<Images> RenderMissing(Node owner, CreatorDocument document, RenderOptions options, Action<float, string>? progress)
    {
        byte[] cover = document.Cover.Length > 0 ? document.Cover : options.Automatic?.Cover ?? [];
        byte[] portrait = document.Portrait.Length > 0 ? document.Portrait : options.Automatic?.Portrait ?? [];
        if (cover.Length > 0 && portrait.Length > 0)
            return new(cover, portrait);

        int orientationValue = (int)document.Get("orientation");
        int orientation = Math.Clamp(orientationValue, 0, MaximumOrientation);
        // DEVIATION: original rolled a 1% Rainbow chance on save; now the Traits checkbox selects the Rainbow flag and cover. Reason: save the selected Rainbow state.
        int background = document.Get("rainbowCard") != 0 ? RainbowBackground : orientation;
        RosterMember renderMember = document.ToBaseMember();
        var preview = new CharacterPreview
        {
            Name = "CardRenderModel",
            LightingProfile = 0,
            FixedResolution = true,
            Position = PreviewPosition,
            Size = CreatorCoverOverlay.RenderSize,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        owner.AddChild(preview);
        try
        {
            progress?.Invoke(InitialProgress, "Preparing character card…");
            await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (cover.Length == 0)
                cover = await RenderAutomatic(false, background);
            progress?.Invoke(PortraitPreparingProgress, "Preparing roster portrait…");
            if (portrait.Length == 0)
                portrait = await RenderAutomatic(true, orientation);

            return new(cover, portrait);
        }
        finally
        {
            if (GodotObject.IsInstanceValid(preview))
                preview.QueueFree();
        }

        async Task<byte[]> RenderAutomatic(bool portrait, int backdrop)
        {
            preview.DisplayCard(renderMember, portrait, options.UseCase);
            if (!preview.PreviewAvailable)
            {
                throw new InvalidDataException("Could not render the character image.");
            }

            await preview.SettleCard(
                settleProgress =>
                {
                    var callback = progress;
                    if (callback is not null)
                    {
                        float percent = (portrait ? PortraitProgressStart : CoverProgressStart) + settleProgress * RenderProgressRange;
                        callback(percent, portrait ? "Rendering roster portrait…" : "Rendering character card…");
                    }
                });
            preview.RenderOnce();
            await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = preview.Capture();
            return await Compose(owner, image, backdrop, portrait);
        }
    }

    private static async Task<byte[]> DecorateCover(Node owner, CreatorDocument document, byte[] cover, CoverStyle style)
    {
        using var photo = new Image();
        if (photo.LoadPngFromBuffer(cover) != Error.Ok)
            throw new InvalidDataException("Could not read the cover image.");
        var viewport = new SubViewport
        {
            Size = CreatorCoverOverlay.RenderSize,
            TransparentBg = true,
            Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once
        };
        owner.AddChild(viewport);
        try
        {
            new CreatorCoverOverlay(viewport, document).Apply(style);
            await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var overlay = viewport.GetTexture().GetImage();
            overlay.Resize(photo.GetWidth(), photo.GetHeight(), Image.Interpolation.Lanczos);
            CreatorPhotoImage.RestoreStraightAlpha(overlay);
            photo.Convert(Image.Format.Rgba8);
            photo.BlendRect(overlay, new(Vector2I.Zero, photo.GetSize()), Vector2I.Zero);

            return photo.SavePngToBuffer();
        }
        finally
        {
            viewport.QueueFree();
        }
    }

    private static async Task<byte[]> Compose(Node owner, Image model, int background, bool portrait)
    {
        Vector2I renderSize = portrait ? PortraitRenderSize : CreatorCoverOverlay.RenderSize;
        var viewport = new SubViewport
        {
            Name = "CardComposite",
            Size = renderSize,
            Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };
        owner.AddChild(viewport);
        try
        {
            AddArt($"sp_04_{(portrait ? "03" : "01")}_{background:00}.bmp", renderSize);
            AddTexture(ImageTexture.CreateFromImage(model), renderSize, CharacterPreview.CreateCompositeMaterial());
            if (!portrait)
                AddArt($"sp_04_02_{background:00}.tga", renderSize);
            viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var compositeImage = viewport.GetTexture().GetImage();
            var output = portrait ? PortraitOutputSize : CoverOutputSize;
            compositeImage.Resize(output.X, output.Y, Image.Interpolation.Lanczos);

            return compositeImage.SavePngToBuffer();
        }
        finally
        {
            viewport.QueueFree();
        }

        void AddArt(string name, Vector2 dimensions)
        {
            Texture2D artTexture = RequiredArt(name);
            AddTexture(artTexture, dimensions);
        }

        void AddTexture(Texture2D texture, Vector2 dimensions, Material? material = null)
        {
            var textureRect = new TextureRect
            {
                Texture = texture,
                Material = material,
                Size = dimensions,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            viewport.AddChild(textureRect);
        }

    }

    private static Texture2D RequiredArt(string name)
    {
        return Assets.Instance.CreatorCardArt(name)
        ?? throw new InvalidDataException($"Missing original card artwork: {name}");
    }
}
