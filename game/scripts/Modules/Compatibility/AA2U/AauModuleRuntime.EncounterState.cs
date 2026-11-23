using AAReborn.Content.Original;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial class AauModuleRuntime
{
    private const int CompatibilityModulus = 1000;

    private enum EncounterStateAction
    {
        SetExperience = 52,
        SetAnalExperience = 53,
        SetCompatibility = 59,
        SetVaginalFinishes = 64,
        SetAnalFinishes = 65,
        SetOralFinishes = 66,
        SetWeightedFinishes = 67,
        SetClimaxes = 68,
        SetSharedClimaxes = 69,
        SetProtectionUses = 70,
        SetVaginalContacts = 71,
        SetAnalContacts = 72,
        SetPairEncounters = 73,
        SetRiskyFinishes = 74,
        SetFirstExperienceAttempt = 82,
        SetPreference = 98,
        SetFirstPartner = 124,
        SetFirstAnalPartner = 125,
        SetLatestPartner = 126,
        SetCycleRisk = 144
    }

    private enum EncounterStateInteger
    {
        CycleRisk = 50,
        Compatibility = 67,
        VaginalFinishes = 71,
        AnalFinishes = 72,
        OralFinishes = 73,
        TotalVaginalFinishes = 74,
        TotalAnalFinishes = 75,
        TotalOralFinishes = 76,
        WeightedFinishes = 77,
        TotalWeightedFinishes = 78,
        Climaxes = 79,
        TotalClimaxes = 80,
        SharedClimaxesAlias = 81,
        TotalSharedClimaxesAlias = 82,
        ProtectionUses = 83,
        TotalProtectionUses = 84,
        VaginalContacts = 85,
        TotalVaginalContacts = 86,
        AnalContacts = 87,
        TotalAnalContacts = 88,
        PairEncounters = 89,
        TotalPairEncounters = 90,
        RiskyFinishes = 91,
        TotalRiskyFinishes = 92,
        FirstExperienceAttempt = 95
    }

    private enum EncounterStateBoolean
    {
        Experience = 35,
        AnalExperience = 36,
        Preference = 45
    }

    private enum EncounterStateString
    {
        LatestPartner = 14,
        FirstPartner = 15,
        FirstAnalPartner = 16
    }

    private enum EncounterPartner
    {
        First,
        FirstAnal,
        Latest
    }

    private readonly record struct EncounterCounterQuery(EncounterCounterKind Kind, bool Total = false);

    private static EncounterCounterQuery? CounterQuery(EncounterStateInteger expression)
    {
        return expression switch
        {
            EncounterStateInteger.VaginalFinishes => new(EncounterCounterKind.InternalFinishes),
            EncounterStateInteger.AnalFinishes => new(EncounterCounterKind.AnalFinishes),
            EncounterStateInteger.OralFinishes => new(EncounterCounterKind.OralFinishes),
            EncounterStateInteger.TotalVaginalFinishes => new(EncounterCounterKind.InternalFinishes, Total: true),
            EncounterStateInteger.TotalAnalFinishes => new(EncounterCounterKind.AnalFinishes, Total: true),
            EncounterStateInteger.TotalOralFinishes => new(EncounterCounterKind.OralFinishes, Total: true),
            EncounterStateInteger.WeightedFinishes => new(EncounterCounterKind.WeightedFinishes),
            EncounterStateInteger.TotalWeightedFinishes => new(EncounterCounterKind.WeightedFinishes, Total: true),
            EncounterStateInteger.Climaxes or EncounterStateInteger.SharedClimaxesAlias => new(EncounterCounterKind.CombinedClimaxes),
            EncounterStateInteger.TotalClimaxes or EncounterStateInteger.TotalSharedClimaxesAlias => new(EncounterCounterKind.CombinedClimaxes, Total: true),
            EncounterStateInteger.ProtectionUses => new(EncounterCounterKind.ProtectionUses),
            EncounterStateInteger.TotalProtectionUses => new(EncounterCounterKind.ProtectionUses, Total: true),
            EncounterStateInteger.VaginalContacts => new(EncounterCounterKind.VaginalContacts),
            EncounterStateInteger.TotalVaginalContacts => new(EncounterCounterKind.VaginalContacts, Total: true),
            EncounterStateInteger.AnalContacts => new(EncounterCounterKind.AnalContacts),
            EncounterStateInteger.TotalAnalContacts => new(EncounterCounterKind.AnalContacts, Total: true),
            EncounterStateInteger.PairEncounters => new(EncounterCounterKind.PairEncounters),
            EncounterStateInteger.TotalPairEncounters => new(EncounterCounterKind.PairEncounters, Total: true),
            EncounterStateInteger.RiskyFinishes => new(EncounterCounterKind.RiskyInternalFinishes),
            EncounterStateInteger.TotalRiskyFinishes => new(EncounterCounterKind.RiskyInternalFinishes, Total: true),
            _ => null
        };
    }

    private static bool SupportsEncounterStateAction(int id)
    {
        return (EncounterStateAction)id is EncounterStateAction.SetExperience or EncounterStateAction.SetAnalExperience or EncounterStateAction.SetCompatibility
            or >= EncounterStateAction.SetVaginalFinishes and <= EncounterStateAction.SetRiskyFinishes or EncounterStateAction.SetFirstExperienceAttempt
            or EncounterStateAction.SetPreference or >= EncounterStateAction.SetFirstPartner and <= EncounterStateAction.SetLatestPartner or EncounterStateAction.SetCycleRisk;
    }

    private static bool SupportsEncounterStateExpression(AauValueType type, int id)
    {
        return type switch
        {
            AauValueType.Integer => (EncounterStateInteger)id is EncounterStateInteger.CycleRisk or EncounterStateInteger.Compatibility
                or EncounterStateInteger.FirstExperienceAttempt || CounterQuery((EncounterStateInteger)id).HasValue,
            AauValueType.Boolean => (EncounterStateBoolean)id is EncounterStateBoolean.Experience or EncounterStateBoolean.AnalExperience or EncounterStateBoolean.Preference,
            AauValueType.String => (EncounterStateString)id is EncounterStateString.LatestPartner or EncounterStateString.FirstPartner or EncounterStateString.FirstAnalPartner,
            _ => false
        };
    }

    private CampusEncounterSession.Participant? EncounterParticipant(int seat)
    {
        if (_encounterSession is not { } encounter)
            return null;
        if (encounter.Initiator.Actor.Seat == seat)
            return encounter.Initiator;

        return encounter.Recipient.Actor.Seat == seat ? encounter.Recipient : null;
    }

    private sealed partial class AauInvocation
    {
        private void ExecuteEncounterStateAction(EncounterStateAction action, AauValue[] arguments)
        {
            if (runtime.CardActor(arguments[0].Integer) is not { } actor)
                return;

            switch (action)
            {
                case EncounterStateAction.SetExperience or EncounterStateAction.SetAnalExperience:
                    SetEncounterExperience(actor, action == EncounterStateAction.SetAnalExperience, arguments[1].Boolean);
                    break;
                case EncounterStateAction.SetCompatibility:
                    // AAUnlimitedDll at 0x101DD955 reads the low byte of the integer seat through Value::bVal.
                    int partner = unchecked((byte)arguments[1].Integer);
                    if (runtime.CardActor(partner) is not null)
                        actor.SetCompatibility(partner, arguments[2].Integer % CompatibilityModulus);
                    break;
                case >= EncounterStateAction.SetVaginalFinishes and <= EncounterStateAction.SetRiskyFinishes:
                    if (runtime.CardActor(arguments[1].Integer) is not null)
                        actor.Status.SetEncounterWord(OriginalEncounterCounterIds.PairOffset(CounterWriteKind(action), arguments[1].Integer), arguments[2].Integer);
                    break;
                case EncounterStateAction.SetFirstExperienceAttempt:
                    if ((uint)arguments[1].Integer < ClassData.SeatCount)
                        actor.Status.SetEncounterWord(OriginalEncounterCounterIds.PairOffset(EncounterCounterKind.VaginalRefusals, arguments[1].Integer), arguments[2].Integer);
                    break;
                case EncounterStateAction.SetPreference:
                    actor.SetAauEncounterPreference(arguments[1].Integer, arguments[2].Boolean);
                    if (runtime.EncounterParticipant(actor.Seat) is { } participant)
                        participant.Preferences = actor.EncounterPreferences;
                    runtime.Social?.PublishAauRosterMember(actor);
                    break;
                case >= EncounterStateAction.SetFirstPartner and <= EncounterStateAction.SetLatestPartner:
                    var slot = (EncounterPartner)(action - EncounterStateAction.SetFirstPartner);
                    actor.Status.SetAauEncounterPartner((int)slot, arguments[1].String);
                    break;
                case EncounterStateAction.SetCycleRisk:
                    actor.SetAauCycleRisk(arguments[1].Integer, arguments[2].Integer);
                    runtime.Social?.PublishAauRosterMember(actor);
                    break;
                default:
                    throw new InvalidDataException($"AA2U encounter state action {action} was not bound.");
            }
        }

        private void SetEncounterExperience(CampusSocialState.Actor actor, bool anal, bool experienced)
        {
            actor.SetAauEncounterExperience(anal, experienced);
            if (runtime.EncounterParticipant(actor.Seat) is { } participant)
            {
                if (anal)
                    participant.AnalExperience = experienced;
                else
                    participant.Experienced = experienced;
            }
            runtime.Social?.PublishAauRosterMember(actor);
        }

        private static EncounterCounterKind CounterWriteKind(EncounterStateAction action)
        {
            return action switch
            {
                EncounterStateAction.SetVaginalFinishes => EncounterCounterKind.InternalFinishes,
                EncounterStateAction.SetAnalFinishes => EncounterCounterKind.AnalFinishes,
                EncounterStateAction.SetOralFinishes => EncounterCounterKind.OralFinishes,
                EncounterStateAction.SetWeightedFinishes => EncounterCounterKind.WeightedFinishes,
                EncounterStateAction.SetClimaxes => EncounterCounterKind.CombinedClimaxes,
                EncounterStateAction.SetSharedClimaxes => EncounterCounterKind.SharedClimaxes,
                EncounterStateAction.SetProtectionUses => EncounterCounterKind.ProtectionUses,
                EncounterStateAction.SetVaginalContacts => EncounterCounterKind.VaginalContacts,
                EncounterStateAction.SetAnalContacts => EncounterCounterKind.AnalContacts,
                EncounterStateAction.SetPairEncounters => EncounterCounterKind.PairEncounters,
                EncounterStateAction.SetRiskyFinishes => EncounterCounterKind.RiskyInternalFinishes,
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
        }

        private AauValue EvaluateEncounterStateExpression(AauValueType type, int id, AauValue[] arguments)
        {
            var actor = runtime.CardActor(arguments[0].Integer);
            return type switch
            {
                AauValueType.Integer => new(ReadEncounterStateInteger((EncounterStateInteger)id, actor, arguments)),
                AauValueType.Boolean => new(ReadEncounterStateBoolean((EncounterStateBoolean)id, actor, arguments)),
                AauValueType.String => new(actor is null ? "-" : actor.Status.EncounterPartner((int)PartnerSlot((EncounterStateString)id)) ?? ""),
                _ => throw new InvalidDataException($"AA2U {type} encounter state expression {id} was not bound.")
            };
        }

        private int ReadEncounterStateInteger(EncounterStateInteger expression, CampusSocialState.Actor? actor, AauValue[] arguments)
        {
            switch (expression)
            {
                case EncounterStateInteger.CycleRisk:
                    return actor?.AauCycleRisk(arguments[1].Integer) ?? 3;
                case EncounterStateInteger.Compatibility:
                    return runtime.CardActor(arguments[1].Integer) is not null ? actor?.CompatibilityWith(arguments[1].Integer) ?? 0 : 0;
                case EncounterStateInteger.FirstExperienceAttempt:
                    return (uint)arguments[1].Integer < ClassData.SeatCount
                        ? actor?.Status.EncounterWord(OriginalEncounterCounterIds.PairOffset(EncounterCounterKind.VaginalRefusals, arguments[1].Integer)) ?? -1 : -1;
                default:
                    return ReadEncounterCounter(expression, actor, arguments);
            }
        }

        private int ReadEncounterCounter(EncounterStateInteger expression, CampusSocialState.Actor? actor, AauValue[] arguments)
        {
            if (CounterQuery(expression) is not { } query)
                throw new InvalidDataException($"AA2U encounter counter {expression} was not bound.");
            if (actor is null)
                return 0;
            if (!query.Total)
            {
                int partner = arguments[1].Integer;
                return runtime.CardActor(partner) is not null ? actor.Status.EncounterWord(OriginalEncounterCounterIds.PairOffset(query.Kind, partner)) : 0;
            }

            int total = 0;
            foreach (int seat in runtime._cards.Keys)
            {
                if (seat != actor.Seat)
                    total = unchecked(total + actor.Status.EncounterWord(OriginalEncounterCounterIds.PairOffset(query.Kind, seat)));
            }

            return total;
        }

        private static bool ReadEncounterStateBoolean(EncounterStateBoolean expression, CampusSocialState.Actor? actor, AauValue[] arguments)
        {
            return expression switch
            {
                EncounterStateBoolean.Experience => actor?.HasEncounterExperience ?? false,
                EncounterStateBoolean.AnalExperience => actor?.HasAnalExperience ?? false,
                EncounterStateBoolean.Preference => actor?.AauEncounterPreference(arguments[1].Integer) ?? false,
                _ => throw new ArgumentOutOfRangeException(nameof(expression))
            };
        }

        private static EncounterPartner PartnerSlot(EncounterStateString expression)
        {
            return expression switch
            {
                EncounterStateString.FirstPartner => EncounterPartner.First,
                EncounterStateString.FirstAnalPartner => EncounterPartner.FirstAnal,
                EncounterStateString.LatestPartner => EncounterPartner.Latest,
                _ => throw new ArgumentOutOfRangeException(nameof(expression))
            };
        }
    }
}
