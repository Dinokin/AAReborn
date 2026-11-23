using AAReborn.Characters.Personalities;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial class AauModuleRuntime
{
    private enum SocialAction
    {
        AddMood = 54,
        ReplaceMood = 55,
        SetLoverItem = 56,
        SetFriendItem = 57,
        SetSexualItem = 58,
        SetRelationshipPoints = 62,
        SetLover = 75,
        SetOpinion = 99,
        ArrangeDate = 137,
        RecordPromise = 138
    }

    private enum SocialInteger
    {
        MoodStrength = 65,
        StrongestMood = 66,
        Opinion = 112,
        LoverDays = 140
    }

    private enum SocialBoolean
    {
        HasDate = 49,
        HasPromise = 50
    }

    private enum SocialString
    {
        LoverItem = 17,
        FriendItem = 18,
        SexualItem = 19
    }

    private static bool SupportsSocialAction(int id)
    {
        return (SocialAction)id is >= SocialAction.AddMood and <= SocialAction.SetSexualItem
            or SocialAction.SetRelationshipPoints or SocialAction.SetLover or SocialAction.SetOpinion
            or SocialAction.ArrangeDate or SocialAction.RecordPromise;
    }

    private static bool SupportsSocialExpression(AauValueType type, int id)
    {
        return type switch
        {
            AauValueType.Integer => (SocialInteger)id is SocialInteger.MoodStrength or SocialInteger.StrongestMood or SocialInteger.Opinion
                or SocialInteger.LoverDays,
            AauValueType.Boolean => (SocialBoolean)id is SocialBoolean.HasDate or SocialBoolean.HasPromise,
            AauValueType.String => (SocialString)id is >= SocialString.LoverItem and <= SocialString.SexualItem,
            _ => false
        };
    }

    private void SetRelationshipPoints(int owner, int target, ReadOnlySpan<float> weights, Func<int>? draw = null)
    {
        const float relationshipPointBudget = 900f;
        float total = weights[0] + weights[1] + weights[2] + weights[3] + weights[4];
        float factor = total > 0f ? relationshipPointBudget / total : 0f;
        Span<int> normalized =
        [
            unchecked((int)(weights[0] * factor)), unchecked((int)(weights[1] * factor)),
            unchecked((int)(weights[2] * factor)), unchecked((int)(weights[3] * factor))
        ];
        social?.ReplaceAauRelationshipPoints(owner, target, normalized, draw);
    }

    private sealed partial class AauInvocation
    {
        private void ExecuteSocialAction(int id, AauValue[] arguments)
        {
            if (runtime.CardActor(arguments[0].Integer) is not { } actor)
                return;

            switch ((SocialAction)id)
            {
                case SocialAction.AddMood:
                    actor.Mood.AddAauMood(arguments[1].Integer, arguments[2].Integer, triggerEvent.Draw);
                    return;
                case SocialAction.ReplaceMood:
                    actor.Mood.ReplaceAauMood(arguments[1].Integer, arguments[2].Integer, arguments[3].Integer, triggerEvent.Draw);
                    return;
                case >= SocialAction.SetLoverItem and <= SocialAction.SetSexualItem:
                    actor.SetAauItem((CreatorItem)(id - (int)SocialAction.SetLoverItem), arguments[1].String);
                    runtime.Social!.PublishAauRosterMember(actor);
                    return;
                case SocialAction.SetOpinion:
                    int target = arguments[2].Integer;
                    if (target != actor.Seat && runtime.CardActor(target) is not null)
                        actor.SetAauOpinion(target, arguments[1].Integer, arguments[3].Integer);
                    return;
                default:
                    break;
            }

            if (runtime.CardActor(arguments[1].Integer) is not { } other)
                return;

            switch ((SocialAction)id)
            {
                case SocialAction.SetRelationshipPoints:
                    runtime.SetRelationshipPoints(actor.Seat, other.Seat,
                        [arguments[2].Float, arguments[3].Float, arguments[4].Float, arguments[5].Float, arguments[6].Float], triggerEvent.Draw);
                    break;
                case SocialAction.SetLover:
                    actor.SetAauLover(other.Seat, arguments[2].Boolean);
                    break;
                case SocialAction.ArrangeDate:
                    CampusSocialState.RecordDate(actor, other);
                    break;
                case SocialAction.RecordPromise:
                    runtime.Social!.CompleteNpcPromiseConversation((int)CampusAction.LewdPromise, actor.Seat, other.Seat, runtime._timingCycleDay, (CampusPeriod)runtime._timingPeriod);
                    break;
                default:
                    throw new InvalidDataException($"AA2U social action {id} was not bound.");
            }
        }

        private AauValue EvaluateSocialExpression(AauValueType type, int id, AauValue[] arguments)
        {
            var actor = runtime.CardActor(arguments[0].Integer);

            return type switch
            {
                AauValueType.Integer => new(ReadSocialInteger((SocialInteger)id, actor, arguments)),
                AauValueType.Boolean => new(ReadSocialBoolean((SocialBoolean)id, actor, arguments[1].Integer)),
                AauValueType.String => new(actor?.AauItemName((CreatorItem)(id - (int)SocialString.LoverItem)) ?? ""),
                _ => throw new InvalidDataException($"AA2U social expression {type}/{id} was not bound.")
            };
        }

        private int ReadSocialInteger(SocialInteger expression, CampusSocialState.Actor? actor, AauValue[] arguments)
        {
            return expression switch
            {
                SocialInteger.MoodStrength => actor?.Mood.AauMoodStrength(arguments[1].Integer) ?? MissingCardAttribute,
                SocialInteger.StrongestMood => actor?.Mood.AauStrongestMood() ?? MissingCardAttribute,
                SocialInteger.Opinion when actor is not null && actor.Seat != arguments[2].Integer && runtime.CardActor(arguments[2].Integer) is not null =>
                    actor.AauOpinion(arguments[2].Integer, arguments[1].Integer),
                SocialInteger.Opinion => MissingCardAttribute,
                SocialInteger.LoverDays when actor is not null && runtime.CardActor(arguments[1].Integer) is not null => actor.DaysLovers(arguments[1].Integer),
                SocialInteger.LoverDays => 0,
                _ => throw new ArgumentOutOfRangeException(nameof(expression))
            };
        }

        private bool ReadSocialBoolean(SocialBoolean expression, CampusSocialState.Actor? actor, int toward)
        {
            if (actor is null || actor.Seat == toward || runtime.CardActor(toward) is not { } other)
                return false;

            return expression switch
            {
                SocialBoolean.HasDate => actor.Status.OutgoingDates.Contains(toward) || other.Status.OutgoingDates.Contains(actor.Seat),
                SocialBoolean.HasPromise => actor.Status.HasAauOutgoingPromise(toward),
                _ => throw new ArgumentOutOfRangeException(nameof(expression))
            };
        }
    }
}
