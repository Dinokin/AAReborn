using AAReborn.Gameplay.Class;
using System.Text;
using Godot;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed record AauNpcIntent(int Action, int? TargetSeat = null, int? AboutSeat = null, int? Room = null);

internal sealed class AauNpcIntentChanges
{
    internal bool Cancelled
    {
        get; set;
    }
    internal int? Destination
    {
        get; set;
    }
    internal int? TopicRoom
    {
        get; set;
    }
}

internal sealed partial record AauTriggerEvent
{
    internal AauNpcIntent? Intent
    {
        get; init;
    }
    internal AauNpcIntentChanges? IntentChanges
    {
        get; init;
    }
}

internal sealed partial class AauModuleRuntime
{
    private enum IntentAction
    {
        MoveToRoom = 20,
        Solo = 21,
        Talk = 22,
        TalkAbout = 23,
        SetNpcStatus = 60,
        WriteLog = 63,
        SetActorLock = 77,
        SetIdleActivity = 78,
        CancelNpcAction = 88,
        SetTopicRoom = 101,
        SetDestination = 103,
        SetFightingStance = 104
    }

    private enum IntentIntegerExpression
    {
        RoomTarget = 13,
        Action = 14,
        TalkTarget = 15,
        TalkAbout = 16,
        Status = 68,
        ActorLock = 93,
        IdleActivity = 94,
        Target = 103,
        CurrentConversation = 104,
        TopicRoom = 115,
        FightingStance = 116,
        LocationTarget = 133
    }

    private enum IntentBooleanExpression
    {
        Interruption = 26,
        Group = 27,
        Force = 28,
        Encounter = 29,
        NoPrompt = 30,
        GameOver = 31,
        NoTarget = 32,
        Skip = 47
    }

    private enum IntentStringExpression
    {
        FullName = 20
    }

    private sealed record QueuedNpcIntent(AauNpcIntent Intent, CardState? Target, CardState? About);

    private sealed partial class CardState
    {
        internal QueuedNpcIntent? QueuedIntent
        {
            get; set;
        }
        internal int? NpcDestination
        {
            get; set;
        }
        internal int? NpcTopic
        {
            get; set;
        }
        internal int? NpcStatus
        {
            get; set;
        }
        internal byte NpcLock
        {
            get; set;
        }
        internal int? NpcIdleActivity
        {
            get; set;
        }
    }

    private CampusAutonomy? NpcActivity => social?.AiActivitySource?.Target as CampusAutonomy;

    internal int NpcDestination(int seat)
    {
        return _cards.TryGetValue(seat, out var card) ? card.NpcDestination ?? NpcActivity?.ModuleDestination(seat) ?? UnplacedRoom : UnplacedRoom;
    }

    internal int? NpcTopicRoom(int seat)
    {
        return _cards.GetValueOrDefault(seat)?.NpcTopic;
    }

    internal int? NpcStatusOverride(int seat)
    {
        return _cards.GetValueOrDefault(seat)?.NpcStatus;
    }

    internal bool IsNpcInteractionLocked(int seat)
    {
        return _cards.GetValueOrDefault(seat)?.NpcLock == 1;
    }

    internal void BeginNpcContact(int seat)
    {
        if (!_cards.TryGetValue(seat, out var card))
            return;

        if (card.NpcLock == 1)
            card.NpcLock = 0;
        card.NpcIdleActivity = null;
    }

    internal void EndNpcActivity(int seat, int room)
    {
        if (_cards.TryGetValue(seat, out var card))
        {
            card.NpcStatus = null;
            card.NpcIdleActivity = null;
            card.NpcLock = 0;
            card.NpcDestination = room;
        }
    }

    internal void BeginNpcActivity(int seat, int? destination)
    {
        if (_cards.TryGetValue(seat, out var card))
        {
            if (destination.HasValue)
                card.NpcDestination = destination;
            card.NpcIdleActivity = null;
        }
    }

