using AAReborn.Gameplay.Campus;
using Godot;

namespace AAReborn.Ui.Campus;

internal partial class CampusSpeechBubbles : Control
{
    private const float MaximumWidth = 336;
    private const float RoomMargin = 8;
    private const float HeadGap = 8;
    private const float BubbleSeparation = 5;

    private readonly Dictionary<int, Bubble> _bubbles = [];
    private readonly List<Rect2> _occupied = [];
    private float _bubbleWidth;
    private Func<bool> _canShowSpeakerHeads = null!;
    private CampusRoomView _room = null!;
    private Func<int, Vector3?> _speakerHead = null!;

    internal void Configure(CampusRoomView room, Func<bool> canShowSpeakerHeads, Func<int, Vector3?> speakerHead)
    {
        _room = room;
        _canShowSpeakerHeads = canShowSpeakerHeads;
        _speakerHead = speakerHead;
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
        if (_bubbles.TryGetValue(speakerSeat, out Bubble? bubble) && bubble.Invitation)
            return;

        SetBubble(speakerSeat, player, text);
    }

    internal void BeginInvitation(int speakerSeat, string text)
    {
        SetBubble(speakerSeat, null, text);
    }

    private void SetBubble(int speakerSeat, AudioStreamPlayer? player, string? text, double? remaining = null)
    {
        RemoveBubble(speakerSeat);

        if (text is null)
            return;

        var plate = new SubtitlePlate
        {
            Visible = false
        };

        AddChild(plate);
        _bubbleWidth = BubbleWidth();
        plate.SetCaption(text, _bubbleWidth);

        _bubbles.Add(speakerSeat, new Bubble(player, text, plate)
        {
            Remaining = remaining
        });

        if (_bubbles.Count == 1)
            SetProcess(true);
    }

    internal CampusStandaloneBubbleCheckpoint[] CaptureStandalone(IReadOnlySet<int> restoredVoiceSeats)
    {
        var captions = new List<CampusStandaloneBubbleCheckpoint>();

        foreach ((int seat, Bubble bubble) in _bubbles)
        {
            if (bubble.Invitation)
            {
                captions.Add(new CampusStandaloneBubbleCheckpoint(seat, bubble.Text, null));
            }
            else if (!restoredVoiceSeats.Contains(seat))
            {
                double? remaining = bubble.Remaining;

                if (bubble.Player is { Playing: true, Stream: { } stream } player)
                    remaining = (stream.GetLength() - player.GetPlaybackPosition()) / player.PitchScale;

                if (remaining > 0)
                    captions.Add(new CampusStandaloneBubbleCheckpoint(seat, bubble.Text, remaining));
            }
        }

        return captions.ToArray();
    }

    internal void RestoreStandalone(IReadOnlyList<CampusStandaloneBubbleCheckpoint> captions)
    {
        foreach (CampusStandaloneBubbleCheckpoint caption in captions)
            SetBubble(caption.Seat, null, caption.Text, caption.Remaining);
    }

    internal void Clear(AudioStreamPlayer player)
    {
        foreach ((int seat, Bubble bubble) in _bubbles)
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

    internal void ClearInvitation()
    {
        foreach ((int seat, Bubble bubble) in _bubbles)
        {
            if (bubble.Invitation)
                RemoveBubble(seat);
        }
    }

    public override void _Process(double delta)
    {
        _occupied.Clear();
        Vector2 size = Size;
        float width = size.X;
        bool visible = IsVisibleInTree();
        bool showHeads = visible && _canShowSpeakerHeads();
        CampusRoomView.ProjectionPass projection = showHeads ? _room.BeginProjection(size) : default;

        foreach ((int seat, Bubble bubble) in _bubbles)
        {
            if (bubble.Remaining is { } remaining)
            {
                remaining -= delta;

                if (remaining <= 0)
                {
                    RemoveBubble(seat);

                    continue;
                }

                bubble.Remaining = remaining;
            }

            if (bubble.Player is { } player && !player.HasStreamPlayback())
            {
                RemoveBubble(seat);

                continue;
            }

            Vector2? speakerAnchor = showHeads && _speakerHead(seat) is { } position ? projection.Project(position) : null;

            if (speakerAnchor is null && !bubble.Invitation)
            {
                if (bubble.Shown)
                {
                    bubble.Plate.Hide();
                    bubble.Shown = false;
                }

                continue;
            }

            Vector2 head = speakerAnchor ?? new Vector2(width * 0.5f, RoomMargin);
            Vector2 plateSize = bubble.Plate.Size;
            float left = Mathf.Clamp(head.X - plateSize.X * 0.5f, RoomMargin, Mathf.Max(RoomMargin, width - plateSize.X - RoomMargin));
            float top = Mathf.Max(RoomMargin, head.Y - plateSize.Y - HeadGap - SubtitlePlate.PointerHeight);
            Rect2 bounds = FitBubble(new Rect2(new Vector2(left, top), plateSize), width);

            if (bubble.Position != bounds.Position)
            {
                bubble.Plate.Position = bounds.Position;
                bubble.Position = bounds.Position;
            }

            bubble.Plate.AimPointer(speakerAnchor.HasValue ? head - bounds.Position - new Vector2(0, HeadGap) : Vector2.Zero);

            if (!bubble.Shown)
            {
                bubble.Plate.Show();
                bubble.Shown = true;
            }

            _occupied.Add(bounds);
        }

        _room.SetSpeechBubblesVisible(visible && _occupied.Count != 0);
    }

    private Rect2 FitBubble(Rect2 preferred, float width)
    {
        foreach (Rect2 occupied in _occupied)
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
            if (candidate.Position.X < RoomMargin || candidate.Position.Y < RoomMargin || candidate.End.X > width - RoomMargin)
                return false;

            foreach (Rect2 earlier in _occupied)
            {
                if (earlier.Intersects(candidate))
                    return false;
            }

            return true;
        }
    }

    private float BubbleWidth() => Mathf.Min(MaximumWidth, Size.X - 2 * RoomMargin);

    private void ResizeBubbles()
    {
        if (_bubbles.Count == 0)
            return;

        float width = BubbleWidth();

        if (_bubbleWidth == width)
            return;

        _bubbleWidth = width;

        foreach (Bubble bubble in _bubbles.Values)
            bubble.Plate.SetCaption(bubble.Text, width);
    }

    private void RemoveBubble(int seat)
    {
        if (!_bubbles.Remove(seat, out Bubble? bubble))
            return;

        RemoveChild(bubble.Plate);
        bubble.Plate.QueueFree();

        if (_bubbles.Count == 0)
        {
            SetProcess(false);
            _room.SetSpeechBubblesVisible(false);
        }
    }

    private sealed record Bubble(AudioStreamPlayer? Player, string Text, SubtitlePlate Plate)
    {
        internal double? Remaining { get; set; }
        internal bool Shown { get; set; }
        internal Vector2 Position { get; set; }
        internal bool Invitation => Player is null && Remaining is null;
    }
}