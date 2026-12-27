using AAReborn.Content.Original;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const double ParticipantReactionDelayMilliseconds = 60000;
    private const int MinimumParticipantReactionWitnesses = 1;
    private readonly Dictionary<int, double> _encounterParticipantElapsed = [];

    private void UpdateEncounterParticipantReactions(Routine routine, NpcEncounterState encounter)
    {
        CampusEncounterRequest request = encounter.Session.Request;

        if (request.EncounterRoom is < 0 or >= CampusRoomId.PublicRoomCount)
            return;

        int originalFirstSeat = encounter.Session.InitiatorIsFirst ? request.InitiatorSeat : request.RecipientSeat;
        int originalSecondSeat = encounter.Session.InitiatorIsFirst ? request.RecipientSeat : request.InitiatorSeat;
        CampusEncounterReaction? firstReaction = SelectPublicEncounterParticipantReaction(originalFirstSeat, request, _publicContactFrameMilliseconds);
        CampusEncounterReaction? reaction = SelectPublicEncounterParticipantReaction(originalSecondSeat, request, _publicContactFrameMilliseconds) ?? firstReaction;

        switch (reaction)
        {
            case CampusEncounterReaction.Continue:
                encounter.Session.RecordPublicReaction(false, true);
                encounter.Session.RecordPublicReaction(false, false);

                break;
            case CampusEncounterReaction.Stop:
            case CampusEncounterReaction.StopAlternate:
                // 43FAE5 finalizes both snapshots before the second role's flag is written.
                encounter.Session.RecordPublicReaction(true, true);
                CompleteNpcEncounter(routine, encounter);
                encounter.Session.RecordPublicReaction(true, false);

                break;
            case null:
                break;
            default:
                throw new InvalidOperationException("Unknown native encounter reaction.");
        }
    }

    private CampusEncounterReaction? SelectEncounterParticipantReaction(int participant, CampusEncounterRequest request, double milliseconds) => request.EncounterRoom is < 0 or >= CampusRoomId.PublicRoomCount ? null : SelectPublicEncounterParticipantReaction(participant, request, milliseconds);

    private CampusEncounterReaction? SelectPublicEncounterParticipantReaction(int participant, CampusEncounterRequest request, double milliseconds)
    {
        PublicPerception perception = ReadPublicPerception(participant);

        if (perception.PerceivedSeats.Length <= MinimumParticipantReactionWitnesses)
            return null;

        double accumulated = _encounterParticipantElapsed.GetValueOrDefault(participant) + milliseconds;
        double elapsed = Math.Min(ParticipantReactionDelayMilliseconds, accumulated);
        _encounterParticipantElapsed[participant] = elapsed;

        if (elapsed < ParticipantReactionDelayMilliseconds)
            return null;

        CampusEncounterReaction? reaction = _social.SelectEncounterParticipantReaction(participant, request, perception.PerceivedSeats, perception.OtherRoomSeats, _draw);

        if (reaction.HasValue)
            _encounterParticipantElapsed[participant] = 0;

        return reaction;
    }

    internal bool PublicReactionStopsEncounter(CampusEncounterSession session, double delta)
    {
        CampusEncounterRequest request = session.Request;
        int partner = request.InitiatorSeat == request.ScenePlayerSeat(_class.PlayerSeat) ? request.RecipientSeat : request.InitiatorSeat;

        if (SelectEncounterParticipantReaction(partner, request, delta * EncounterMillisecondsPerSecond) is not { } reaction)
            return false;

        bool stopped = reaction is CampusEncounterReaction.Stop or CampusEncounterReaction.StopAlternate;
        session.RecordPublicReaction(stopped, partner == request.InitiatorSeat == session.InitiatorIsFirst);

        if (reaction == CampusEncounterReaction.StopAlternate)
            session.RetreatingCompanionSeat = partner;

        return stopped;
    }

    internal void BeginEncounterCompanionRetreat(int companionSeat)
    {
        // 439510 consumes the stop flag from 4831C0 and reads MP_tousou for campus rooms.
        if (_world.Location(companionSeat) is not { } location || location.Room is < 0 or >= CampusRoomId.PublicRoomCount)
            return;

        int destination = _world.Routes.DismissalRoom(location.Room);

        if (destination is >= 0 and < CampusRoomId.PublicRoomCount && destination != location.Room)
            QueueEscapeTravel(companionSeat, destination);
    }
}