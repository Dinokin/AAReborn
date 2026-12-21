using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering;
using AAReborn.Content.Original;
using Godot;

namespace AAReborn.Characters.Creator.Rendering;

internal sealed class CreatorCoverOverlay
{
    private const int RenderScale = 4;
    internal static readonly Vector2I RenderSize = new(800, 1200);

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

    private readonly TextureRect _frame = new()
    {
        Size = RenderSize,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        MouseFilter = Control.MouseFilterEnum.Ignore
    };

    private readonly Label _given;
    private string? _fontFamily;

    internal CreatorCoverOverlay(Node parent, CreatorDocument document)
    {
        parent.AddChild(_canvas);
        _canvas.AddChild(_frame);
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
        get => _canvas.Visible;
        set => _canvas.Visible = value;
    }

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
        _frame.Texture = style.Frame;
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

        _family.Visible = _given.Visible = style.CharacterName;

        if (!style.CharacterName)
            return;

        if (_fontFamily != style.Font)
        {
            _fontFamily = style.Font;
            _font.FontNames = string.IsNullOrEmpty(style.Font) ? ["MS PGothic", "Noto Sans CJK JP", "Noto Sans", "Segoe UI"] : [style.Font, "Noto Sans CJK JP", "Noto Sans", "Segoe UI"];
        }

        Vector2 origin = style.Position * RenderScale;
        // The original two lines start 31 card pixels apart horizontally and 30 vertically.
        Vector2 indent = new Vector2(31, 30) * (RenderScale * style.NameSize / (float)CoverStyle.DefaultSize);
        SetName(_family, origin, 716);
        SetName(_given, origin + indent.Rotated(Mathf.DegToRad(style.Rotation - CoverStyle.DefaultRotation)), 592);

        void SetName(Label label, Vector2 position, float nativeWidth)
        {
            label.Position = position;
            label.RotationDegrees = style.Rotation;
            float defaultWidth = _font.GetStringSize(label.Text, fontSize: CoverStyle.DefaultSize * RenderScale).X;
            float fit = Math.Min(1, nativeWidth / Math.Max(1, defaultWidth));
            label.AddThemeFontSizeOverride("font_size", Math.Max(1, (int)(style.NameSize * RenderScale * fit)));
            label.AddThemeColorOverride("font_color", CharacterModel.ReadAppearanceColor(style.NameColor));
        }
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