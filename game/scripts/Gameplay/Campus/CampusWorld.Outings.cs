using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusWorld
{
    internal const int GroupOutingStationExitVariant = 0;
    private const int MaximumKaraokePartySize = 6;
    private int? _karaokeCaller;

    internal IEnumerable<int> KaraokeCompanions => _karaokeParty.Where(seat => seat != details.PlayerSeat);

    internal bool IsKaraokeActorVisible(int seat) => seat == _karaokeCaller || _karaokeParty.Contains(seat);

    internal void PlaceHomePartner(CampusHomeVisit visit)
    {
        Move(visit.Partner, visit.Room, PlayerLocation.Pose);
    }

    internal void PlacePairedReturn(int room, int sourceRoom, int partner)
    {
        // 59F8A0 with shared=1 applies the same authored return anchor to both actors.
        const int returnAnchorVariant = 0;

        if (routes.DoorExitAnchor(room, sourceRoom, returnAnchorVariant) is not { } anchor)
            return;

        PlaceOutingActor(details.PlayerSeat, room, anchor);
        PlaceOutingActor(partner, room, anchor);
    }

    private void SelectKaraokeSeats(StationDeparture outing, Func<int> draw)
    {
        _karaokeParty.Clear();
        _karaokeCaller = outing.Initiator;

        var candidates = new List<int>();

        foreach (int seat in outing.Participants.Distinct())
        {
            if (seat != outing.Initiator && (seat == details.PlayerSeat || Location(seat) is not null))
                candidates.Add(seat);
        }

        if (candidates.Contains(details.PlayerSeat))
            _karaokeParty.Add(details.PlayerSeat);

        // 59F2E0 shuffles the candidates before the cap and the entire selected party before assigning chairs.
        CampusRandom.Shuffle(candidates, draw);
        _karaokeParty.AddRange(candidates.Where(seat => seat != details.PlayerSeat).Take(MaximumKaraokePartySize - _karaokeParty.Count));
        CampusRandom.Shuffle(_karaokeParty, draw);
    }

    internal bool PlaceKaraokeParty(StationDeparture outing, Func<int, Transform3D?> readChair)
    {
        SelectKaraokeSeats(outing, CampusRandom.Draw);
        var occupiedChairs = new Dictionary<int, Transform3D>(_karaokeParty.Count);

        for (var chair = 0; chair < _karaokeParty.Count; chair++)
        {
            if (readChair(chair) is { } pose)
                occupiedChairs.Add(_karaokeParty[chair], pose);
        }

        _karaokeParty.RemoveAll(seat => !occupiedChairs.ContainsKey(seat));

        var playerSeated = false;

        // 59F2E0 transfers the whole party before putting the selected actors in chairs.
        foreach (int seat in outing.Participants.Prepend(outing.Initiator).Distinct())
        {
            Transform3D? seatPose = occupiedChairs.TryGetValue(seat, out Transform3D chairPose) ? chairPose : null;

            if (seat == details.PlayerSeat)
            {
                playerSeated = seatPose.HasValue;
                PlaceOutingActor(seat, (int)CampusRoom.Karaoke, seatPose ?? PlayerLocation.Pose);
            }
            else if (Location(seat) is { } location)
            {
                PlaceOutingActor(seat, (int)CampusRoom.Karaoke, seatPose ?? location.Pose);
            }
        }

        return playerSeated;
    }

    internal void StageKaraokeCompanion(int companion, int actionId, bool singing)
    {
        SetMotion(companion, new CampusActorMotion(false)
        {
            Action = actionId,
            Partner = details.PlayerSeat,
            Gesture = singing ? CampusGesture.KaraokeSinging : CampusGesture.KaraokeSeated
        });
    }

    internal void PlaceOutingStationReturn(StationDeparture outing, bool shared, Func<int> draw)
    {
        // 59F8A0 stages the caller at the venue exit. Karaoke first allocates separate points to the invitees.
        var station = (int)CampusRoom.Station;
        Transform3D arrival = OutingStationArrival(outing.ActionId, (Location(outing.Initiator) ?? PlayerLocation).Pose);
        PlaceOutingActor(outing.Initiator, station, arrival);
        IEnumerable<int> invitees = outing.Participants.Where(IsPresentInvitee).Distinct();

        if (shared)
        {
            foreach (int seat in invitees)
                PlaceOutingActor(seat, station, arrival);
        }
        else
        {
            foreach (int seat in invitees)
            {
                Transform3D pose = ReserveRoomPoint(seat, station, draw) is { } anchor ? CampusRoomRoutes.Upright(anchor.Pose) : arrival;
                PlaceOutingActor(seat, station, pose);
            }

            _karaokeParty.Clear();
            _karaokeCaller = null;
        }

        bool IsPresentInvitee(int seat) => seat != outing.Initiator && (seat == details.PlayerSeat || Location(seat) is not null);
    }

    private void PlaceOutingActor(int seat, int room, Transform3D pose)
    {
        if (Location(seat) is not null)
            Move(seat, room, pose);
        else if (seat == details.PlayerSeat)
            EnterPlayerRoom(room, pose);
        else
            return;

        SetMotion(seat, new CampusActorMotion(false));
    }

    internal Transform3D OutingStationArrival(int actionId, Transform3D fallback)
    {
        int venue = CampusAutonomy.OutingVenueRoom(actionId);

        return routes.DoorExitAnchor((int)CampusRoom.Station, venue, GroupOutingStationExitVariant) ?? fallback;
    }

    internal void PlaceOutingParticipantsAtStation(StationDeparture outing, Transform3D arrival)
    {
        // 59EF20 gathers the outing party even when the travel deadline has expired.
        foreach (int seat in outing.Participants.Prepend(outing.Initiator))
        {
            if (seat != details.PlayerSeat && Location(seat) is { Room: not (int)CampusRoom.Station })
                Move(seat, (int)CampusRoom.Station, arrival);
        }
    }
}