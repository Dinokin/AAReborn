using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const string MeetingRelationshipTable = "jg2_01_02_07.lst";
    private const int MeetingRelationshipTableRows = 32;
    private const int MeetingRelationshipTableColumns = 4;
    private const int MeetingFulfilledRelationshipRow = 0;
    private int[]? _meetingRelationshipPoints;

    private static int MeetingSavedAction(Actor asker, int? playerResponseOverride)
    {
        //45B360 writes literal0 only for a manual player-sender request.
        if (asker.IsPlayer && !GameSession.EffectiveAutoPlayer && !playerResponseOverride.HasValue)
        {
            return 0;
        }

        //NPC pending AD0 starts at -1 until the separate deferred-command producer writes it.
        return -1;
    }

    internal void EnterMeetingPeriod(CampusPeriod incoming)
    {
        //519D30 promotes only when entering these free-time periods.
        if (incoming is not (CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs or CampusPeriod.Evening))
        {
            return;
        }
        foreach (var actor in _actors.Values)
        {
            actor.Status.PromoteMeetings();
        }
    }

    internal CampusDeferredCommand? ActiveMeetingCommand(int initiator, int recipient)
    {
        return _actors[initiator].Status.ActiveMeetingCommand(recipient, normalizeRequest: _planningPreferences is null);
    }

    internal void CompletePublicMeetingContact(
        int initiator,
        int recipient,
        int contactRoom,
        Func<int> draw)
    {
        if (initiator == recipient || !_actors.TryGetValue(initiator, out var sender) ||
            !_actors.TryGetValue(recipient, out var responder))
        {
            return;
        }

        //43C0E0 finishes each owner's outgoing/incoming records, then applies
        //543880 row0 in that outgoing request owner's relationship direction.
        CompleteOwner(sender, responder);
        CompleteOwner(responder, sender);

        void CompleteOwner(Actor meetingOwner, Actor counterpartActor)
        {
            bool outgoing = meetingOwner.Status.FulfillActiveMeeting(counterpartActor.Seat, contactRoom, sent: true);
            meetingOwner.Status.FulfillActiveMeeting(counterpartActor.Seat, contactRoom, sent: false);
            if (!outgoing || GetRules() is not { } rules)
            {
                return;
            }

            if (_meetingRelationshipPoints is null)
            {
                var table = ReadActivityTable(
                    MeetingRelationshipTable,
                    MeetingRelationshipTableRows,
                    MeetingRelationshipTableColumns);
                if (table is null)
                {
                    return;
                }
                _meetingRelationshipPoints = table[MeetingFulfilledRelationshipRow]
                    .Select(
                        ConvertMeetingRelationshipPoint)
                    .ToArray();
            }
            if (_meetingRelationshipPoints.Sum() == 0)
            {
                return;
            }

            //543880 gates the base sum only. Traits, orientation, backlog,
            //threshold moods and opinion refresh use the shared native policy.
            var relationship = _relationships[(meetingOwner.Seat, counterpartActor.Seat)];
            rules.ApplyRelationshipValues(
                _meetingRelationshipPoints,
                meetingOwner,
                counterpartActor,
                relationship,
                draw,
                requireTransformedSum: false);
            meetingOwner.RefreshContactHistory(counterpartActor.Seat);
            meetingOwner.RefreshGrievance(counterpartActor.Seat);
        }
    }

    private static int ConvertMeetingRelationshipPoint(float relationshipPoint)
    {
        return (int)relationshipPoint;
    }
}
