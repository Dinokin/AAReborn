using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int IdleObservationReactionDelayMilliseconds = 10000;
    private const int ExtendedIdleObservationMilliseconds = 999999;

    private static readonly NpcReactionToken[] IdleObservationTokens =
    [
        NpcReactionToken.AlternatePartner,
        NpcReactionToken.ExtendIdleObservation,
        NpcReactionToken.None,
        NpcReactionToken.Escape
    ];

    private NpcReactionToken? SelectIdleObservationReaction(int observer, int room, HashSet<int> busy)
    {
        if (!_idleGreetingPoses.TryGetValue(observer, out IdleGreetingPose? pose) || pose.Phase != IdleGreetingPhase.Observation || room is < 0 or >= CampusRoomId.PublicRoomCount || busy.Contains(observer) || _routines.ContainsKey(observer))
            return null;

        pose.ReactionMilliseconds = Math.Min(IdleObservationReactionDelayMilliseconds, pose.ReactionMilliseconds + _publicContactFrameMilliseconds);

        if (pose.ReactionMilliseconds < IdleObservationReactionDelayMilliseconds || !_aggregatePerceivedSeats.TryGetValue(observer, out int[]? perceived) || perceived.Length == 0)
            return null;

        // 50B380 records near actors first. 511240 appends the distinct
        // sight vector from 50B310. 4320E0 shuffles that merged order.
        int candidate = perceived[CampusRandom.FirstShuffledIndex(perceived.Length, _draw)];

        int[] occupants = OtherRoomSeats(observer).ToArray();
        int[] weights = _social.IdleObservationWeights(observer, candidate, occupants, _world.SchoolDay.ClothingState(observer));

        if (weights.Aggregate(0, (sum, weight) => unchecked(sum + weight)) == 0)
            return null;

        float total = 0;

        for (var index = 0; index < weights.Length; index++)
        {
            if (!EncounterGlobalOperationEnabled((int)IdleObservationTokens[index]))
                weights[index] = 0;

            total += weights[index];
        }

        float threshold = CampusRandom.ToUnit(_draw()) * total;

        return CampusAiMath.FindWeightedIndex(weights, threshold) is { } selectedIndex ? IdleObservationTokens[selectedIndex] : NpcReactionToken.None;
    }

    private bool DispatchIdleObservationReaction(int observer, int room, NpcReactionToken token, HashSet<int> busy)
    {
        IdleGreetingPose pose = _idleGreetingPoses[observer];

        switch (token)
        {
            case NpcReactionToken.None:
                break;
            case NpcReactionToken.ExtendIdleObservation:
                // 577910 compares the original elapsed clock with the new limit.
                pose.Until = pose.Started + ExtendedIdleObservationMilliseconds / CampusMillisecondsPerSecond;
                _ready[observer] = pose.Until;

                break;
            case NpcReactionToken.AlternatePartner:
                int target = SelectEncounterAlternativePartner(observer, room);

                if (target < 0 || !CampusInteractionRules.InteractionEnabled(NativePublicContactMode, target == _class.PlayerSeat, observer == _class.PlayerSeat, CampusSocialRules.AdditionalFlag))
                    return false;

                var plan = new NpcPlan((int)CampusAction.InviteToEncounter, target, room);
                var routine = new Routine(observer, plan, ShouldRun(observer, room, plan));

                if (!PrepareLeg(routine))
                {
                    routine.Stage = RoutineStage.PendingRoute;
                    _world.SetMotion(observer, new CampusActorMotion(false));
                }

                ClearIdleGreetingPose(observer);
                _routines[observer] = routine;
                busy.Add(observer);

                break;
            case NpcReactionToken.Escape:
                var choice = new NpcReactionChoice((int)NpcReactionCategory.IdleObservation, (int)token, NoActivitySeat);

                if (_world.Routes.DismissalRoom(room) is < 0 or >= CampusRoomId.PublicRoomCount)
                    return false;

                ClearIdleGreetingPose(observer);
                BeginPublicReactionEscape(observer, room, choice, busy);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(token));
        }

        pose.ReactionMilliseconds = 0;

        return true;
    }
}