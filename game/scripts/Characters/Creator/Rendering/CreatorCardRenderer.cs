using AAReborn.Characters.Rendering;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;

namespace AAReborn.Characters.Creator.Rendering;

// AA2Edit 0x523d90/0x5256d0: independent cover and roster-portrait renders.
internal static class CreatorCardRenderer
{
    internal sealed record Images(byte[] Cover, byte[] Portrait);

    private const int MaximumOrientation = 4;
    private const int RainbowBackground = 5;
    private const float InitialProgress = 2;
    private const float CoverProgressStart = 5;
    private const float RenderProgressRange = 40;
    private const float PortraitPreparingProgress = 50;
    private const float PortraitProgressStart = 55;
    private const float WritingProgress = 98;
    private const int NameFontSize = 100;
    private const int MinimumFontSize = 1;
    private const float NameRightMargin = 20;
    private const float NameRotationDegrees = -10;
    private const int NameOutlineSize = 8;
    private static readonly Vector2 PreviewPosition = new(-4000, -4000);
    private static readonly Vector2I CoverRenderSize = new(800, 1200);
    private static readonly Vector2I PortraitRenderSize = new(740, 900);
    private static readonly Vector2I CoverOutputSize = new(200, 300);
    private static readonly Vector2I PortraitOutputSize = new(74, 90);
    private static readonly Vector2 FamilyPosition = new(64, 880);
    private static readonly Vector2 GivenPosition = new(188, 1000);

