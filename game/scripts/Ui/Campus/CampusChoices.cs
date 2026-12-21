using AAReborn.AssetLoading;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Ui.Campus;

internal enum ChoicePosition
{
    Left,
    Right,
    Bottom
}

internal enum DialogueAnswer
{
    Yes,
    No,
    Pardon,
    Fight,
    Avoid,
    Argue,
    WhatDoing,
    Join,
    FirstPartner,
    SecondPartner,
    Neither
}

internal static class CampusChoices
{
    private static readonly Vector2 Size = new(230, 57);

    internal static Button Answer(Control parent, DialogueAnswer answer)
    {
        string fallback = answer switch
        {
            DialogueAnswer.Yes => "Yes",
            DialogueAnswer.No => "No",
            DialogueAnswer.Pardon => "Huh?!",
            DialogueAnswer.Fight => "Contest!",
            DialogueAnswer.Avoid => "Disagree",
            DialogueAnswer.Argue => "Argue",
            DialogueAnswer.WhatDoing => "What are you doing?",
            DialogueAnswer.Join => "Let’s do 3P",
            DialogueAnswer.FirstPartner or DialogueAnswer.SecondPartner => "You",
            DialogueAnswer.Neither => "Can’t choose!",
            _ => throw new ArgumentOutOfRangeException(nameof(answer))
        };

        ChoicePosition position = answer switch
        {
            DialogueAnswer.Yes or DialogueAnswer.Fight or DialogueAnswer.Argue or DialogueAnswer.FirstPartner => ChoicePosition.Left,
            DialogueAnswer.No or DialogueAnswer.Avoid or DialogueAnswer.WhatDoing or DialogueAnswer.SecondPartner => ChoicePosition.Right,
            DialogueAnswer.Pardon or DialogueAnswer.Join or DialogueAnswer.Neither => ChoicePosition.Bottom,
            _ => throw new ArgumentOutOfRangeException(nameof(answer))
        };

        return Add(parent, answer.ToString(), Assets.Instance.Strings.Get($"conversation.answer.{answer}", fallback), position);
    }

    internal static Button Add(Control parent, string name, string text, ChoicePosition position)
    {
        UiAppearance appearance = Assets.Instance.Appearance;
        Vector2 center;
        Color accent;
        float skew;

        switch (position)
        {
            case ChoicePosition.Left:
                center = new Vector2(218, 352);
                accent = appearance.Primary;
                skew = -.18f;

                break;
            case ChoicePosition.Right:
                center = new Vector2(1062, 352);
                accent = appearance.Selection.Lerp(Colors.Red, .5f);
                skew = .18f;

                break;
            case ChoicePosition.Bottom:
                center = new Vector2(640, 510);
                accent = appearance.Primary.Lerp(appearance.Selection, .55f);
                skew = 0;

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(position));
        }

        var button = new Button
        {
            Name = name,
            Text = text,
            AccessibilityName = text,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            Position = center - Size / 2,
            Size = Size
        };

        parent.AddChild(button);
        Theme theme = CampusHud.ButtonTheme(accent, 10);

        foreach (string state in theme.GetStyleboxList("Button"))
        {
            var style = (StyleBoxFlat)theme.GetStylebox(state, "Button");
            style.Skew = new Vector2(skew, 0);
            style.SetBorderWidthAll(2);
        }

        button.Theme = theme;

        var lettering = new FontVariation
        {
            BaseFont = parent.GetThemeDefaultFont(),
            VariationEmbolden = 1.2f,
            VariationTransform = new Transform2D(Vector2.Right, new Vector2(-.14f, 1), Vector2.Zero)
        };

        var fontSize = 23;

        while (fontSize > 14 && lettering.GetStringSize(text, fontSize: fontSize).X > Size.X - 28)
            fontSize--;

        button.AddThemeFontOverride("font", lettering);
        button.AddThemeFontSizeOverride("font_size", fontSize);
        button.AddThemeColorOverride("font_outline_color", appearance.Header);
        button.AddThemeConstantOverride("outline_size", 3);
        ClassSetupScreen.WhiteText(button);

        return button;
    }
}