using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusControllerMotion(bool Walking, bool Running, float Rate);

internal readonly record struct CampusActorMotion(bool Walking, bool Running = false)
{
    internal int Action { get; init; } = (int)CampusAction.None;
    internal int Partner { get; init; } = -1;

    internal CampusGesture? Gesture { get; init; }

    internal float Rate { get; init; } = 1f;
    internal CampusEyeExpression EyeExpression { get; init; }
}

internal sealed record CampusMovementSources(Func<OriginalPersonalityCatalog> ReadPersonalities, Func<float?> ReadPlayerSpeedMultiplier);

internal sealed partial class CampusWorld
{
    // 5565C0/556CD0: delta(ms) * (1/17) * 90 * 0.003 * gait table * actor rate.
    private const float TranslationPerSecond = 1000f * 0.05882353f * 90f * 0.003f;
    private const float StrengthRatePerGrade = 0.2f;
    internal const int RainbowMovementTrait = 38;
    internal const int RainbowMovementRate = 3;

    internal void SetMotion(int seat, CampusActorMotion motion, bool selectGesture = false)
    {
        _motions[seat] = motion;
        MotionChanged?.Invoke(seat, selectGesture);
    }

    internal CampusActorMotion Motion(int seat) => _motions.GetValueOrDefault(seat, new CampusActorMotion(false));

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
}