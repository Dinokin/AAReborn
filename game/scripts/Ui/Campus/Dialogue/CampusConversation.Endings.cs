using AAReborn.AssetLoading;
using AAReborn.Gameplay.Actions.Dialogue;
using Godot;
using Phase = AAReborn.Gameplay.Actions.Conversations.CampusDialoguePhase;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const double GameEndingDialogueTimeout = 10;
    private bool _gameEndingComplete;
    private double _gameEndingElapsed;
    private Action? _gameEndingFinished;

    internal static Label AddEndingCaption(Control parent)
    {
        const int sideInset = 64;
        const int verticalInset = 12;
        UiAppearance appearance = Assets.Instance.Appearance;

        Color ink = appearance.Header.Darkened(.65f) with
        {
            A = .86f
        };

        var stack = new VBoxContainer
        {
            Name = "EndingBand",
            Alignment = BoxContainer.AlignmentMode.End,
            MouseFilter = MouseFilterEnum.Ignore
        };

        parent.AddChild(stack);
        stack.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var caption = new Label
        {
            Name = "Caption",
            CustomMinimumSize = new Vector2(0, CampusScreen.CaptionBandHeight),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore
        };

        var backdrop = new StyleBoxTexture
        {
            Texture = EndingGradient(ink.Darkened(.35f), ink, ink.Darkened(.35f)),
            ContentMarginLeft = sideInset,
            ContentMarginRight = sideInset,
            ContentMarginTop = verticalInset,
            ContentMarginBottom = verticalInset
        };

        caption.AddThemeStyleboxOverride("normal", backdrop);
        caption.AddThemeFontSizeOverride("font_size", CaptionFontSize);
        caption.AddThemeConstantOverride("line_spacing", CaptionLineSpacing);
        caption.AddThemeColorOverride("font_color", Colors.White);
        caption.AddThemeColorOverride("font_outline_color", ink);
        caption.AddThemeConstantOverride("outline_size", ConversationLabelOutlineSize);
        stack.AddChild(caption);

        var rule = new ColorRect
        {
            Color = appearance.Primary.Lightened(.6f) with
            {
                A = .55f
            },
            MouseFilter = MouseFilterEnum.Ignore
        };

        caption.AddChild(rule);
        rule.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
        rule.OffsetBottom = 2;

        return caption;
    }

    private static Label AddEndingSpeaker(Label caption)
    {
        const int plateHeight = 40;
        const int plateWidth = 328;
        Color accent = Assets.Instance.Appearance.Primary;
        Label speaker = AddLabel(caption, "Speaker", new Rect2(24, -plateHeight, plateWidth, plateHeight), SpeakerFontSize);
        speaker.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;

        speaker.AddThemeStyleboxOverride("normal", new StyleBoxTexture
        {
            Texture = EndingGradient(accent.Darkened(.48f), accent.Darkened(.2f), accent with
            {
                A = 0
            }),
            ContentMarginLeft = 12,
            ContentMarginRight = 70
        });

        return speaker;
    }

    private static GradientTexture2D EndingGradient(Color left, Color center, Color right) => new()
    {
        Width = 256,
        Height = 1,
        FillTo = Vector2.Right,
        Gradient = new Gradient
        {
            Offsets =
            [
                0,
                .5f,
                1
            ],
            Colors =
            [
                left,
                center,
                right
            ]
        }
    };

    internal void ConfigureGameEnding(int actionId, Action finished)
    {
        _session.ConfigureGameEnding(actionId);
        _gameEndingFinished = finished;
    }

    private bool StartGameEnding()
    {
        if (_gameEndingFinished is null)
            return false;

        CampusConversationLine[] lines = _dialogue.GameEnding(_session.Partner, _session.Action);
        int clip = lines.Length == 0 ? NoInterruptionClip : lines[0].Clip;
        DisplayParticipant(_preview, _session.Partner, clip);
        BeginLines(Phase.Reply, lines);

        return true;
    }

    private bool TickGameEnding(double delta)
    {
        if (_gameEndingFinished is null)
            return false;

        if (_gameEndingComplete)
            return true;

        if (!_voice.Playing && TryDisplayNextLine())
            return true;

        if (_lineIndex + 1 >= _lines.Length)
        {
            _gameEndingElapsed += delta;

            if (_gameEndingElapsed >= GameEndingDialogueTimeout && !_voice.Playing)
                AdvanceGameEnding();
        }

        return true;
    }

    private void AdvanceGameEnding()
    {
        if (_gameEndingComplete)
            return;

        _gameEndingComplete = true;
        StopLineVoice();
        _gameEndingFinished!.Invoke();
    }

    internal void AdvanceTerminalMessage()
    {
        if (_gameEndingFinished is not null)
            AdvanceGameEnding();
        else
            AdvanceTeacherDismissal();
    }
}