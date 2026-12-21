using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay.Actions;
using AAReborn.Settings;
using AAReborn.Ui.Campus.Dialogue;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private CampusSpeechBubbles? _speechBubbles;

    private void AddCampusSubtitles()
    {
        _speechBubbles = new CampusSpeechBubbles
        {
            Name = "CampusSpeechBubbles"
        };

        _speechBubbles.Configure(ProjectSubtitleSpeaker);
        AddChild(_speechBubbles);
        _speechBubbles.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    internal void AttachEncounterSpeechBubbles(Control backdrop)
    {
        if (_worldEncounter?.EncounterRoom == _room.PresentedRoom)
            MoveSpeechBubbles(backdrop);
    }

    private void MoveSpeechBubbles(Control parent)
    {
        if (_speechBubbles is not { } bubbles || bubbles.GetParent() == parent)
            return;

        bubbles.Reparent(parent, false);
        bubbles.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        if (parent == this)
            MoveChild(bubbles, _hud.GetIndex());
    }

    private void StopConversationVoices(CampusConversation conversation)
    {
        if (conversation.EntryBackdrop is not null)
        {
            StopNpcVoice();

            return;
        }

        _pendingGroupVoice = null;
        StopNpcLine(_details.PlayerSeat);

        CampusConversationReservation reservation = conversation.Reservation;
        StopNpcLine(reservation.Partner);

        if (reservation.AdditionalParticipant is { } participant)
            StopNpcLine(participant);
    }

    private void ShowCampusSubtitle(int seat, AudioStreamPlayer player, int? aboutSeat, SubtitleSubstitutions substitutions = default)
    {
        _speechBubbles?.Begin(seat, player, FindCampusSubtitle(player.Stream, aboutSeat, substitutions));
    }

    private string? FindCampusSubtitle(AudioStream voice, int? aboutSeat, SubtitleSubstitutions substitutions = default)
    {
        if (!GameSettings.Instance.SubtitlesEnabled)
            return null;

        string? subjectName = aboutSeat is { } subject && _details.Roster.TryGetValue(subject, out RosterMember? member) ? $"{member.Family} {member.Given}".Trim() : null;

        return Assets.Instance.Subtitles.Find(voice.ResourceName, substitutions with
        {
            SubjectName = subjectName
        });
    }

    private Vector2? ProjectSubtitleSpeaker(int seat)
    {
        if (_speechBubbles is not { } bubbles || !bubbles.IsVisibleInTree() || _room.PresentedRoom != _currentRoom || _map.Visible)
            return null;

        if (_conversation is { } conversation && (conversation.EntryBackdrop is not null || seat == _details.PlayerSeat || conversation.Reservation.Includes(seat)))
            return null;

        if (_worldEncounter is { } encounter && (encounter.EncounterRoom != _currentRoom || encounter.Includes(seat) || _autonomy?.EncounterInterruptionObserverSeat == seat))
            return null;

        Vector3? head = seat == _details.PlayerSeat && _autonomy is not null && _world.HasAutoPlayer && _avatar is { } player && player.IsVisibleInTree() ? player.SubtitleHeadPosition : _population.SubtitleHeadPosition(seat);

        return head is { } position ? _room.ProjectSubtitleAnchor(position, bubbles.Size) : null;
    }
}