    internal int? QueuedNpcIntentTarget(int seat)
    {
        if (_cards.GetValueOrDefault(seat)?.QueuedIntent is not { } pending || !QueuedIntentTargetsMatch(pending))
            return null;

        return pending.Intent.TargetSeat;
    }

    internal AauNpcIntent? TakeQueuedNpcIntent(int seat)
    {
        if (!_cards.TryGetValue(seat, out var card) || card.QueuedIntent is not { } pending)
            return null;

        card.QueuedIntent = null;

        return QueuedIntentTargetsMatch(pending) ? pending.Intent : null;
    }

    private bool QueuedIntentTargetsMatch(QueuedNpcIntent pending)
    {
        return (pending.Intent.TargetSeat is not { } target || ReferenceEquals(_cards.GetValueOrDefault(target), pending.Target)) &&
            (pending.Intent.AboutSeat is not { } about || ReferenceEquals(_cards.GetValueOrDefault(about), pending.About));
    }

    private void QueueNpcIntent(int seat, AauNpcIntent intent)
    {
        if (!_cards.TryGetValue(seat, out var card))
            return;

        var target = intent.TargetSeat is { } targetSeat ? _cards.GetValueOrDefault(targetSeat) : null;
        var about = intent.AboutSeat is { } aboutSeat ? _cards.GetValueOrDefault(aboutSeat) : null;
        // DEVIATION: original talk-about checks the acting card again after finding its target and subject; now both must be live. Reason: a vacant seat cannot provide a native activity target.
        if (intent.TargetSeat.HasValue && target is null || intent.AboutSeat.HasValue && about is null)
            return;

        card.QueuedIntent = intent.Room.HasValue || intent.Action != (int)CampusAction.None ? new(intent, target, about) : null;
    }

    private static bool SupportsIntentAction(int id)
    {
        return (IntentAction)id is IntentAction.MoveToRoom or IntentAction.Solo or IntentAction.Talk or IntentAction.TalkAbout or IntentAction.WriteLog
            or IntentAction.CancelNpcAction or IntentAction.SetTopicRoom or IntentAction.SetDestination or IntentAction.SetNpcStatus
            or IntentAction.SetActorLock or IntentAction.SetIdleActivity or IntentAction.SetFightingStance;
    }

    private static bool SupportsIntentExpression(AauValueType type, int id)
    {
        return type switch
        {
            AauValueType.Integer => (IntentIntegerExpression)id is IntentIntegerExpression.RoomTarget or IntentIntegerExpression.Action or IntentIntegerExpression.TalkTarget
                or IntentIntegerExpression.TalkAbout or IntentIntegerExpression.Status or IntentIntegerExpression.Target or IntentIntegerExpression.LocationTarget
                or IntentIntegerExpression.CurrentConversation or IntentIntegerExpression.TopicRoom or IntentIntegerExpression.ActorLock
                or IntentIntegerExpression.IdleActivity or IntentIntegerExpression.FightingStance,
            AauValueType.Boolean => (IntentBooleanExpression)id is >= IntentBooleanExpression.Interruption and <= IntentBooleanExpression.NoTarget or IntentBooleanExpression.Skip,
            AauValueType.String => (IntentStringExpression)id == IntentStringExpression.FullName,
            AauValueType.Invalid or AauValueType.Float => false,
            _ => false
        };
    }

    private sealed partial class AauInvocation
    {
        private static readonly Encoding NativeLogEncoding = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
        private const int MissingIntentValue = 0;

