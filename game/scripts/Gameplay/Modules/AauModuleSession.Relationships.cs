using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Modules.Triggers;
using Actor = AAReborn.Gameplay.Class.Social.CampusSocialState.Actor;

namespace AAReborn.Gameplay.Modules;

internal sealed record AauRelationshipContext(int Target, int[] Points) : AauEventContext;

internal sealed partial class AauModuleSession
{
    internal const int RelationshipCapacity = 900;
    private const int MaximumRelationshipDelta = RelationshipCapacity * 100;

    internal void RewriteRelationship(int owner, int target, Span<int> points, Func<int> draw)
    {
        if (!HasListeners(AauEventId.RelationshipChanging))
            return;

        var change = new AauRelationshipContext(target, points.ToArray());
        Dispatch(new AauTriggerEvent(AauEventId.RelationshipChanging, owner, change, draw));
        change.Points.CopyTo(points);
    }

    private static void AddRelationshipOperations(Operations operations)
    {
        operations.Action(AauActionOpcode.AddCardLovePoints, static (invocation, operands) => AddSingleRelationshipAxis(invocation, operands, AauRelationshipAxis.Love));
        operations.Action(AauActionOpcode.AddCardLikePoints, static (invocation, operands) => AddSingleRelationshipAxis(invocation, operands, AauRelationshipAxis.Like));
        operations.Action(AauActionOpcode.AddCardDislikePoints, static (invocation, operands) => AddSingleRelationshipAxis(invocation, operands, AauRelationshipAxis.Dislike));
        operations.Action(AauActionOpcode.AddCardHatePoints, static (invocation, operands) => AddSingleRelationshipAxis(invocation, operands, AauRelationshipAxis.Hate));
        operations.Action(AauActionOpcode.AddCardPoints, AddRelationshipPoints);
        operations.Action(AauActionOpcode.SetCardPoints, ReplaceRelationshipPoints);
        operations.Action(AauActionOpcode.RelationshipPointChange, SetRelationshipDelta);
        operations.Action(AauActionOpcode.SetLover, SetLover);
        operations.Action(AauActionOpcode.ArrangeDate, ArrangeDate);
        operations.Action(AauActionOpcode.PromiseLewd, PromiseReward);
        operations.Expression(AauIntegerOpcode.GetCardLovePoints, static (invocation, operands) => ReadRelationshipPoints(invocation, operands, AauRelationshipAxis.Love));
        operations.Expression(AauIntegerOpcode.GetCardLikePoints, static (invocation, operands) => ReadRelationshipPoints(invocation, operands, AauRelationshipAxis.Like));
        operations.Expression(AauIntegerOpcode.GetCardDislikePoints, static (invocation, operands) => ReadRelationshipPoints(invocation, operands, AauRelationshipAxis.Dislike));
        operations.Expression(AauIntegerOpcode.GetCardHatePoints, static (invocation, operands) => ReadRelationshipPoints(invocation, operands, AauRelationshipAxis.Hate));
        operations.Expression(AauIntegerOpcode.GetLove, static (invocation, _) => ReadRelationshipDelta(invocation, AauRelationshipAxis.Love));
        operations.Expression(AauIntegerOpcode.GetLike, static (invocation, _) => ReadRelationshipDelta(invocation, AauRelationshipAxis.Like));
        operations.Expression(AauIntegerOpcode.GetDislike, static (invocation, _) => ReadRelationshipDelta(invocation, AauRelationshipAxis.Dislike));
        operations.Expression(AauIntegerOpcode.GetHate, static (invocation, _) => ReadRelationshipDelta(invocation, AauRelationshipAxis.Hate));
        operations.Expression(AauIntegerOpcode.RelationshipTowards, static (invocation, _) => new AauValue((invocation.Signal.Context as AauRelationshipContext)?.Target ?? NoSeat));
        operations.Expression(AauBooleanOpcode.IsLover, IsLover);
        operations.Expression(AauBooleanOpcode.GetHasLovers, HasLover);
        operations.Expression(AauBooleanOpcode.HasDateWith, HasDateWith);
        operations.Expression(AauBooleanOpcode.PromisedLewdRewardTo, HasPromisedReward);
    }

    private static AauValue ReadRelationshipPoints(Invocation invocation, AauValue[] operands, AauRelationshipAxis axis) => new(invocation.Session._game.Social.ModuleRelationshipPoints(operands[0].Integer, operands[1].Integer, (int)axis));

