using Godot;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusWorld
{
    // 5565C0/556CD0: delta(ms) * (1/17) * 90 * 0.003 * gait table * actor rate.
    private const float TranslationPerSecond = 1000f * 0.05882353f * 90f * 0.003f;
    private const float StrengthRatePerGrade = 0.2f;
    private const int RainbowRate = 3;
    internal const int GroupOutingStationExitVariant = 0;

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

    internal float PlayerAnimationRate(RosterMember member)
    {
        var traits = RosterCard.ReadCampusPlayerMotionTraits(member.NativeCard);
        // 56C6A0: strength rank and Rainbow; the PC bypasses teacher/mood scaling.
        float rate = (1 + traits.StrengthGrade * StrengthRatePerGrade) * (traits.Rainbow ? RainbowRate : 1);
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