        internal void ExecuteIntentAction(int id, AauValue[] arguments)
        {
            switch ((IntentAction)id)
            {
                case IntentAction.MoveToRoom:
                    if (arguments[1].Integer >= 0)
                        runtime.QueueNpcIntent(arguments[0].Integer, new((int)CampusAction.None, Room: arguments[1].Integer));
                    break;
                case IntentAction.Solo:
                    runtime.QueueNpcIntent(arguments[0].Integer, new(arguments[1].Integer));
                    break;
                case IntentAction.Talk:
                    runtime.QueueNpcIntent(arguments[0].Integer, new(arguments[1].Integer, arguments[2].Integer));
                    break;
                case IntentAction.TalkAbout:
                    runtime.QueueNpcIntent(arguments[0].Integer, new(arguments[1].Integer, arguments[2].Integer, arguments[3].Integer));
                    break;
                case IntentAction.WriteLog:
                    WriteIntentLog(arguments[0].String);
                    break;
                case IntentAction.CancelNpcAction:
                    CancelNpcAction(arguments[0].Integer);
                    break;
                case IntentAction.SetTopicRoom:
                    SetNpcRoom(arguments[0].Integer, arguments[1].Integer, topic: true);
                    break;
                case IntentAction.SetDestination:
                    SetNpcRoom(arguments[0].Integer, arguments[1].Integer, topic: false);
                    break;
                case IntentAction.SetNpcStatus:
                    SetNpcStatus(arguments[0].Integer, arguments[1].Integer);
                    break;
                case IntentAction.SetActorLock:
                    if (runtime._cards.TryGetValue(arguments[0].Integer, out var lockedActor))
                        lockedActor.NpcLock = unchecked((byte)arguments[1].Integer);
                    break;
                case IntentAction.SetIdleActivity:
                    if (runtime._cards.TryGetValue(arguments[0].Integer, out var idleActor))
                        idleActor.NpcIdleActivity = arguments[1].Integer;
                    break;
                case IntentAction.SetFightingStance:
                    if (runtime.CardActor(arguments[0].Integer) is { } fighter)
                        CampusConflictRules.SetFightStyle(fighter, arguments[1].Integer);
                    break;
                default:
                    throw new InvalidDataException($"AA2U intent action {id} was not bound.");
            }
        }

        internal AauValue EvaluateIntentExpression(AauValueType type, int id, AauValue[] arguments)
        {
            return type switch
            {
                AauValueType.Integer => new(IntentInteger((IntentIntegerExpression)id, arguments)),
                AauValueType.Boolean => new(CheckAction((IntentBooleanExpression)id, (CampusAction)arguments[0].Integer)),
                AauValueType.String when (IntentStringExpression)id == IntentStringExpression.FullName => new(FullName(arguments[0].Integer)),
                _ => throw new InvalidDataException($"AA2U intent expression {type}/{id} was not bound.")
            };
        }

        private void CancelNpcAction(int seat)
        {
            if (!runtime._cards.TryGetValue(seat, out var target))
                return;

            if (triggerEvent.IntentChanges is { } changes)
            {
                changes.Cancelled = true;

                return;
            }

            target.QueuedIntent = null;
            target.NpcStatus = (int)CampusAiState.Idle;
            runtime.NpcActivity?.CancelModuleNpcAction(seat);
        }

        private void SetNpcStatus(int seat, int status)
        {
            const int nativeStatusCount = 9;
            if (!runtime._cards.TryGetValue(seat, out var target))
                return;

            target.NpcStatus = status % nativeStatusCount;
            if (target.NpcStatus == (int)CampusAiState.Idle)
                runtime.NpcActivity?.CancelModuleNpcAction(seat);
        }

        private void SetNpcRoom(int seat, int room, bool topic)
        {
            if (!runtime._cards.TryGetValue(seat, out var target))
                return;

            if (topic)
            {
                target.NpcTopic = room;
                if (seat == triggerEvent.Seat && triggerEvent.IntentChanges is { } pendingTopic)
                    pendingTopic.TopicRoom = room;
                else
                    runtime.NpcActivity?.ChangeModuleTopicRoom(seat, room);
            }
            else
            {
                target.NpcDestination = room;
                if (seat == triggerEvent.Seat && triggerEvent.IntentChanges is { } pendingDestination)
                    pendingDestination.Destination = room;
                else
                    runtime.NpcActivity?.ChangeModuleDestination(seat, room);
            }
        }

