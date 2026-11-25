using Godot;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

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

    private sealed record PairedGesturePlacement(SelectedPlayerIdentity PlayerIdentity, CampusActorLocation Player, SelectedPlayerIdentity PartnerIdentity, CampusActorLocation Partner);
    private PairedGesturePlacement? _pairedGesture;

    internal int? PairedGesturePartner => _pairedGesture is { } placement && MatchesPairedActor(placement.PartnerIdentity)
        ? placement.PartnerIdentity.Seat : null;

    internal CampusGesture StagePairedGesture(int actionId, int partnerSeat, CampusAffectionGestures gestures, bool playerInitiated)
    {
        int playerSeat = details.PlayerSeat;
        var partner = _locations[partnerSeat];
        var playerPose = PlayerLocation.Pose;
        var playerGesture = playerInitiated ? gestures.Initiator : gestures.Recipient;
        var partnerGesture = playerInitiated ? gestures.Recipient : gestures.Initiator;
        bool refused = playerGesture is CampusGesture.RefusalFirst or CampusGesture.RefusalSecond;
        var initiatorFacing = playerInitiated ? playerPose.Basis : partner.Pose.Basis;
        var recipientFacing = playerInitiated ? partner.Pose.Basis : playerPose.Basis;
        var facing = refused ? recipientFacing : AffectionFacing(actionId, initiatorFacing, recipientFacing);
        // 56DAD0 uses one midpoint. Action 44 takes the initiator's facing. Other paired gestures take the recipient's facing.
        var pose = new Transform3D(facing, playerPose.Origin.Lerp(partner.Pose.Origin, PairedGestureMidpointWeight));
        _pairedGesture = new(new(playerSeat, details.Roster[playerSeat].CharacterId), PlayerLocation, new(partnerSeat, details.Roster[partnerSeat].CharacterId), partner);

        // DEVIATION: original AAReborn moved the partner to the player's starting pose. Both now commit the midpoint. Reason: gameplay and presentation must agree.
        SetPairedPlayerLocation(playerSeat, new(PlayerLocation.Room, pose));
        Move(partnerSeat, PlayerLocation.Room, pose);
        SetMotion(playerSeat, new(false)
        {
            Action = actionId,
            Partner = partnerSeat,
            Gesture = playerGesture
        });
        SetMotion(partnerSeat, new(false)
        {
            Action = actionId,
            Partner = playerSeat,
            Gesture = partnerGesture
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
            SetMotion(playerSeat, new(false));

        if (restorePartner)
            SetMotion(partnerSeat, new(false));

        return true;
    }

    private bool MatchesPairedActor(SelectedPlayerIdentity actor)
    {
        return details.Roster.GetValueOrDefault(actor.Seat)?.CharacterId == actor.CharacterId;
    }

    private void SetPairedPlayerLocation(int seat, CampusActorLocation location)
    {
        SetPlayerLocation(location);
        if (_locations.ContainsKey(seat))
            _locations[seat] = location;
    }

    private const int MaximumKaraokeCompanions = 5;
    private Transform3D? _stationPlayerPose;
    private readonly Dictionary<int, Transform3D> _stationCompanionPoses = [];
    internal IEnumerable<int> KaraokeCompanions => _stationCompanionPoses.Keys;

    internal void PlaceDateReturn(int companion)
    {
        const int playerExitVariant = 0;
        const int companionExitVariant = 1;
        if (routes.DoorExitAnchor((int)CampusRoom.Station, (int)CampusRoom.MaleHome, playerExitVariant) is { } playerAnchor)
            SetPlayerPose(playerAnchor);

        if (routes.DoorExitAnchor((int)CampusRoom.Station, (int)CampusRoom.MaleHome, companionExitVariant) is { } companionAnchor)
            Move(companion, (int)CampusRoom.Station, companionAnchor);
    }

    internal void PlaceHomeReturn(int home, int partner)
    {
        const int returnAnchorVariant = 0;
        if (routes.DoorExitAnchor((int)CampusRoom.Station, home, returnAnchorVariant) is not { } anchor)
            return;

        SetPlayerPose(anchor);
        Move(partner, (int)CampusRoom.Station, anchor);
    }

    internal void RememberKaraokeParty(StationDeparture outing)
    {
        _stationPlayerPose = PlayerLocation.Room == (int)CampusRoom.Station ? PlayerLocation.Pose : null;
        _stationCompanionPoses.Clear();
        foreach (int companion in outing.Participants.Prepend(outing.Initiator))
        {
            if (companion != details.PlayerSeat && Location(companion) is { Room: (int)CampusRoom.Station } location && _stationCompanionPoses.Count < MaximumKaraokeCompanions)
                _stationCompanionPoses.Add(companion, location.Pose);
        }
    }

    internal void PlaceKaraokeParty(Transform3D playerSeat, Func<int, Transform3D?> readChair)
    {
        SetPlayerPose(playerSeat);
        int chair = 1;
        foreach (int companion in KaraokeCompanions)
        {
            if (readChair(chair++) is { } pose)
                Move(companion, (int)CampusRoom.Karaoke, pose);
        }
    }

    internal void RestoreKaraokePlayer()
    {
        if ((_stationPlayerPose ?? routes.DoorExitAnchor((int)CampusRoom.Station, (int)CampusRoom.Karaoke, GroupOutingStationExitVariant)) is { } pose)
            SetPlayerPose(pose);
    }

    internal void RestoreKaraokeCompanions()
    {
        foreach (var (companion, pose) in _stationCompanionPoses)
        {
            Move(companion, (int)CampusRoom.Station, pose);
            SetMotion(companion, new(false));
        }
        _stationCompanionPoses.Clear();
    }

    internal Transform3D GroupOutingStationArrival(int actionId, Transform3D fallback)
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

    internal float MovementSpeed(RosterMember member, bool running, float rate = 1)
    {
        return TranslationPerSecond * MovementCoefficient(member, running) * rate;
    }

    internal float TurningRate(RosterMember member, float rate)
    {
        return MovementCoefficient(member, false) * rate;
    }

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
    internal int? NativeGesture(int actorSeat)
    {
        return Motion(actorSeat).Gesture is { } gesture ? (int)gesture : null;
    }

    internal int? NativePairedGesture(int actorSeat, int partnerSeat, int action)
    {
        var actor = Motion(actorSeat);
        var partner = Motion(partnerSeat);

        return actor.Action == action && actor.Partner == partnerSeat && partner.Action == action && partner.Partner == actorSeat &&
            actor.Gesture is { } gesture ? (int)gesture : null;
    }

    internal CampusControllerMotion ControllerMotion(int actorSeat)
    {
        var motion = Motion(actorSeat);

        return new(motion.Walking, motion.Running, motion.Rate);
    }
}
