using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int NearbyInviteRouteRoomCount = 2;
    private const int WanderRunRollChoices = 100;
    private const int TeacherWanderRunThresholdOffset = 30;
    private const int RunningEnergeticMood = 0;
    private const int RunningEmbarrassedMood = 1;
    private const int RunningJealousMood = 2;
    private const int RunningAngryMood = 3;
    private const int RunningSadMood = 4;
    private const int RunningRelaxedMood = 5;
    private const int RunningArousedMood = 6;
    private const int RunningSeriousMood = 7;
    private const int RunningNormalMood = 8;
    private const int EnergeticOrArousedRunThreshold = 60;
    private const int EmbarrassedRunThreshold = 20;
    private const int JealousRunThreshold = 40;
    private const int AngryRunThreshold = 80;
    private const int SeriousOrNormalRunThreshold = 40;
    private const float TeacherAnimationScale = 1.5f;
    private const int LocomotionLoveAxis = 0;
    private const int LocomotionLikeAxis = 1;
    private const int LocomotionStrongRelationshipLevel = 0;
    private const float RelationshipAnimationBonus = .2f;
    private const float SpecialAttackAnimationRate = .7f;
    private const float DistantInviteAnimationRate = 1.8f;
    private const float NearbyInviteAnimationRate = 1.3f;
    private const float SingleRoomInviteAnimationRate = 1.4f;
    private const float ObservationAnimationRate = 1.5f;
    private const float EnergeticWanderAnimationRate = 1.3f;
    private const float EmbarrassedWanderAnimationRate = .7f;
    private const float JealousWanderAnimationRate = 1.2f;
    private const float AngryWanderAnimationRate = 1.5f;
    private const float SadWanderAnimationRate = .6f;
    private const float RelaxedWanderAnimationRate = .8f;
    private const float SeriousWanderAnimationRate = 1.1f;
    private const float NormalWanderAnimationRate = .9f;

    private bool ShouldRun(int actorSeat, int currentRoom, NpcPlan plan)
    {
        int action = plan.Action;

        if (plan.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome && !plan.TargetSeat.HasValue)
            return currentRoom != (int)CampusRoom.Station;

        if (action == (int)CampusAction.InviteToEncounter)
            return _world.Routes.GetRoute(currentRoom, plan.Room).Count > NearbyInviteRouteRoomCount;

        if (action is (int)CampusAction.TogetherForever or (int)CampusAction.Murder)
            return false;

        if (action >= 0)
            return true;

        if (actorSeat == GameSession.TeacherSeat)
            return false;

        int teacherRunThresholdOffset = _world.Location(GameSession.TeacherSeat) is { } teacher && teacher.Room == currentRoom ? TeacherWanderRunThresholdOffset : 0;
        int roll = _draw() % WanderRunRollChoices;

        // AA2Play 0x575e10 mood and teacher adjustment for action -1.
        return _social.MoodAxis(actorSeat) switch
        {
            RunningEnergeticMood or RunningArousedMood => roll < EnergeticOrArousedRunThreshold - teacherRunThresholdOffset,
            RunningEmbarrassedMood => roll < EmbarrassedRunThreshold - teacherRunThresholdOffset,
            RunningJealousMood => roll < JealousRunThreshold - teacherRunThresholdOffset,
            RunningAngryMood => roll < AngryRunThreshold - teacherRunThresholdOffset,
            RunningSeriousMood or RunningNormalMood => roll > SeriousOrNormalRunThreshold - teacherRunThresholdOffset,
            RunningSadMood or RunningRelaxedMood => false,
            _ => false
        };
    }

    private float AnimationRate(Routine routine)
    {
        // 56C6A0's PC-identity branch precedes all NPC action/mood/teacher
        // logic, including while auto-PC uses the shared planner.
        if (routine.Seat == _class.PlayerSeat)
            return _world.PlayerAnimationRate(_social);

        // 56C6A0 supplies the same scalar to locomotion and 5589D0 animation advancement.
        float teacher = routine.Seat == GameSession.TeacherSeat ? TeacherAnimationScale : 1;
        float trait = _social.HasTrait(routine.Seat, CampusWorld.RainbowMovementTrait) ? CampusWorld.RainbowMovementRate : 1;
        int? selectedPartner = routine.Plan.Action == (int)CampusAction.StalkFromAfar ? routine.OrdinaryLink?.ControllerTarget : routine.Plan.TargetSeat;
        float bonus = selectedPartner is { } partner && (_social.RelationshipLevel(routine.Seat, partner, LocomotionLoveAxis) == LocomotionStrongRelationshipLevel || _social.RelationshipLevel(routine.Seat, partner, LocomotionLikeAxis) == LocomotionStrongRelationshipLevel) ? RelationshipAnimationBonus : 0;

        if (routine.Plan.Action is (int)CampusAction.TogetherForever or (int)CampusAction.Murder)
            return (bonus + SpecialAttackAnimationRate) * teacher;

        if (routine.Plan.Action == (int)CampusAction.InviteToEncounter && _world.Location(routine.Seat) is { } location)
        {
            int routeRoomCount = _world.Routes.GetRoute(location.Room, routine.Plan.Room).Count;

            float rate = routeRoomCount switch
            {
                > NearbyInviteRouteRoomCount => DistantInviteAnimationRate,
                NearbyInviteRouteRoomCount => NearbyInviteAnimationRate,
                1 => SingleRoomInviteAnimationRate,
                _ => 1
            };

            return (bonus + rate) * teacher * trait;
        }

        if (routine.Plan.Action != (int)CampusAction.None)
            return (bonus + 1) * teacher * trait;

        if (routine.ObservingFight || routine.PublicReactionEscape || _encounterReactionActors.Contains(routine.Seat))
            return (bonus + ObservationAnimationRate) * teacher * trait;

        _ = _draw(); // 56C8CE consumes a draw even though its result is overwritten.
        int wanderMoodAxis = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? RunningArousedMood : _social.MoodAxis(routine.Seat);

        ReadOnlySpan<float> moodSpeed =
        [
            EnergeticWanderAnimationRate,
            EmbarrassedWanderAnimationRate,
            JealousWanderAnimationRate,
            AngryWanderAnimationRate,
            SadWanderAnimationRate,
            RelaxedWanderAnimationRate,
            1,
            SeriousWanderAnimationRate,
            NormalWanderAnimationRate
        ];

        return (bonus + ((uint)wanderMoodAxis < moodSpeed.Length ? moodSpeed[wanderMoodAxis] : 1)) * teacher * trait;
    }

    private float MovementScaleFor(int actorSeat) => actorSeat == _class.PlayerSeat ? 1 : _movementScale;
}