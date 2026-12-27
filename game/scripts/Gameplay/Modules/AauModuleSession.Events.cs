using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Modules.Triggers;

namespace AAReborn.Gameplay.Modules;

internal enum AauEventId
{
    ClothesChanged = 1,
    CardInitialized = 2,
    CardDestroyed = 3,
    HighDetailInitializing = 4,
    HighDetailLoaded = 5,
    CardAdded = 6,
    PeriodEnded = 7,
    NpcResponse = 8,
    NpcWalkToRoom = 9,
    NpcSoloIntent = 10,
    NpcTalkIntent = 11,
    NpcTalkAboutIntent = 12,
    PlayerConversationState = 13,
    PlayerResponse = 14,
    PlayerConversationLine = 15,
    RoomChanged = 16,
    KeyPressed = 17,
    EncounterPositionChanged = 18,
    PlayerAfterResponse = 19,
    NpcAfterResponse = 20,
    HighDetailDespawning = 21,
    EncounterEnded = 22,
    EncounterStarted = 23,
    CardExpelled = 24,
    ConversationEnded = 25,
    RelationshipChanging = 26,
    DelayedExecution = 27
}

internal abstract record AauEventContext;
internal sealed record AauTriggerEvent(AauEventId Id, int Seat, AauEventContext? Context = null, Func<int>? Draw = null);

internal sealed partial class AauModuleSession
{
    private const int MaximumNestedEvents = 64;
    private readonly Dictionary<AauEventId, Subscription[]> _dispatchSnapshots = [];
    private readonly Dictionary<AauEventId, List<Subscription>> _subscriptions = [];
    private int _dispatchDepth;
    private AauExecutionBudget? _eventBudget;
    private bool _limitAttributed;

    internal bool HasListeners(AauEventId eventId) => _subscriptions.TryGetValue(eventId, out List<Subscription>? subscriptions) && subscriptions.Count != 0;

    private void Register(int seat, ModuleMember member, Attachment attachment, AauBoundTrigger trigger)
    {
        var subscription = new Subscription(seat, member, attachment, trigger);

        foreach (AauEventBinding binding in trigger.Trigger.Events)
        {
            var eventId = (AauEventId)binding.Id;

            if (!_subscriptions.TryGetValue(eventId, out List<Subscription>? listeners))
                _subscriptions.Add(eventId, listeners = []);

            listeners.Add(subscription);
            _dispatchSnapshots.Remove(eventId);
        }
    }

    private void Unregister(Predicate<Subscription> belongsToMember)
    {
        foreach ((AauEventId eventId, List<Subscription> listeners) in _subscriptions)
        {
            if (listeners.RemoveAll(belongsToMember) != 0)
                _dispatchSnapshots.Remove(eventId);
        }
    }

    internal void Dispatch(AauTriggerEvent signal)
    {
        if (IsClosed || !_subscriptions.TryGetValue(signal.Id, out List<Subscription>? subscribers) || subscribers.Count == 0)
            return;

        if (_dispatchDepth >= MaximumNestedEvents)
            throw new AauExecutionLimitException();

        bool topLevel = _eventBudget is null;
        AauExecutionBudget budget = _eventBudget ??= new AauExecutionBudget();
        _dispatchDepth++;

        try
        {
            if (!_dispatchSnapshots.TryGetValue(signal.Id, out Subscription[]? snapshot))
                _dispatchSnapshots.Add(signal.Id, snapshot = subscribers.ToArray());

            foreach (Subscription subscription in snapshot)
            {
                if (IsClosed || subscription.Attachment.Faulted || _members.GetValueOrDefault(subscription.Seat) != subscription.Member)
                    continue;

                try
                {
                    var invocation = new Invocation(this, subscription.Seat, subscription.Member.CharacterId, signal);
                    AauTriggerInterpreter.Execute(subscription.Trigger, new AauInvocation(budget, invocation.Apply, invocation.Evaluate));
                }
                catch (AauExecutionLimitException)
                {
                    if (!_limitAttributed)
                    {
                        subscription.Attachment.Faulted = true;
                        _limitAttributed = true;
                    }

                    throw;
                }
            }
        }
        catch (AauExecutionLimitException) when (topLevel)
        {
        }
        finally
        {
            _dispatchDepth--;

            if (topLevel)
            {
                _eventBudget = null;
                _limitAttributed = false;
                CloseScriptedEncounter();
            }
        }
    }

    private sealed record Subscription(int Seat, ModuleMember Member, Attachment Attachment, AauBoundTrigger Trigger);
}