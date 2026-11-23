using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Modules.Compatibility.AA2U.Language;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial class AauModuleRuntime
{
    private sealed partial class AauInvocation(AauModuleRuntime runtime, CardState card, AauTriggerEvent triggerEvent)
    {
        private const int MissingSeat = -1;
        private const int MissingAction = -1;
        private const int MissingCardAttribute = -1;
        private const int RollPercentOutcomes = 100;
        private const int ReplyOutcomeCount = 3;
        private const float NativeRandomMaximum = 32767f;

        private enum Ability
        {
            Intelligence = 0,
            Strength = 1
        }

        private AauNpcResponse? BeforeReply => triggerEvent.Id == AauEventId.NpcResponse ? triggerEvent.Reply : null;
        private AauNpcResponse? AfterReply => triggerEvent.Id == AauEventId.NpcAfterResponse ? triggerEvent.Reply : null;
        private AauPlayerReply? BeforePlayerReply => triggerEvent.Id == AauEventId.PlayerResponse ? triggerEvent.PlayerReply : null;
        private AauPlayerConversation? PlayerConversationUpdate => triggerEvent.Id is AauEventId.PlayerConversationState or AauEventId.PlayerConversationLine ? triggerEvent.PlayerConversation : null;

        internal void Action(int id, AauValue[] arguments)
        {
            switch ((HostAction)id)
            {
                case HostAction.CallLua:
                    CallLua(AauValueType.Invalid, arguments[0].String);
                    break;
                case >= HostAction.AddLovePoints and <= HostAction.AddHatePoints:
                    runtime.AddRelationshipPoints(arguments[0].Integer, new(arguments[1].Integer, (AauRelationshipAxis)(id - (int)HostAction.AddLovePoints), arguments[2].Integer), triggerEvent.Draw);
                    break;
                case HostAction.AddPoints:
                    var selectedAxis = (AauRelationshipAxis)arguments[2].Integer;
                    if (selectedAxis is >= AauRelationshipAxis.Love and <= AauRelationshipAxis.Hate)
                        runtime.AddRelationshipPoints(arguments[0].Integer, new(arguments[1].Integer, selectedAxis, arguments[3].Integer), triggerEvent.Draw);
                    break;
                case HostAction.SetNormalResponseSuccess:
                    if (BeforeReply is { } normalSuccess)
                        normalSuccess.Response = ResponseSuccess(arguments[0]);
                    break;
                case HostAction.SetNormalResponseChance:
                    if (BeforeReply is { } normalChance)
                        normalChance.Chance = arguments[0].Integer;
                    break;
                case HostAction.SetNormalResponse:
                    if (BeforeReply is { } answer)
                        answer.Response = arguments[0].Integer % ReplyOutcomeCount;
                    break;
                case HostAction.SetStrongResponseSuccess:
                    if (BeforeReply is { } strongSuccess)
                        strongSuccess.StrongResponse = ResponseSuccess(arguments[0]);
                    break;
                case HostAction.SetStrongResponseChance:
                    if (BeforeReply is { } strongChance)
                        strongChance.StrongChance = arguments[0].Integer;
                    break;
                case HostAction.SetAbsoluteResponseSuccess:
                    if (BeforeReply is { } absoluteSuccess)
                        absoluteSuccess.AbsoluteResponse = ResponseSuccess(arguments[0]);
                    break;
                case HostAction.SetAbsoluteResponseChance:
                    if (BeforeReply is { } absoluteChance)
                        absoluteChance.AbsoluteChance = arguments[0].Integer;
                    break;
                case HostAction.SetNormalPlayerResponse:
                    if (BeforePlayerReply is { } normalPlayerReply)
                        normalPlayerReply.Normal = (AauPlayerChoice)arguments[0].Integer;
                    break;
                case HostAction.SetStrongPlayerResponse:
                    if (BeforePlayerReply is { } strongPlayerReply)
                        strongPlayerReply.Strong = (AauPlayerChoice)arguments[0].Integer;
                    break;
                case HostAction.SetAbsolutePlayerResponse:
                    if (BeforePlayerReply is { } absolutePlayerReply)
                        absolutePlayerReply.Absolute = (AauPlayerChoice)arguments[0].Integer;
                    break;
                case HostAction.ChangePlayerTarget:
                    runtime.SetPlayerTarget(arguments[0].Integer);
                    break;
                case >= HostAction.SetCardInteger and <= HostAction.SetCardBoolean:
                    if (runtime._cards.TryGetValue(arguments[0].Integer, out var target))
                    {
                        string key = arguments[1].String;
                        target.Atoms[key] = arguments[2];
                        target.AtomsChanged = true;
                        runtime.Storage.SetCard(target.StorageKey, key, arguments[2]);
                    }
                    break;
                case >= HostAction.RemoveCardInteger and <= HostAction.RemoveCardBoolean:
                    RemoveAtom((HostAction)id, arguments);
                    break;
                case >= HostAction.SetClassInteger and <= HostAction.SetClassBoolean:
                    runtime.Storage.SetClass(arguments[0].String, arguments[1]);
                    break;
                case HostAction.SetRelationshipChange:
                    if (triggerEvent.Relationship is { } relationship)
                    {
                        for (int axis = 0; axis < relationship.Points.Length; axis++)
                            relationship.Points[axis] = arguments[axis].Integer;
                    }
                    break;
                case var _ when SupportsIntentAction(id):
                    ExecuteIntentAction(id, arguments);
                    break;
                case var _ when SupportsTimingAction(id):
                    ExecuteTimingAction(id, arguments);
                    break;
                case var _ when SupportsAppearanceAction(id):
                    ExecuteAppearanceAction(id, arguments);
                    break;
                case var _ when SupportsEncounterAction(id):
                    ExecuteEncounterAction(id, arguments);
                    break;
                case var _ when SupportsCharacterAction(id):
                    ExecuteCharacterAction(id, arguments);
                    break;
                case var _ when SupportsSocialAction(id):
                    ExecuteSocialAction(id, arguments);
                    break;
                case var _ when SupportsProgressAction(id):
                    ExecuteProgressAction((ProgressAction)id, arguments);
                    break;
                case var _ when SupportsRosterAction(id):
                    runtime.ExecuteRosterAction((RosterAction)id, arguments);
                    break;
                case var _ when SupportsWorldAction(id):
                    runtime.ExecuteWorldAction((WorldAction)id, arguments, triggerEvent.Id);
                    break;
                default:
                    throw new InvalidDataException($"AA2U action {id} was not bound.");
            }
        }

        internal AauValue Expression(AauValueType type, int id, AauValue[] arguments)
        {
            if (AauPrimitiveOperations.Supports(type, id))
                return AauPrimitiveOperations.Evaluate(type, id, arguments);
            if (SupportsAppearanceExpression(type, id))
                return EvaluateAppearanceExpression(type, id, arguments);
            if (SupportsIntentExpression(type, id))
                return EvaluateIntentExpression(type, id, arguments);
            if (SupportsTimingExpression(type, id))
                return EvaluateTimingExpression(type, id, arguments);
            if (SupportsEncounterExpression(type, id))
                return EvaluateEncounterExpression(type, id, arguments);
            if (SupportsCharacterExpression(type, id))
                return EvaluateCharacterExpression(type, id, arguments);
            if (SupportsSocialExpression(type, id))
                return EvaluateSocialExpression(type, id, arguments);
            if (SupportsProgressExpression(type, id))
                return new(ReadProgressExpression((ProgressInteger)id, arguments[0].Integer));
            if (SupportsWorldExpression(type, id))
                return ReadWorldExpression(type, id, arguments);
            if (IsLuaExpression(type, id))
                return CallLua(type, arguments[0].String);

            return type switch
            {
                AauValueType.Integer => Integer((IntegerExpression)id, arguments),
                AauValueType.Boolean => Boolean((BooleanExpression)id, arguments),
                AauValueType.Float => Float((FloatExpression)id, arguments),
                AauValueType.String => String((StringExpression)id, arguments),
                AauValueType.Invalid => default,
                _ => throw new InvalidDataException($"AA2U expression type {type} was not bound.")
            };
        }

        private AauValue Integer(IntegerExpression id, AauValue[] arguments)
        {
            return id switch
            {
                IntegerExpression.Random => new(RandomInteger(arguments[0].Integer, arguments[1].Integer)),
                IntegerExpression.TriggeringCard => new(triggerEvent.Id is AauEventId.KeyPressed or AauEventId.EncounterPositionChanged or AauEventId.EncounterEnded
                    ? runtime.PlayerSeat() : triggerEvent.Seat),
                IntegerExpression.KeyPressed => new(triggerEvent.VirtualKey ?? -1),
                IntegerExpression.OwningCard => new(card.Seat),
                IntegerExpression.Player => new(runtime.PlayerSeat()),
                IntegerExpression.Event => new((int)triggerEvent.Id),
                IntegerExpression.OriginalPlayerResponse => new(OriginalPlayerResponse()),
                IntegerExpression.EffectivePlayerResponse => new(triggerEvent.Id == AauEventId.PlayerAfterResponse && triggerEvent.PlayerReply is { } afterPlayerReply
                    ? AauPlayerReply.ReportedChoice(afterPlayerReply.Effective) : 0),
                IntegerExpression.PlayerConversationAction => new(triggerEvent.PlayerConversation?.Action ?? 0),
                IntegerExpression.PlayerConversationActor => new(ConversationActor(arguments[0].Integer)),
                IntegerExpression.PlayerTalkAbout => new(triggerEvent.PlayerConversation?.Subject ?? MissingSeat),
                IntegerExpression.PlayerTarget => new(runtime.PlayerTarget(triggerEvent.PlayerConversation?.Actor ?? MissingSeat)),
                IntegerExpression.PlayerAnswerAction => new(triggerEvent.PlayerConversation is null ? 0 : MissingAction),
                IntegerExpression.PlayerCurrentlyAnswering => new(0),
                IntegerExpression.PlayerConversationPhase => new((int?)PlayerConversationUpdate?.Phase ?? 0),
                IntegerExpression.PlayerConversationNpcResponse => new(PlayerConversationUpdate?.NpcResponse ?? 0),
                IntegerExpression.PlayerConversationLine => new(PlayerConversationUpdate?.Line ?? 0),
                IntegerExpression.ResponseTarget => new(triggerEvent.Reply?.Initiator ?? MissingSeat),
                IntegerExpression.Conversation => new(triggerEvent.Reply?.Action ?? MissingAction),
                >= IntegerExpression.LovePoints and <= IntegerExpression.HatePoints =>
                    new(runtime.RelationshipPoints(arguments[0].Integer, arguments[1].Integer, (AauRelationshipAxis)(id - IntegerExpression.LovePoints))),
                IntegerExpression.CardStorage => ReadCard(arguments),
                IntegerExpression.Virtue => new(runtime.CardActor(arguments[0].Integer)?.Virtue ?? MissingCardAttribute),
                IntegerExpression.Sociability => new(runtime.CardActor(arguments[0].Integer)?.Sociability ?? MissingCardAttribute),
                IntegerExpression.Gender => new(runtime.CardActor(arguments[0].Integer)?.Gender ?? MissingCardAttribute),
                IntegerExpression.IntelligenceValue => new(runtime.CardActor(arguments[0].Integer)?.AbilityValues[(int)Ability.Intelligence] ?? MissingCardAttribute),
                IntegerExpression.IntelligenceRank => new(runtime.CardActor(arguments[0].Integer)?.Grades[(int)Ability.Intelligence] ?? MissingCardAttribute),
                IntegerExpression.StrengthValue => new(runtime.CardActor(arguments[0].Integer)?.AbilityValues[(int)Ability.Strength] ?? MissingCardAttribute),
                IntegerExpression.StrengthRank => new(runtime.CardActor(arguments[0].Integer)?.Grades[(int)Ability.Strength] ?? MissingCardAttribute),
                IntegerExpression.OriginalChance => new(BeforeReply?.OriginalChance ?? 0),
                IntegerExpression.NormalChance => new(BeforeReply?.Chance ?? 0),
                IntegerExpression.NormalResponse => new(BeforeReply?.Response ?? (int)CampusResponse.Refused),
                IntegerExpression.EffectiveChance => new(AfterReply?.EffectiveChance ?? 0),
                IntegerExpression.StrongResponse => new(AfterReply?.StrongResponse ?? AauNpcResponse.Unset),
                IntegerExpression.AbsoluteResponse => new(AfterReply?.AbsoluteResponse ?? AauNpcResponse.Unset),
                >= IntegerExpression.ChangedLovePoints and <= IntegerExpression.ChangedHatePoints =>
                    new(triggerEvent.Relationship?.Points[id - IntegerExpression.ChangedLovePoints] ?? 0),
                IntegerExpression.RelationshipChangeTarget => new(triggerEvent.Relationship?.TargetSeat ?? 0),
                IntegerExpression.ClassStorage => runtime.Storage.ReadClass(arguments[0].String, arguments[1]),
                _ => throw new InvalidDataException($"AA2U integer expression {(int)id} was not bound.")
            };
        }

        private int ConversationActor(int index)
        {
            return triggerEvent.Id switch
            {
                AauEventId.EncounterPositionChanged => runtime._encounterActorSlots?.SeatAt(index) ?? MissingSeat,
                AauEventId.HighDetailDespawning => runtime._encounterActorSlots?.SeatAt(index)
                    ?? PlayerConversationActor(runtime._playerConversationState),
                AauEventId.PlayerResponse or AauEventId.PlayerAfterResponse or AauEventId.PlayerConversationState or AauEventId.PlayerConversationLine
                    => PlayerConversationActor(triggerEvent.PlayerConversation),
                _ => MissingSeat
            };

            int PlayerConversationActor(AauPlayerConversation? conversation)
            {
                return index switch
                {
                    0 => conversation?.Actor ?? MissingSeat,
                    1 => conversation?.OtherActor ?? MissingSeat,
                    _ => MissingSeat
                };
            }
        }

        private int OriginalPlayerResponse()
        {
            if (BeforePlayerReply is { } playerReply)
                return (int)playerReply.Original;
            if (PlayerConversationUpdate is { } conversation)
                return AauPlayerReply.ReportedChoice(conversation.PlayerChoice);

            return 0;
        }

        private AauValue Boolean(BooleanExpression id, AauValue[] arguments)
        {
            return id switch
            {
                BooleanExpression.OriginalResponseSucceeded => new(BeforeReply?.OriginalResponse == (int)CampusResponse.Accepted),
                BooleanExpression.NormalResponseSucceeded => new(triggerEvent.Reply?.Response == (int)CampusResponse.Accepted),
                BooleanExpression.EffectiveResponseSucceeded => new(AfterReply?.EffectiveResponse == (int)CampusResponse.Accepted),
                BooleanExpression.SeatFilled => new(runtime._cards.ContainsKey(arguments[0].Integer)),
                BooleanExpression.Trait => new(runtime.CardActor(arguments[0].Integer)?.HasTrait(arguments[1].Integer) == true),
                BooleanExpression.IsLover => new(runtime._cards.ContainsKey(arguments[1].Integer) && runtime.CardActor(arguments[0].Integer)?.HasLover(arguments[1].Integer) == true),
                BooleanExpression.HasLovers => new(runtime.CardActor(arguments[0].Integer) is { } actor && runtime._cards.Keys.Any(actor.HasLover)),
                BooleanExpression.CardStorage => ReadCard(arguments),
                BooleanExpression.RollFloat => new(!(arguments[0].Float <= 0) && RandomFloat(0, 1) <= arguments[0].Float),
                BooleanExpression.RollInteger => new(arguments[0].Integer > 0 && RandomInteger(1, RollPercentOutcomes) <= arguments[0].Integer),
                BooleanExpression.ClassStorage => runtime.Storage.ReadClass(arguments[0].String, arguments[1]),
                _ => throw new InvalidDataException($"AA2U boolean expression {(int)id} was not bound.")
            };
        }

        private AauValue Float(FloatExpression id, AauValue[] arguments)
        {
            return id switch
            {
                FloatExpression.Random => new(RandomFloat(arguments[0].Float, arguments[1].Float)),
                FloatExpression.CardStorage => ReadCard(arguments),
                FloatExpression.ClassStorage => runtime.Storage.ReadClass(arguments[0].String, arguments[1]),
                _ => throw new InvalidDataException($"AA2U float expression {(int)id} was not bound.")
            };
        }

        private AauValue String(StringExpression id, AauValue[] arguments)
        {
            return id switch
            {
                StringExpression.CardStorage => ReadCard(arguments),
                StringExpression.ClassStorage => runtime.Storage.ReadClass(arguments[0].String, arguments[1]),
                _ => throw new InvalidDataException($"AA2U string expression {(int)id} was not bound.")
            };
        }

        private AauValue ReadCard(AauValue[] arguments)
        {
            return runtime._cards.TryGetValue(arguments[0].Integer, out var target)
                ? runtime.Storage.ReadCard(target.StorageKey, arguments[1].String, arguments[2])
                : arguments[2];
        }

        private void RemoveAtom(HostAction action, AauValue[] arguments)
        {
            if (!runtime._cards.TryGetValue(arguments[0].Integer, out var target))
                return;

            string key = arguments[1].String;
            var type = action switch
            {
                HostAction.RemoveCardInteger => AauValueType.Integer,
                HostAction.RemoveCardFloat => AauValueType.Float,
                HostAction.RemoveCardString => AauValueType.String,
                HostAction.RemoveCardBoolean => AauValueType.Boolean,
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
            if (target.Atoms.TryGetValue(key, out var atom) && atom.Type == type)
            {
                target.Atoms.Remove(key);
                target.AtomsChanged = true;
            }
        }

        private int RandomInteger(int minimum, int maximum)
        {
            return unchecked(minimum + triggerEvent.Draw() % (maximum - minimum + 1));
        }

        private float RandomFloat(float minimum, float maximum)
        {
            return minimum + triggerEvent.Draw() / (NativeRandomMaximum / (maximum - minimum));
        }

        private static int ResponseSuccess(AauValue argument)
        {
            return argument.Boolean ? (int)CampusResponse.Accepted : (int)CampusResponse.Refused;
        }
    }
}
