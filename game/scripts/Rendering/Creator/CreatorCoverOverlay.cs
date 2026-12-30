using AAReborn.AssetLoading;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Personalities;
using AAReborn.Rendering.Characters;
using Godot;

namespace AAReborn.Rendering.Creator;

internal sealed class CreatorCoverOverlay
{
    private const int RenderScale = 4;
    internal static readonly Vector2I RenderSize = CreatorPhotoImage.CoverOutputSize * RenderScale;

    private readonly TextureRect _badge = new()
    {
        MouseFilter = Control.MouseFilterEnum.Ignore
    };

    private readonly Vector2 _badgeInset;

    private readonly Control _canvas = new()
    {
        Size = RenderSize,
        ClipContents = true,
        MouseFilter = Control.MouseFilterEnum.Ignore
    };

    private readonly Label _family;

    private readonly SystemFont _font = new()
    {
        MultichannelSignedDistanceField = true
    };

    private readonly Label _given;
    private CoverStyle? _applied;
    private float _familyFit;
    private string? _fontFamily;
    private float _givenFit;

    internal CreatorCoverOverlay(Node parent, CreatorDocument document)
    {
        parent.AddChild(_canvas);
        _canvas.AddChild(_badge);

        if (Assets.Instance.PersonalityBadge(document.Personality, PersonalityResourceKind.CoverBadge) is { } texture)
        {
            using Image art = texture.GetImage();
            Rect2I region = art.GetUsedRect();

            if (region.HasArea())
            {
                _badge.Texture = new AtlasTexture
                {
                    Atlas = texture,
                    Region = region
                };

                _badge.Size = region.Size;
                _badgeInset = region.Position;
            }
        }

        _family = AddName(document.Family);
        _given = AddName(document.Given);
    }

    internal bool Visible
    {
        get;
        set
        {
            if (field == value)
                return;

            field = value;
            _canvas.Visible = value;
        }
    } = true;

    internal void Remove()
    {
        _canvas.Hide();
        _canvas.QueueFree();
    }

    internal void Fit(Vector2 size, Vector2 position = default)
    {
        _canvas.Position = position;
        _canvas.Scale = size / RenderSize;
    }

    internal void Apply(CoverStyle style)
    {
        CoverStyle? previous = _applied;
        _applied = style;

        if (previous?.Badge != style.Badge)
        {
            _badge.Visible = style.Badge != CoverBadgeCorner.None;
            Vector2 far = RenderSize - _badge.Size - _badgeInset;

            _badge.Position = style.Badge switch
            {
                CoverBadgeCorner.None or CoverBadgeCorner.TopLeft => _badgeInset,
                CoverBadgeCorner.TopRight => new Vector2(far.X, _badgeInset.Y),
                CoverBadgeCorner.BottomLeft => new Vector2(_badgeInset.X, far.Y),
                CoverBadgeCorner.BottomRight => far,
                _ => throw new ArgumentOutOfRangeException(nameof(style))
            };
        }

        if (previous?.CharacterName != style.CharacterName)
            _family.Visible = _given.Visible = style.CharacterName;

        if (!style.CharacterName)
            return;

        if (previous?.CharacterName != true)
            previous = null;

        bool refit = _fontFamily != style.Font;

        if (refit)
        {
            _fontFamily = style.Font;

            _font.FontNames = string.IsNullOrEmpty(style.Font)
                ?
                [
                    "MS PGothic",
                    "Noto Sans CJK JP",
                    "Noto Sans",
                    "Segoe UI"
                ]
                :
                [
                    style.Font,
                    "Noto Sans CJK JP",
                    "Noto Sans",
                    "Segoe UI"
                ];

            _familyFit = FitName(_family, 716);
            _givenFit = FitName(_given, 592);
        }

        bool resized = previous?.NameSize != style.NameSize;
        bool rotated = previous?.Rotation != style.Rotation;

        if (resized || refit)
        {
            _family.AddThemeFontSizeOverride("font_size", Math.Max(1, (int)(style.NameSize * RenderScale * _familyFit)));
            _given.AddThemeFontSizeOverride("font_size", Math.Max(1, (int)(style.NameSize * RenderScale * _givenFit)));
        }

        if (previous?.NameColor != style.NameColor)
        {
            Color color = CharacterModel.ReadAppearanceColor(style.NameColor);
            _family.AddThemeColorOverride("font_color", color);
            _given.AddThemeColorOverride("font_color", color);
        }

        if (rotated)
            _family.RotationDegrees = _given.RotationDegrees = style.Rotation;

        bool moved = previous?.Position != style.Position;

        if (moved || resized || rotated)
        {
            Vector2 origin = style.Position * RenderScale;

            if (moved)
                _family.Position = origin;

            // The original two lines start 31 card pixels apart horizontally and 30 vertically.
            Vector2 indent = new Vector2(31, 30) * (RenderScale * style.NameSize / (float)CoverStyle.DefaultSize);
            _given.Position = origin + indent.Rotated(Mathf.DegToRad(style.Rotation - CoverStyle.DefaultRotation));
        }
    }

    private float FitName(Label label, float nativeWidth)
    {
        float defaultWidth = _font.GetStringSize(label.Text, fontSize: CoverStyle.DefaultSize * RenderScale).X;

        return Math.Min(1, nativeWidth / Math.Max(1, defaultWidth));
    }

    private Label AddName(string text)
    {
        var label = new Label
        {
            Text = text,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        label.AddThemeFontOverride("font", _font);
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", 8);
        _canvas.AddChild(label);

        return label;
    }
}