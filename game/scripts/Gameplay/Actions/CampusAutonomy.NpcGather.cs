using Godot;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int NpcGatherAnnouncementRow = 48;

    internal enum NpcGatherPhase
    {
        Announce = 0,
        Hold = 1,
        CheckInvitees = 2,
        WaitForAnnouncement = 3,
        RouteParticipants = 4,
        Complete = 5,
    }

    private readonly Dictionary<Gathering, NpcGatherPhase> _npcGathers = new(ReferenceEqualityComparer.Instance);

    private bool IsNpcGather(Gathering gathering)
    {
        return gathering.Group is { ActionId: (int)CampusAction.GatherAround, PlayerResponded: false } &&
        !HasManualPlayer(gathering);
    }

    private bool ContinueNpcGather(Gathering gathering)
    {
        var phase = _npcGathers.GetValueOrDefault(gathering);
        switch (phase)
        {
            case NpcGatherPhase.Announce:
                AnnounceNpcGather(gathering);
                break;
            case NpcGatherPhase.Hold:
                HoldNpcGather(gathering);
                break;
            case NpcGatherPhase.CheckInvitees:
                return CheckNpcGatherInvitees(gathering);
            case NpcGatherPhase.WaitForAnnouncement:
                return WaitForNpcGatherAnnouncement(gathering);
            case NpcGatherPhase.RouteParticipants:
                RouteNpcGatherParticipants(gathering);
                break;
            case NpcGatherPhase.Complete:
            default:
                // 59EB90 releases the task on the following update, even during travel.
                _npcGathers.Remove(gathering);

                return true;
        }
        _npcGathers[gathering] = phase + 1;

        return false;
    }

    private void AnnounceNpcGather(Gathering gathering)
    {
        // 5A9CB0 calls 59DCD0 only when 5603A0 finds the caller in the PC's room.
        if (_world.Location(gathering.Initiator) is { } caller &&
            caller.Room == _callbacks.PlayerLocation().Room &&
            _class.Roster.TryGetValue(gathering.Initiator, out var member) &&
            CampusConversationLines.GroupLine(
                _class,
                member.Personality,
                NpcGatherAnnouncementRow,
                null) is { } line)
        {
            var voice = line.Voice(member.Personality);
            double captionDuration = line.Caption.Length * CaptionSecondsPerCharacter;
            double readingDuration = Math.Clamp(captionDuration, MinimumCaptionDurationSeconds, MaximumCaptionDurationSeconds);
            var playback = voice is { } clip ? _callbacks.PrepareSpeech?.Invoke(new(gathering.Initiator, caller.Room, clip)) : null;
            PrepareGroupVoice(gathering, playback, StartAnnouncement);

            return;

            void StartAnnouncement(double duration)
            {
                gathering.GroupDialogueUntil = _clock + Math.Max(readingDuration, duration);
                gathering.GroupSpeechUntil = gathering.GroupDialogueUntil;
                CallGroup();
            }
        }
        CallGroup();

        void CallGroup()
        {
            _world.SetMotion(gathering.Initiator, new(false)
            {
                Action = (int)CampusAction.GatherAround,
                Gesture = CampusGesture.CallGroup
            });
        }
    }

    private void HoldNpcGather(Gathering gathering)
    {
        // 59D080 and request(P,0,2) hold everyone while the announcement plays.
        foreach (int seat in gathering.Seats)
        {
            if (_routines.TryGetValue(seat, out var waiting))
            {
                WaitAtDestination(waiting);
            }
        }
        // 5775D0 preserves low animation51 when the caller enters idle.
        _world.SetMotion(gathering.Initiator, new(false)
        {
            Action = (int)CampusAction.GatherAround,
            Gesture = CampusGesture.CallGroup
        });
    }

    private bool CheckNpcGatherInvitees(Gathering gathering)
    {
        if (gathering.Invitees.Count == 0)
        {
            if (_clock < gathering.GroupSpeechUntil)
            {
                return false;
            }

            _npcGathers.Remove(gathering);

            return true;
        }
        _npcGathers[gathering] = NpcGatherPhase.WaitForAnnouncement;

        return false;
    }

    private bool WaitForNpcGatherAnnouncement(Gathering gathering)
    {
        if (_clock < gathering.GroupSpeechUntil)
        {
            return false;
        }

        _npcGathers[gathering] = NpcGatherPhase.RouteParticipants;

        return false;
    }

    private void RouteNpcGatherParticipants(Gathering gathering)
    {
        // Native phase4 commits 5A0BC0/5A0C10 before assigning participant routes.
        _social.BeginSocialGathering(
            gathering.Group!,
            _draw);
        gathering.WaitingToGather = false;
        foreach (int participant in gathering.Invitees)
        {
            if (_routines.TryGetValue(participant, out var routine))
            {
                PrepareGatheringLeg(routine, gathering);
            }
        }

    }
}
