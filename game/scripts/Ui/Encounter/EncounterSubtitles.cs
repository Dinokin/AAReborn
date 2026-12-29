using Godot;
using Timer = Godot.Timer;

namespace AAReborn.Ui.Encounter;

internal partial class EncounterSubtitles : Control
{
    private const float BottomInset = 32;
    private const float SideInsetRatio = 0.20f;
    private const int RowSeparation = 4;
    private const int FontSize = 22;
    private const int OutlineSize = 4;

    private readonly List<Caption> _captions = [];

    private readonly VBoxContainer _rows = new()
    {
        Name = "Lines",
        Alignment = BoxContainer.AlignmentMode.End,
        MouseFilter = MouseFilterEnum.Ignore
    };

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_rows);
        _rows.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        _rows.GrowVertical = GrowDirection.Begin;
        _rows.OffsetTop = -BottomInset;
        _rows.OffsetBottom = -BottomInset;
        _rows.AddThemeConstantOverride("separation", RowSeparation);
        Resized += ResizeRows;
        ResizeRows();
        SetProcess(false);
    }

    internal void Begin(AudioStreamPlayer player, string? text, string speakerName, bool loop)
    {
        if (text is null)
        {
            Clear(player);

            return;
        }

        int index = CaptionIndex(player);
        Caption? previous = index < 0 ? null : TakeCaption(index);
        Label label = previous?.Label ?? AddLabel();

        if (previous is not null && index != _captions.Count)
            _rows.MoveChild(label, _captions.Count);

        Timer? loopTimer = null;

        if (loop)
        {
            loopTimer = new Timer
            {
                OneShot = true,
                IgnoreTimeScale = true
            };

            AddChild(loopTimer);
            loopTimer.Timeout += () => Clear(player);
            loopTimer.Start(player.Stream.GetLength() / player.PitchScale);
        }

        _captions.Add(new Caption(player, text, speakerName, label)
        {
            LoopTimer = loopTimer
        });

        if (previous is null)
        {
            RefreshText();

            if (_captions.Count == 1)
                SetProcess(true);
        }
        else if (previous.Text != text || previous.SpeakerName != speakerName)
        {
            RefreshText(_captions.Count - 1);
        }
    }

    private Label AddLabel()
    {
        var label = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };

        label.AddThemeFontSizeOverride("font_size", FontSize);
        label.AddThemeColorOverride("font_color", new Color("fff8ed"));
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", OutlineSize);
        _rows.AddChild(label);

        return label;
    }

    private int CaptionIndex(AudioStreamPlayer player)
    {
        for (var index = 0; index < _captions.Count; index++)
        {
            if (_captions[index].Player == player)
                return index;
        }

        return -1;
    }

    internal void Clear(AudioStreamPlayer player)
    {
        int index = CaptionIndex(player);

        if (index < 0)
            return;

        RemoveCaption(index);
        RefreshText();
    }

    internal void Clear()
    {
        for (int index = _captions.Count - 1; index >= 0; index--)
            RemoveCaption(index);
    }

    public override void _Process(double delta)
    {
        var changed = false;

        for (int index = _captions.Count - 1; index >= 0; index--)
        {
            Caption caption = _captions[index];

            if (!caption.Player.HasStreamPlayback())
            {
                RemoveCaption(index);
                changed = true;
            }
            else if (caption.LoopTimer is { } timer)
            {
                timer.Paused = caption.Player.StreamPaused;
            }
        }

        if (changed)
            RefreshText();
    }

    private Caption TakeCaption(int index)
    {
        Caption caption = _captions[index];
        _captions.RemoveAt(index);

        if (caption.LoopTimer is { } timer)
        {
            timer.Stop();
            timer.QueueFree();
        }

        return caption;
    }

    private void RemoveCaption(int index)
    {
        Label label = TakeCaption(index).Label;
        _rows.RemoveChild(label);
        label.QueueFree();

        if (_captions.Count == 0)
            SetProcess(false);
    }

    private void ResizeRows()
    {
        float sideInset = Size.X * SideInsetRatio;
        _rows.OffsetLeft = sideInset;
        _rows.OffsetRight = -sideInset;
    }

    private void RefreshText(int start = 0)
    {
        for (int index = start; index < _captions.Count; index++)
        {
            Caption caption = _captions[index];
            caption.Label.Text = _captions.Count > 1 ? $"{caption.SpeakerName}: {caption.Text}" : caption.Text;
        }
    }

    private sealed record Caption(AudioStreamPlayer Player, string Text, string SpeakerName, Label Label)
    {
        internal Timer? LoopTimer { get; init; }
    }
}