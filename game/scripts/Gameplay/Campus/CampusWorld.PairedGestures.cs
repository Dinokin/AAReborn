using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusWorld
{
    private const float PairedGestureMidpointWeight = 0.5f;
    private PairedGesturePlacement? _pairedGesture;

    internal int? PairedGesturePartner => _pairedGesture is { } placement && MatchesPairedActor(placement.PartnerIdentity) ? placement.PartnerIdentity.Seat : null;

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

    internal static Basis AffectionFacing(int action, Basis initiator, Basis recipient) =>
        // 56DAD0 uses the second clip actor's facing. Request Kiss passes the requester second.
        action == (int)CampusAction.RequestKiss ? initiator : recipient;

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

    private sealed record PairedGesturePlacement(SelectedPlayerIdentity PlayerIdentity, CampusActorLocation Player, SelectedPlayerIdentity PartnerIdentity, CampusActorLocation Partner);
}