        private int IntentInteger(IntentIntegerExpression expression, AauValue[] arguments)
        {
            var intent = triggerEvent.Intent;
            return expression switch
            {
                IntentIntegerExpression.RoomTarget when triggerEvent.Id == AauEventId.NpcMovesToRoom => intent?.Room ?? MissingSeat,
                IntentIntegerExpression.RoomTarget when triggerEvent.Id == AauEventId.NpcSoloIntent => triggerEvent.IntentChanges?.Cancelled == true ? MissingSeat : intent?.Room ?? MissingSeat,
                IntentIntegerExpression.RoomTarget when triggerEvent.Id is AauEventId.NpcTalkIntent or AauEventId.NpcTalkAboutIntent =>
                    triggerEvent.IntentChanges?.Destination ?? intent?.Room ?? MissingSeat,
                IntentIntegerExpression.RoomTarget when triggerEvent.Id is AauEventId.NpcResponse or AauEventId.NpcAfterResponse => runtime.NpcDestination(triggerEvent.Seat),
                IntentIntegerExpression.RoomTarget when triggerEvent.Id is AauEventId.PlayerResponse or AauEventId.PlayerAfterResponse => runtime.PlayerDestination(),
                IntentIntegerExpression.Action when PlayerConversationUpdate is { } playerConversation => playerConversation.Action,
                IntentIntegerExpression.Action when triggerEvent.Id is AauEventId.NpcSoloIntent or AauEventId.NpcTalkIntent or AauEventId.NpcTalkAboutIntent or AauEventId.ConversationEnded => intent?.Action ?? MissingIntentValue,
                IntentIntegerExpression.TalkTarget when triggerEvent.Id is AauEventId.NpcTalkIntent or AauEventId.NpcTalkAboutIntent or AauEventId.ConversationEnded => intent?.TargetSeat ?? MissingIntentValue,
                IntentIntegerExpression.TalkAbout when triggerEvent.Id == AauEventId.NpcTalkAboutIntent => intent?.AboutSeat ?? MissingIntentValue,
                IntentIntegerExpression.Status => NpcStatus(arguments[0].Integer),
                IntentIntegerExpression.ActorLock => runtime._cards.TryGetValue(arguments[0].Integer, out var lockedActor) ? lockedActor.NpcLock : MissingSeat,
                IntentIntegerExpression.IdleActivity => (uint)arguments[0].Integer >= ClassData.SeatCount ? MissingSeat
                    : runtime._cards.TryGetValue(arguments[0].Integer, out var idleActor) ? idleActor.NpcIdleActivity ?? MissingSeat : 0,
                IntentIntegerExpression.Target => NpcTarget(arguments[0].Integer),
                IntentIntegerExpression.CurrentConversation => NpcCurrentConversation(arguments[0].Integer),
                IntentIntegerExpression.TopicRoom => runtime.NpcTopicRoom(arguments[0].Integer) ?? runtime.NpcActivity?.ModuleTopicRoom(arguments[0].Integer) ?? MissingSeat,
                IntentIntegerExpression.FightingStance => runtime.CardActor(arguments[0].Integer) is { } fighter ? CampusConflictRules.NativeFightStyle(fighter) : MissingSeat,
                IntentIntegerExpression.LocationTarget when runtime._cards.ContainsKey(arguments[0].Integer) => runtime.NpcActivity?.ModuleLocationTarget(arguments[0].Integer) ?? MissingSeat,
                IntentIntegerExpression.LocationTarget => MissingSeat,
                IntentIntegerExpression.RoomTarget or IntentIntegerExpression.Action or IntentIntegerExpression.TalkTarget or IntentIntegerExpression.TalkAbout => MissingIntentValue,
                _ => throw new ArgumentOutOfRangeException(nameof(expression))
            };
        }

        private int NpcStatus(int seat)
        {
            return runtime._cards.TryGetValue(seat, out var target) ? target.NpcStatus ?? runtime.NpcActivity?.ModuleNpcStatus(seat) ?? (int)CampusAiState.Idle : MissingSeat;
        }