    private static AauValue ReadRelationshipDelta(Invocation invocation, AauRelationshipAxis axis) => new(invocation.Signal.Context is AauRelationshipContext context ? context.Points[(int)axis] : 0);

    private static int BoundedRelationshipDelta(int points) =>
        // DEVIATION: original accepts any signed delta; now caps the delta. Reason: converting an untrusted total into shuffled tokens can otherwise exhaust memory.
        Math.Clamp(points, -MaximumRelationshipDelta, MaximumRelationshipDelta);

    private static void SetRelationshipDelta(Invocation invocation, AauValue[] operands)
    {
        if (invocation.Signal.Context is not AauRelationshipContext relationship)
            return;

        for (var index = 0; index < relationship.Points.Length; index++)
            relationship.Points[index] = BoundedRelationshipDelta(operands[index].Integer);
    }

    private static void AddSingleRelationshipAxis(Invocation invocation, AauValue[] operands, AauRelationshipAxis axis)
    {
        AddRelationshipAxis(invocation, new CampusDirectedPair(operands[0].Integer, operands[1].Integer), axis, operands[2].Integer);
    }

    private static void AddRelationshipPoints(Invocation invocation, AauValue[] operands)
    {
        var axis = (AauRelationshipAxis)operands[2].Integer;

        if (Enum.IsDefined(axis))
            AddRelationshipAxis(invocation, new CampusDirectedPair(operands[0].Integer, operands[1].Integer), axis, operands[3].Integer);
    }

    private static void AddRelationshipAxis(Invocation invocation, CampusDirectedPair pair, AauRelationshipAxis axis, int points)
    {
        Span<int> deltas = stackalloc int[4];
        deltas[(int)axis] = BoundedRelationshipDelta(points);
        invocation.Session._game.Social.ApplyModuleRelationship(pair, deltas, false, invocation.Draw);
    }

    private static void ReplaceRelationshipPoints(Invocation invocation, AauValue[] operands)
    {
        ReplaceRelationshipPoints(invocation, new CampusDirectedPair(operands[0].Integer, operands[1].Integer), [
            operands[2].Float,
            operands[3].Float,
            operands[4].Float,
            operands[5].Float
        ], operands[6].Float);
    }

    internal static void ReplaceRelationshipPoints(Invocation invocation, CampusDirectedPair pair, ReadOnlySpan<float> weights, float spare)
    {
        float total = weights[0] + weights[1] + weights[2] + weights[3] + spare;
        float normalizer = total > 0 ? RelationshipCapacity / total : 0;
        Span<int> points = stackalloc int[4];

        for (var index = 0; index < points.Length; index++)
            points[index] = BoundedRelationshipDelta((int)(weights[index] * normalizer));

        invocation.Session._game.Social.ApplyModuleRelationship(pair, points, true, invocation.Draw);
    }

    internal static AauRelationshipPoints ReadDirectedRelationshipPoints(CampusSocialState social, CampusDirectedPair pair) => new(social.ModuleRelationshipPoints(pair.Owner, pair.Target, (int)AauRelationshipAxis.Love), social.ModuleRelationshipPoints(pair.Owner, pair.Target, (int)AauRelationshipAxis.Like), social.ModuleRelationshipPoints(pair.Owner, pair.Target, (int)AauRelationshipAxis.Dislike), social.ModuleRelationshipPoints(pair.Owner, pair.Target, (int)AauRelationshipAxis.Hate));

    private static AauValue Compatibility(Invocation context, AauValue[] p) => new(context.Session._game.Social.ActorAt(p[1].Integer) != null ? GetActor(context, p)?.CompatibilityWith(p[1].Integer) ?? 0 : 0);

    private static void SetCompatibility(Invocation context, AauValue[] p)
    {
        // The setter reads the byte-sized Boolean member of the integer target's native union.
        int target = unchecked((byte)p[1].Integer);

        if (context.Session._game.Social.ActorAt(target) != null)
            GetActor(context, p)?.SetCompatibility(target, p[2].Integer % 1000);
    }

    private static AauValue LoverDays(Invocation context, AauValue[] p) => new(context.Session._game.Social.ActorAt(p[1].Integer) != null ? GetActor(context, p)?.DaysLovers(p[1].Integer) ?? 0 : 0);

