using Godot;

namespace AAReborn.Ui.Campus;

internal partial class CampusSpeechBubbles : Control
{
    private const float MaximumWidth = 336;
    private const float RoomMargin = 8;
    private const float HeadGap = 8;
    private const float BubbleSeparation = 5;

    private sealed record Bubble(AudioStreamPlayer Player, string Text, SubtitlePlate Plate);

    private readonly Dictionary<int, Bubble> _bubbles = [];
    private readonly List<Rect2> _occupied = [];
    private Func<int, Vector2?> _projectSpeaker = null!;

    internal void Configure(Func<int, Vector2?> projectSpeaker)
    {
        _projectSpeaker = projectSpeaker;
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ProcessPriority = CampusPopulation.RosterAnimationPriority + 1;
        Resized += ResizeBubbles;
        SetProcess(false);
    }

    internal void Begin(int speakerSeat, AudioStreamPlayer player, string? text)
    {
        RemoveBubble(speakerSeat);
        if (text is null)
            return;

        var plate = new SubtitlePlate { Visible = false };
        AddChild(plate);
        plate.SetCaption(text, BubbleWidth());
        _bubbles.Add(speakerSeat, new(player, text, plate));
        SetProcess(true);
    }

    internal void Clear(AudioStreamPlayer player)
    {
        foreach (var (seat, bubble) in _bubbles)
        {
            if (bubble.Player == player)
            {
                RemoveBubble(seat);

                return;
            }
        }
    }

    internal void Clear()
    {
        foreach (int seat in _bubbles.Keys)
            RemoveBubble(seat);
    }

    public override void _Process(double delta)
    {
        _occupied.Clear();
        foreach (var (seat, bubble) in _bubbles)
        {
            if (!bubble.Player.HasStreamPlayback())
            {
                RemoveBubble(seat);
                continue;
            }

            if (_projectSpeaker(seat) is not { } head)
            {
                bubble.Plate.Hide();
                continue;
            }

            var plateSize = bubble.Plate.Size;
            float left = Mathf.Clamp(head.X - plateSize.X * 0.5f, RoomMargin, Mathf.Max(RoomMargin, Size.X - plateSize.X - RoomMargin));
            float top = Mathf.Max(RoomMargin, head.Y - plateSize.Y - HeadGap - SubtitlePlate.PointerHeight);
            var bounds = FitBubble(new(new Vector2(left, top), plateSize));

            bubble.Plate.Position = bounds.Position;
            bubble.Plate.AimPointer(head - bounds.Position - new Vector2(0, HeadGap));
            bubble.Plate.Show();
            _occupied.Add(bounds);
        }
    }

    private Rect2 FitBubble(Rect2 preferred)
    {
        foreach (var occupied in _occupied)
        {
            if (!preferred.Intersects(occupied))
                continue;

            var above = new Rect2(preferred.Position.X, occupied.Position.Y - preferred.Size.Y - BubbleSeparation, preferred.Size.X, preferred.Size.Y);
            if (Fits(above))
                return above;

            var left = new Rect2(occupied.Position.X - preferred.Size.X - BubbleSeparation, preferred.Position.Y, preferred.Size.X, preferred.Size.Y);
            if (Fits(left))
                return left;

            var right = new Rect2(occupied.End.X + BubbleSeparation, preferred.Position.Y, preferred.Size.X, preferred.Size.Y);
            if (Fits(right))
                return right;
        }

        return preferred;

        bool Fits(Rect2 candidate)
        {
            return candidate.Position.X >= RoomMargin && candidate.Position.Y >= RoomMargin && candidate.End.X <= Size.X - RoomMargin &&
                !_occupied.Exists(rect => rect.Intersects(candidate));
        }
    }

    private float BubbleWidth()
    {
        return Mathf.Min(MaximumWidth, Size.X - 2 * RoomMargin);
    }

    private void ResizeBubbles()
    {
        foreach (var bubble in _bubbles.Values)
            bubble.Plate.SetCaption(bubble.Text, BubbleWidth());
    }

    private void RemoveBubble(int seat)
    {
        if (!_bubbles.Remove(seat, out var bubble))
            return;

        RemoveChild(bubble.Plate);
        bubble.Plate.QueueFree();
        if (_bubbles.Count == 0)
            SetProcess(false);
    }
}
