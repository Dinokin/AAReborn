using Godot;

// AA2Edit 0x523d90/0x5256d0: independent cover and roster-portrait renders.
internal static class CreatorCardRenderer
{
    internal sealed record Images(byte[] Cover, byte[] Portrait);

    internal static async Task<Images> Render(
        Node owner,
        CreatorDocument document,
        int? backgroundOverride = null,
        int useCase = 0,
        Action<float, string>? progress = null)
    {
        int orientation = Math.Clamp((int)document.Get("orientation"), 0, 4);
        int background = backgroundOverride ?? (Random.Shared.Next(100) == 0 ? 5 : orientation);
        if (background is < 0 or > 5)
        {
            throw new ArgumentOutOfRangeException(nameof(backgroundOverride));
        }

        document.Set("rainbowCard", background == 5 ? 1u : 0u);
        var selected = new CharacterCard(document.ToMember(), "", 0);
        var preview = new CharacterPreview
        {
            Name = "CardRenderModel",
            LightingProfile = 0,
            FixedResolution = true,
            Position = new(-4000, -4000),
            Size = new(800, 1200),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        owner.AddChild(preview);
        try
        {
            progress?.Invoke(2, "Preparing character card…");
            await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            preview.DisplayCard(selected, false, useCase);
            if (!preview.PreviewAvailable)
            {
                throw new InvalidDataException("Could not render the character card model.");
            }

            await preview.SettleCard(
                value => progress?.Invoke(5 + value * 40, "Rendering character card…"));
            preview.RenderOnce();
            await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var coverModel = preview.Capture();
            byte[] cover = await Compose(
                owner,
                document,
                coverModel,
                background,
                false);
            progress?.Invoke(50, "Preparing roster portrait…");
            preview.DisplayCard(selected, true, useCase);
            if (!preview.PreviewAvailable)
            {
                throw new InvalidDataException("Could not render the roster portrait.");
            }

            await preview.SettleCard(
                value => progress?.Invoke(55 + value * 40, "Rendering roster portrait…"));
            preview.RenderOnce();
            await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var portraitModel = preview.Capture();
            byte[] portrait = await Compose(
                owner,
                document,
                portraitModel,
                orientation,
                true);
            progress?.Invoke(98, "Writing card…");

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
        Vector2I size = portrait ? new(740, 900) : new(800, 1200);
        var viewport = new SubViewport
        {
            Name = "CardComposite",
            Size = size,
            TransparentBg = false,
            Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };
        owner.AddChild(viewport);
        try
        {
            AddArt($"sp_04_{(portrait ? "03" : "01")}_{background:00}.bmp", size);
            AddTexture(ImageTexture.CreateFromImage(model), size);
            if (!portrait)
            {
                var badge = RequiredArt($"sp_04_00_{document.Get("personality"):00}.tga");
                AddTexture(badge, badge.GetSize());
                AddArt($"sp_04_02_{background:00}.tga", size);
                var font = new SystemFont
                {
                    FontNames = ["MS PGothic", "Noto Sans CJK JP", "Noto Sans", "Segoe UI"],
                    MultichannelSignedDistanceField = true
                };
                AddName(document.Family, new(64, 880), font);
                AddName(document.Given, new(188, 1000), font);
            }
            viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var output = viewport.GetTexture().GetImage();
            output.Resize(portrait ? 74 : 200, portrait ? 90 : 300, Image.Interpolation.Lanczos);

            return output.SavePngToBuffer();
        }
        finally { viewport.QueueFree(); }

        void AddArt(string name, Vector2 dimensions)
        {
            AddTexture(RequiredArt(name), dimensions);
        }

        void AddTexture(Texture2D texture, Vector2 dimensions)
        {
            viewport.AddChild(new TextureRect
            {
                Texture = texture,
                Size = dimensions,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = Control.MouseFilterEnum.Ignore
            });
        }

        void AddName(string name, Vector2 position, Font font)
        {
            var label = new Label
            {
                Text = name,
                Position = position,
                Rotation = Mathf.DegToRad(-10),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            label.AddThemeFontOverride("font", font);
            // Keep long custom names on the card while retaining the original size for ordinary names.
            int fontSize = Math.Min(100, (int)(100 * Math.Min(1, (size.X - position.X - 20) /
                Math.Max(1, font.GetStringSize(name, fontSize: 100).X))));
            label.AddThemeFontSizeOverride("font_size", Math.Max(1, fontSize));
            label.AddThemeColorOverride("font_color", Colors.White);
            label.AddThemeColorOverride("font_outline_color", Colors.Black);
            label.AddThemeConstantOverride("outline_size", 8);
            viewport.AddChild(label);
        }
    }

    private static Texture2D RequiredArt(string name)
    {
        return Assets.Instance.CreatorCardArt(name)
        ?? throw new InvalidDataException($"Missing original card artwork: {name}");
    }
}
