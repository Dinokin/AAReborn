using AAReborn.AssetLoading;
using Godot;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int CategoryTop = 104;
    private const int CategoryStride = 56;
    private const int CategorySize = UiStyle.TileSize;
    private const int DesktopEdgeInset = 14;
    private const int ButtonRadius = 10;
    private static readonly float ActionStride = UiStyle.CommandSize.Y + UiStyle.CommandGap;

    private static readonly Color[] CategoryColors =
    [
        new("26c8ee"),
        new("ff9235"),
        new("6588c9"),
        new("7cce3d"),
        new("bb88ee"),
        new("ff813f"),
        new("ff799a"),
        new("f591dd"),
        new("1865ae")
    ];

    private ShaderMaterial _actionGloss = null!;

    private Theme _actionTheme = null!;
    private float _categoryLeft;

    private void CreateCategoryButtons()
    {
        _categoryLeft = ConversationWidth - CategorySize - UiLayout.GameplayInsets(GetWindow(), DesktopEdgeInset).Right;
        UiAppearance appearance = Assets.Instance.Appearance;
        Vector2 size = new(CategorySize, CategorySize);
        ShaderMaterial gloss = UiStyle.Gloss(size, ButtonRadius);
        _actionTheme = UiStyle.ButtonTheme(appearance.Primary.Darkened(.14f), UiStyle.RowRadius);
        _actionGloss = UiStyle.Gloss(UiStyle.CommandSize, UiStyle.RowRadius);

        for (var index = 0; index < Categories.Length; index++)
        {
            var category = (ConversationCategory)index;
            string icon = category.ToString().ToLowerInvariant();
            string label = Assets.Instance.Strings.Get($"conversation.category.{icon}", Categories[index]);

            var button = new Button
            {
                Name = $"Category{index}",
                AccessibilityName = label,
                Position = new Vector2(_categoryLeft, CategoryTop + index * CategoryStride),
                Size = size,
                ToggleMode = true,
                Icon = GD.Load<Texture2D>(category == ConversationCategory.Commands ? "res://game/textures/svgs/commands_2.svg" : $"res://game/textures/svgs/{icon}.svg"),
                ExpandIcon = true,
                IconAlignment = HorizontalAlignment.Center
            };

            _categories.AddChild(button);
            UiStyle.ApplyButtonStyle(button, UiStyle.ButtonTheme(CategoryColors[index], ButtonRadius), gloss);
            button.AddThemeConstantOverride("icon_max_width", CategorySize - 8);
            button.Pressed += () => ShowActions((int)category);
        }
    }

    private void CreateActions(int categoryIndex)
    {
        Font font = GetThemeDefaultFont();
        Color outline = Assets.Instance.Appearance.Header;
        var row = 0;

        for (var index = 0; index < ActionIds[categoryIndex].Length; index++)
        {
            var actionId = (int)ActionIds[categoryIndex][index];

            if (!_session.ActionVisible(actionId, Period))
                continue;

            string text = Assets.Instance.Strings.Get($"conversation.action.{actionId}", Actions[categoryIndex][index]);

            var button = new Button
            {
                Name = $"Action{actionId}",
                Text = text,
                AccessibilityName = text,
                Position = new Vector2(_categoryLeft - UiStyle.CommandSize.X - 12, row * ActionStride),
                ClipText = true,
                Disabled = !_session.ActionAvailable(actionId, ActionContext(), MeetingWorld is not null)
            };

            row++;
            _actions.AddChild(button);
            UiStyle.WhiteText(button);
            int fontSize = UiStyle.CommandFontSize;

            while (fontSize > 10 && font.GetStringSize(text, fontSize: fontSize).X > UiStyle.CommandSize.X - 12)
                fontSize--;

            button.AddThemeFontSizeOverride("font_size", fontSize);
            button.AddThemeConstantOverride("outline_size", 1);
            button.AddThemeColorOverride("font_outline_color", outline);

            UiStyle.ApplyButtonStyle(button, _actionTheme, _actionGloss, UiStyle.CommandSize);

            if (!button.Disabled)
                button.Pressed += () => QueueActionChoice(actionId);
        }

        float height = (row - 1) * ActionStride + UiStyle.CommandSize.Y;
        float center = CategoryTop + categoryIndex * CategoryStride + CategorySize / 2;
        float top = Mathf.Clamp(center - height / 2, CategoryTop, CaptionBandTop - 8 - height);
        _actions.Position = new Vector2(_categories.Position.X, _categories.Position.Y + top);
    }

    private void ShowChance(int score)
    {
        _chance.AccessibilityName = $"{Math.Clamp(score, 0, MaximumChanceScore)}%";
        Label badge = AddLabel(_chance, "Percent", new Rect2(20, 16, 126, 54), 30);
        badge.Text = _chance.AccessibilityName;
        badge.HorizontalAlignment = HorizontalAlignment.Center;
        badge.AddThemeColorOverride("font_color", new Color("ffdc68"));
        badge.AddThemeStyleboxOverride("normal", UiStyle.Box(Assets.Instance.Appearance.Primary.Darkened(.4f), 14, Colors.White));
    }
}