    private static AauValue Orientation(Invocation context, AauValue[] p, bool like)
    {
        if (GetActor(context, p) is not { } owner || context.Session._game.Social.ActorAt(p[1].Integer) is not { } other)
            return new AauValue(0);

        bool same = owner.Gender == other.Gender;

        float factor = (same != like) switch
        {
            true when owner.Orientation >= 2 => 1f,
            true when owner.Orientation != 0 => 0.5f,
            false when owner.Orientation <= 2 => 1f,
            false when owner.Orientation != 4 => 0.5f,
            _ => 0f
        };

        return new AauValue(factor);
    }

    private static bool HasOpinionField(Invocation context, AauValue[] p)
    {
        // DEVIATION: the original accepts arbitrary offsets into the opinion allocation; now restrict access to opinion state. Reason: an index must not address another actor's memory.
        bool field = p[1].Integer is >= Actor.FirstOpinionFlag and <= Actor.LastOpinionFlag or >= Actor.OpinionTimerStart and < Actor.OpinionRecordSize;

        return field && p[0].Integer != p[2].Integer && context.Session._game.Social.ActorAt(p[2].Integer) != null;
    }

    private static AauValue Opinion(Invocation context, AauValue[] p)
    {
        if (!HasOpinionField(context, p) || GetActor(context, p) is not { } actor)
            return new AauValue(-1);

        return new AauValue(actor.ModuleOpinion(p[2].Integer, p[1].Integer));
    }

    private static void SetOpinion(Invocation context, AauValue[] p)
    {
        if (HasOpinionField(context, p))
            GetActor(context, p)?.SetModuleOpinion(p[2].Integer, p[1].Integer, (byte)p[3].Integer);
    }

    private static void SetLover(Invocation invocation, AauValue[] operands)
    {
        CampusSocialState social = invocation.Session._game.Social;

        if (social.ActorAt(operands[0].Integer) is { } owner && social.ActorAt(operands[1].Integer) is { } partner)
            owner.SetModuleLoverFlag(partner.Seat, operands[2].Boolean);
    }

    private static AauValue IsLover(Invocation invocation, AauValue[] operands)
    {
        CampusSocialState social = invocation.Session._game.Social;
        int target = operands[1].Integer;

        return new AauValue(social.ActorAt(target) is not null && social.HasLover(operands[0].Integer, target));
    }

    private static AauValue HasLover(Invocation invocation, AauValue[] operands)
    {
        CampusSocialState social = invocation.Session._game.Social;
        Actor? owner = social.ActorAt(operands[0].Integer);

        if (owner is null)
            return new AauValue(false);

        foreach (int seat in invocation.Session._members.Keys)
        {
            if (owner.HasLover(seat))
                return new AauValue(true);
        }

        return new AauValue(false);
    }

    private static void ArrangeDate(Invocation invocation, AauValue[] operands)
    {
        CampusSocialState social = invocation.Session._game.Social;

        if (social.ActorAt(operands[0].Integer) is { } asker && social.ActorAt(operands[1].Integer) is { } responder && asker != responder)
            CampusSocialState.RecordDate(asker, responder);
    }

    private static AauValue HasDateWith(Invocation invocation, AauValue[] operands)
    {
        CampusSocialState social = invocation.Session._game.Social;
        Actor? first = social.ActorAt(operands[0].Integer);
        Actor? second = social.ActorAt(operands[1].Integer);

        return new AauValue(first is not null && second is not null && first != second && first.Status.DatePartners.Contains(second.Seat));
    }

    private static void PromiseReward(Invocation invocation, AauValue[] operands)
    {
        GameSession game = invocation.Session._game;

        if (game.Social.ActorAt(operands[0].Integer) is not { } promisor || game.Social.ActorAt(operands[1].Integer) is not { } receiver || promisor == receiver)
            return;

        var period = (CampusPeriod)game.ModuleCurrentPeriod;
        promisor.Status.RecordEncounterAgreement(receiver.Seat, true, game.ModuleCycleDay, period);
        receiver.Status.RecordEncounterAgreement(promisor.Seat, false, game.ModuleCycleDay, period);
    }

    private static AauValue HasPromisedReward(Invocation invocation, AauValue[] operands)
    {
        CampusSocialState social = invocation.Session._game.Social;
        Actor? first = social.ActorAt(operands[0].Integer);
        Actor? second = social.ActorAt(operands[1].Integer);

        return new AauValue(first is not null && second is not null && first != second && first.Status.HasUnprocessedOutgoingEncounterAgreement(second.Seat));
    }

    private enum AauRelationshipAxis
    {
        Love = 0,
        Like = 1,
        Dislike = 2,
        Hate = 3
    }
}