    internal static async Task<Images> Render(
        Node owner,
        CreatorDocument document,
        int useCase = 0,
        Action<float, string>? progress = null)
    {
        // DEVIATION: original substituted a stock personality when its pack was missing; now the imported card keeps its ID and saved images. Reason: reinstalling the pack restores the authored personality.
        if (Assets.Instance.Personalities.Find(document.Personality) is null && document.ImportedCard.Length > 0 && document.Cover.Length > 0 && document.Portrait.Length > 0)
        {
            progress?.Invoke(WritingProgress, "Writing card…");

            return new(document.Cover, document.Portrait);
        }

        int orientationValue = (int)document.Get("orientation");
        int orientation = Math.Clamp(orientationValue, 0, MaximumOrientation);
        // DEVIATION: original rolled a 1% Rainbow chance on save; now the Traits checkbox selects the Rainbow flag and cover. Reason: save the selected Rainbow state.
        int background = document.Get("rainbowCard") != 0 ? RainbowBackground : orientation;
        global::AAReborn.Characters.RosterMember renderMember = document.ToMember();
        var selected = new CharacterRenderCard(renderMember);
        var preview = new CharacterPreview
        {
            Name = "CardRenderModel",
            LightingProfile = 0,
            FixedResolution = true,
            Position = PreviewPosition,
            Size = CoverRenderSize,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        owner.AddChild(preview);
        try
        {
            progress?.Invoke(InitialProgress, "Preparing character card…");
            await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            preview.DisplayCard(selected, false, useCase);
            if (!preview.PreviewAvailable)
            {
                throw new InvalidDataException("Could not render the character card model.");
            }

            await preview.SettleCard(
                settleProgress =>
                {
                    var callback = progress;
                    if (callback is not null)
                    {
                        float percent = CoverProgressStart + settleProgress * RenderProgressRange;
                        callback(percent, "Rendering character card…");
                    }
                });
            preview.RenderOnce();
            await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var coverModel = preview.Capture();
            byte[] cover = await Compose(
                owner,
                document,
                coverModel,
                background,
                false);
            progress?.Invoke(PortraitPreparingProgress, "Preparing roster portrait…");
            preview.DisplayCard(selected, true, useCase);
            if (!preview.PreviewAvailable)
            {
                throw new InvalidDataException("Could not render the roster portrait.");
            }

            await preview.SettleCard(
                settleProgress =>
                {
                    var callback = progress;
                    if (callback is not null)
                    {
                        float percent = PortraitProgressStart + settleProgress * RenderProgressRange;
                        callback(percent, "Rendering roster portrait…");
                    }
                });
            preview.RenderOnce();
            await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var portraitModel = preview.Capture();
            byte[] portrait = await Compose(
                owner,
                document,
                portraitModel,
                orientation,
                true);
            progress?.Invoke(WritingProgress, "Writing card…");

            return new(cover, portrait);
        }
        finally
        {
            if (GodotObject.IsInstanceValid(preview))
            {
                preview.QueueFree();
            }
        }
    }

    private static async Task<byte[]> Compose(
        Node owner,
        CreatorDocument document,
        Image model,
        int background,
        bool portrait)
    {
        Vector2I renderSize = portrait ? PortraitRenderSize : CoverRenderSize;
        var viewport = new SubViewport
        {
            Name = "CardComposite",
            Size = renderSize,
            TransparentBg = false,
            Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };
        owner.AddChild(viewport);
        try
        {
            string backgroundArt = $"sp_04_{(portrait ? "03" : "01")}_{background:00}.bmp";
            AddArt(backgroundArt, renderSize);
            global::Godot.Texture2D modelTexture = ImageTexture.CreateFromImage(model);
            AddTexture(modelTexture, renderSize, CharacterPreview.CreateCompositeMaterial(viewport));
            if (!portrait)
            {
                if (Assets.Instance.PersonalityBadge(document.Personality, PersonalityResourceKind.CoverBadge) is { } badge)
                    AddTexture(badge, badge.GetSize());

                string frameArt = $"sp_04_02_{background:00}.tga";
                AddArt(frameArt, renderSize);
                var font = new SystemFont
                {
                    FontNames = ["MS PGothic", "Noto Sans CJK JP", "Noto Sans", "Segoe UI"],
                    MultichannelSignedDistanceField = true
                };
                AddName(document.Family, FamilyPosition, font);
                AddName(document.Given, GivenPosition, font);
            }
            viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var compositeImage = viewport.GetTexture().GetImage();
            global::Godot.Image outputImage = compositeImage;
            int outputWidth = portrait ? PortraitOutputSize.X : CoverOutputSize.X;
            int outputHeight = portrait ? PortraitOutputSize.Y : CoverOutputSize.Y;
            outputImage.Resize(outputWidth, outputHeight, Image.Interpolation.Lanczos);

            return compositeImage.SavePngToBuffer();
        }
        finally
        {
            viewport.QueueFree();
        }

        void AddArt(string name, Vector2 dimensions)
        {
            global::Godot.Texture2D artTexture = RequiredArt(name);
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

        void AddName(string name, Vector2 position, Font font)
        {
            var label = new Label
            {
                Text = name,
                Position = position,
                Rotation = Mathf.DegToRad(NameRotationDegrees),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            label.AddThemeFontOverride("font", font);
            // Keep long custom names on the card while retaining the original size for ordinary names.
            float availableWidth = renderSize.X - position.X - NameRightMargin;
            float measuredWidth = font.GetStringSize(name, fontSize: NameFontSize).X;
            float minimumWidth = Math.Max(MinimumFontSize, measuredWidth);
            float widthRatio = availableWidth / minimumWidth;
            float nameScale = Math.Min(1, widthRatio);
            int scaledFontSize = (int)(NameFontSize * nameScale);
            int fontSize = Math.Min(NameFontSize, scaledFontSize);
            global::Godot.Label nameLabel = label;
            global::Godot.StringName fontSizeName = "font_size";
            int boundedFontSize = Math.Max(MinimumFontSize, fontSize);
            nameLabel.AddThemeFontSizeOverride(fontSizeName, boundedFontSize);
            label.AddThemeColorOverride("font_color", Colors.White);
            label.AddThemeColorOverride("font_outline_color", Colors.Black);
            label.AddThemeConstantOverride("outline_size", NameOutlineSize);
            viewport.AddChild(label);
        }
    }

    private static Texture2D RequiredArt(string name)
    {
        return Assets.Instance.CreatorCardArt(name)
        ?? throw new InvalidDataException($"Missing original card artwork: {name}");
    }
}
