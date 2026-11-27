using AAReborn.AssetLoading;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private CampusSpeechBubbles? _speechBubbles;

    private void AddCampusSubtitles()
    {
        _speechBubbles = new() { Name = "CampusSpeechBubbles" };
        _speechBubbles.Configure(ProjectSubtitleSpeaker);
        AddChild(_speechBubbles);
        _speechBubbles.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private void ShowCampusSubtitle(int seat, AudioStreamPlayer player, int? aboutSeat, CampusExchangeItemNames? exchangeItemNames = null)
    {
        if (_speechBubbles is null || !GameSettings.Instance.SubtitlesEnabled)
            return;

        string? subjectName = aboutSeat is { } subject && _details.Roster.TryGetValue(subject, out var member)
            ? $"{member.Family} {member.Given}".Trim()
            : null;
        string? caption = Assets.Instance.Subtitles.Find(player.Stream.ResourceName, subjectName, exchangeItemNames?.InitiatorItem, exchangeItemNames?.RecipientItem);
        _speechBubbles.Begin(seat, player, caption);
    }

    private Vector2? ProjectSubtitleSpeaker(int seat)
    {
        if (!IsVisibleInTree() || _room.PresentedRoom != _currentRoom || _conversation is not null || _map.Visible)
            return null;

        Vector3? head = seat == _details.PlayerSeat && _autonomy?.AutoPlayerControlled == true && _avatar is { } player && player.IsVisibleInTree()
            ? player.SubtitleHeadPosition
            : _population.SubtitleHeadPosition(seat);

        return head is { } position ? _room.ProjectSubtitleAnchor(position) : null;
    }
}
