using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusWorld
{
    // 5565C0/556CD0: delta(ms) * (1/17) * 90 * 0.003 * gait table * actor rate.
    private const float TranslationPerSecond = 1000f * 0.05882353f * 90f * 0.003f;
    private const float StrengthRatePerGrade = 0.2f;
    internal const int RainbowMovementTrait = 38;
    internal const int RainbowMovementRate = 3;
    private const float PairedGestureMidpointWeight = 0.5f;
    internal const int GroupOutingStationExitVariant = 0;

    private const int MaximumKaraokePartySize = 6;
    private readonly List<int> _karaokeParty = [];
    private int? _karaokeCaller;
    private PairedGesturePlacement? _pairedGesture;

    internal int? PairedGesturePartner => _pairedGesture is { } placement && MatchesPairedActor(placement.PartnerIdentity) ? placement.PartnerIdentity.Seat : null;

    internal IEnumerable<int> KaraokeCompanions => _karaokeParty.Where(seat => seat != details.PlayerSeat);

    private CampusPairedGestureCheckpoint? CapturePairedGesture()
    {
        if (_pairedGesture is not { } placement)
            return null;

        return new CampusPairedGestureCheckpoint(CaptureActor(placement.PlayerIdentity, placement.Player), CaptureActor(placement.PartnerIdentity, placement.Partner));

        CampusPairedActorCheckpoint CaptureActor(SelectedPlayerIdentity actor, CampusActorLocation origin) => new(actor.Seat, origin, MatchesPairedActor(actor));
    }

    private void RestorePairedGestureCheckpoint(CampusPairedGestureCheckpoint? checkpoint)
    {
        _pairedGesture = checkpoint is null ? null : new PairedGesturePlacement(ReadIdentity(checkpoint.Player), checkpoint.Player.Origin, ReadIdentity(checkpoint.Partner), checkpoint.Partner.Origin);

        SelectedPlayerIdentity ReadIdentity(CampusPairedActorCheckpoint actor)
        {
            // Loading a native class creates fresh identities for the saved roster.
            Guid? character = actor.MatchesRoster ? details.Roster.GetValueOrDefault(actor.Seat)?.CharacterId : null;

            return new SelectedPlayerIdentity(actor.Seat, character ?? Guid.Empty);
        }
    }

    internal CampusGesture? StageAffection(CampusSocialOutcome outcome)
    {
        bool isAcceptedAffection = outcome.Response == (int)CampusResponse.Accepted && outcome.Action is >= (int)CampusAction.Caress and <= (int)CampusAction.Touch or (int)CampusAction.RequestKiss or (int)CampusAction.RequestHug;
        bool hasRefusalGesture = outcome.Response == (int)CampusResponse.Refused && CampusAutonomy.HasRefusal(outcome.Action);

        if (!isAcceptedAffection && !hasRefusalGesture)
            return null;

        bool playerInitiated = outcome.InitiatorSeat == details.PlayerSeat;
        int partner = playerInitiated ? outcome.RecipientSeat : outcome.InitiatorSeat;

        if (Location(partner) is not { } location || location.Room != PlayerLocation.Room)
            return null;

        RosterMember initiatorMember = details.Roster[outcome.InitiatorSeat];
        RosterMember recipientMember = details.Roster[outcome.RecipientSeat];
        int difference = RosterCard.ReadCampusHeightCategory(initiatorMember.NativeCard) - RosterCard.ReadCampusHeightCategory(recipientMember.NativeCard);
        CampusAffectionGestures pairedGestures = outcome.Response == (int)CampusResponse.Refused ? new CampusAffectionGestures(CampusGesture.RefusalFirst, CampusGesture.RefusalSecond) : CampusAutonomy.Affection(outcome.Action, difference, recipientMember.Gender);

        return StagePairedGesture(outcome.Action, partner, pairedGestures, playerInitiated);
    }

    internal CampusGesture? StageMassage(int actionId, int initiator, int recipient)
    {
        if (actionId is not ((int)CampusAction.Massage or (int)CampusAction.RequestMassage))
            return null;

        bool playerInitiates = initiator == details.PlayerSeat;
        int partner = playerInitiates ? recipient : initiator;

        if (Location(partner) is not { } location || location.Room != PlayerLocation.Room)
            return null;

        bool playerIsGiver = playerInitiates != (actionId == (int)CampusAction.RequestMassage);

        return StagePairedGesture(actionId, partner, new CampusAffectionGestures(CampusGesture.MassageGive, CampusGesture.MassageReceive)
        {
            RecipientEyes = CampusEyeExpression.Closed
        }, playerIsGiver);
    }

    private CampusGesture StagePairedGesture(int actionId, int partnerSeat, CampusAffectionGestures gestures, bool playerInitiated)
    {
        int playerSeat = details.PlayerSeat;
        CampusActorLocation partner = _locations[partnerSeat];
        Transform3D playerPose = PlayerLocation.Pose;
        CampusGesture playerGesture = playerInitiated ? gestures.Initiator : gestures.Recipient;
        CampusGesture partnerGesture = playerInitiated ? gestures.Recipient : gestures.Initiator;
        bool refused = playerGesture is CampusGesture.RefusalFirst or CampusGesture.RefusalSecond;
        Basis initiatorFacing = playerInitiated ? playerPose.Basis : partner.Pose.Basis;
        Basis recipientFacing = playerInitiated ? partner.Pose.Basis : playerPose.Basis;
        Basis facing = refused ? recipientFacing : AffectionFacing(actionId, initiatorFacing, recipientFacing);
        var pose = new Transform3D(facing, playerPose.Origin.Lerp(partner.Pose.Origin, PairedGestureMidpointWeight));
        _pairedGesture = new PairedGesturePlacement(new SelectedPlayerIdentity(playerSeat, details.Roster[playerSeat].CharacterId), PlayerLocation, new SelectedPlayerIdentity(partnerSeat, details.Roster[partnerSeat].CharacterId), partner);

        // DEVIATION: original AAReborn moved the partner to the player's starting pose. Both now commit the midpoint. Reason: gameplay and presentation must agree.
        SetPairedPlayerLocation(playerSeat, new CampusActorLocation(PlayerLocation.Room, pose));
        Move(partnerSeat, PlayerLocation.Room, pose);

        SetMotion(playerSeat, new CampusActorMotion(false)
        {
            Action = actionId,
            Partner = partnerSeat,
            Gesture = playerGesture,
            EyeExpression = playerInitiated ? gestures.InitiatorEyes : gestures.RecipientEyes
        });

        SetMotion(partnerSeat, new CampusActorMotion(false)
        {
            Action = actionId,
            Partner = playerSeat,
            Gesture = partnerGesture,
            EyeExpression = playerInitiated ? gestures.RecipientEyes : gestures.InitiatorEyes
        });

        return playerGesture;
    }

    internal bool RestorePairedGesture()
    {
        if (_pairedGesture is not { } placement)
            return false;

        _pairedGesture = null;
        int playerSeat = placement.PlayerIdentity.Seat;
        int partnerSeat = placement.PartnerIdentity.Seat;
        bool restorePlayer = details.PlayerSeat == playerSeat && MatchesPairedActor(placement.PlayerIdentity);
        bool restorePartner = MatchesPairedActor(placement.PartnerIdentity) && _locations.ContainsKey(partnerSeat);

        if (restorePlayer)
            SetPairedPlayerLocation(playerSeat, placement.Player);

        if (restorePartner)
            Move(partnerSeat, placement.Partner.Room, placement.Partner.Pose);

        if (restorePlayer)
            SetMotion(playerSeat, new CampusActorMotion(false));

        if (restorePartner)
            SetMotion(partnerSeat, new CampusActorMotion(false));

        return true;
    }

    private bool MatchesPairedActor(SelectedPlayerIdentity actor) => details.Roster.GetValueOrDefault(actor.Seat)?.CharacterId == actor.CharacterId;

    private void SetPairedPlayerLocation(int seat, CampusActorLocation location)
    {
        SetPlayerLocation(location);

        if (_locations.ContainsKey(seat))
            _locations[seat] = location;
    }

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

    internal float MovementSpeed(RosterMember member, bool running, float rate = 1) => TranslationPerSecond * MovementCoefficient(member, running) * rate;

    internal float TurningRate(RosterMember member, float rate) => MovementCoefficient(member, false) * rate;

    internal float PlayerAnimationRate(CampusSocialState social)
    {
        int playerSeat = details.PlayerSeat;
        int strength = social.AbilityGrade(playerSeat, (int)CampusAbility.Strength);
        // 56C6A0: strength rank and Rainbow; the PC bypasses teacher/mood scaling.
        float rate = (1 + strength * StrengthRatePerGrade) * (social.HasTrait(playerSeat, RainbowMovementTrait) ? RainbowMovementRate : 1);

        if (movement.ReadPlayerSpeedMultiplier() is { } multiplier)
            rate *= multiplier;

        return rate;
    }

    private float MovementCoefficient(RosterMember member, bool running)
    {
        bool female = member.Gender != 0;
        int bodyVariant = RosterCard.ReadCampusBodyVariant(member.NativeCard, female);

        return movement.ReadPersonalities().CampusMovementCoefficient(member.Personality, female, bodyVariant, running);
    }

    // Preserve the native gesture index already selected by the controller.
    internal int? NativeGesture(int actorSeat) => Motion(actorSeat).Gesture is { } gesture ? (int)gesture : null;

    internal int? NativePairedGesture(int actorSeat, int partnerSeat, int action)
    {
        CampusActorMotion actor = Motion(actorSeat);
        CampusActorMotion partner = Motion(partnerSeat);

        return actor.Action == action && actor.Partner == partnerSeat && partner.Action == action && partner.Partner == actorSeat && actor.Gesture is { } gesture ? (int)gesture : null;
    }

    internal CampusControllerMotion ControllerMotion(int actorSeat)
    {
        CampusActorMotion motion = Motion(actorSeat);

        return new CampusControllerMotion(motion.Walking, motion.Running, motion.Rate);
    }

    private sealed record PairedGesturePlacement(SelectedPlayerIdentity PlayerIdentity, CampusActorLocation Player, SelectedPlayerIdentity PartnerIdentity, CampusActorLocation Partner);
}