        private int NpcTarget(int seat)
        {
            if (!runtime._cards.ContainsKey(seat))
                return MissingSeat;

            int? target = triggerEvent.Expulsion?.Attack?.ActivityFor(seat) is { } attackActivity
                ? attackActivity.ControllerTargetSeat
                : (seat == triggerEvent.Seat ? triggerEvent.Expulsion?.Target : null) ?? runtime.NpcActivity?.ModuleNpcTarget(seat);

            return target is { } targetSeat && runtime._cards.ContainsKey(targetSeat) ? targetSeat : MissingSeat;
        }

        private int NpcCurrentConversation(int seat)
        {
            if (!runtime._cards.ContainsKey(seat))
                return MissingAction;

            return triggerEvent.Expulsion?.Attack?.ActivityFor(seat)?.ActionId
                ?? (seat == triggerEvent.Seat ? triggerEvent.Expulsion?.Action : null)
                ?? runtime.NpcActivity?.ReadAiActivity(seat).ActionId
                ?? MissingAction;
        }

        private static bool CheckAction(IntentBooleanExpression expression, CampusAction action)
        {
            return expression switch
            {
                IntentBooleanExpression.Interruption => action is CampusAction.ContestConversation or CampusAction.ConversationIntervention or CampusAction.FightIntervention
                    or CampusAction.ContestEncounter or CampusAction.EncounterObserved or CampusAction.EndInterruptedConversation or CampusAction.EndInterruptedEncounter,
                IntentBooleanExpression.Group => action is >= CampusAction.GroupStudyTogether and <= CampusAction.GatherAround and not CampusAction.GroupHaveFun or CampusAction.GroupEncounter,
                IntentBooleanExpression.Force => action is >= CampusAction.Insult and <= CampusAction.ForceEncounter or CampusAction.PublicSlap,
                IntentBooleanExpression.Encounter => action is CampusAction.SpecialDoorEncounter or CampusAction.ForceEncounter or CampusAction.GroupEncounter
                    or CampusAction.InviteToEncounter or CampusAction.UnpromptedEncounter or CampusAction.SkipClassWithEncounter or CampusAction.SkipClassSurpriseEncounter
                    or CampusAction.StudyAtHomeWithEncounter or CampusAction.LewdReward,
                IntentBooleanExpression.NoPrompt => action is CampusAction.NeverMind or >= CampusAction.TogetherForever and <= CampusAction.ReportConfession
                    or CampusAction.ReportSeeingSex or CampusAction.ReactToLoversQuarrel or CampusAction.UnpromptedEncounter,
                IntentBooleanExpression.GameOver => action is CampusAction.TogetherForever or CampusAction.Murder or CampusAction.RevealPregnancy,
                IntentBooleanExpression.NoTarget => action is CampusAction.ChangeClothes or >= CampusAction.TrainIntelligence and <= CampusAction.TrainClubAbility,
                IntentBooleanExpression.Skip => action is >= CampusAction.SkipClass and <= CampusAction.SkipClassSurpriseEncounter or >= CampusAction.GoHome and <= CampusAction.GoToKaraoke,
                _ => throw new ArgumentOutOfRangeException(nameof(expression))
            };
        }

        private string FullName(int seat)
        {
            if (!runtime._cards.TryGetValue(seat, out var namedCard))
                return "";

            return AauClassStorage.Widen(namedCard.StorageKey[(namedCard.StorageKey.IndexOf(' ') + 1)..]);
        }

        private static void WriteIntentLog(string message)
        {
            string narrowed = AauClassStorage.Narrow(message);
            int terminator = narrowed.IndexOf('\0');
            if (terminator >= 0)
                narrowed = narrowed[..terminator];

            // DEVIATION: original writes narrow bytes to its INFO log; now decodes them for Godot's log. Reason: Godot expects Unicode messages.
            GD.Print(NativeLogEncoding.GetString(Encoding.Latin1.GetBytes(narrowed)));
        }
    }
}
