using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int FightStopMoodRows = 62;
    private const int FightStopMoodColumns = 9;
    private const int FightStopTraitRows = 40;
    private const int FightStopTraitColumns = 2;
    private float[][]? _fightStopMoods, _fightStopTraits;

    internal bool CanResolveFightInterruption(int observer, int selected, int otherSeat)
    {
        _fightStopMoods ??= ReadActivityTable("jg2_01_01_03.lst", FightStopMoodRows, FightStopMoodColumns);
        _fightStopTraits ??= ReadActivityTable("jg2_00_00_04.lst", FightStopTraitRows, FightStopTraitColumns);

        return observer != selected && observer != otherSeat && selected != otherSeat &&
            _actors.ContainsKey(observer) && _actors.ContainsKey(selected) && _actors.ContainsKey(otherSeat) &&
            GetRules() is not null && LoadActivityRelationships() is not null &&
            _fightStopMoods is not null && _fightStopTraits is not null &&
            !HasFightIgnoreHistory(selected, observer);
    }

    internal CampusConversationInterruptionOutcome? ResolveFightInterruption(
        int observer,
        int selected,
        int otherSeat,
        Func<int> draw)
    {
        if (!CanResolveFightInterruption(observer, selected, otherSeat))
        {
            return null;
        }

        Actor[] roles = [_actors[observer], _actors[selected], _actors[otherSeat]];
        var rules = _rules!;
        //4397E0/43C0E0 provisionally enters65 with response0.587C00 returns
        //before a response lottery, then43DC30 records a second contact.
        Contact(0, 1);
        Contact(0, 1);
        roles[0].Status.RecordAction(
            selected,
            (int)CampusAction.FightIntervention,
            0,
            sent: true);
        roles[1].Status.RecordAction(
            observer,
            (int)CampusAction.FightIntervention,
            0,
            sent: false);
        var interventionHistoryKey = (observer, selected, (int)CampusAction.FightIntervention);
        _recent[interventionHistoryKey] = _recent.GetValueOrDefault(interventionHistoryKey).Add(0);
        _daily[interventionHistoryKey] = _daily.GetValueOrDefault(interventionHistoryKey).Add(0);
        //43C280 emits31 on the intervening actor, with original fighter order.
        roles[0].Status.RecordEvent(
            31,
            0,
            selected,
            otherSeat);
        var points = LoadActivityRelationships()![34];
        rules.ApplyRelationshipValues(
            points,
            roles[1],
            roles[2],
            _relationships[(selected, otherSeat)],
            draw);
        rules.ApplyRelationshipValues(
            points,
            roles[2],
            roles[1],
            _relationships[(otherSeat, selected)],
            draw);
        //The observer's35 effect is two separate calls, each attributed to
        //one fighter. Fighters'34 effects are each attributed to the observer.
        ApplyMood(0, 35, 1);
        ApplyMood(0, 35, 2);
        ApplyMood(1, 34, 0);
        ApplyMood(2, 34, 0);
        //43CE70's common triple prelude contacts every pair;4419C0 supplies
        //Act/Psv/Psv without another response/result draw or final voice delay.
        Contact(0, 1);
        Contact(0, 2);
        Contact(1, 2);
        foreach (var contactOwner in roles)
        {
            foreach (var recipient in roles.Where(
                recipient => recipient != contactOwner))
            {
                contactOwner.RefreshContactHistory(recipient.Seat);
            }
        }

        return new(
            (int)CampusAction.FightIntervention,
            observer,
            selected,
            otherSeat,
            0,
            0,
            0,
            -1,
            null);

        void Contact(int firstRole, int secondRole)
        {
            foreach (int contactHistoryType in new[]
            {
                0,
                1
            })
            {
                roles[firstRole].Status.RecordEvent(contactHistoryType, 1, roles[secondRole].Seat);
                roles[secondRole].Status.RecordEvent(contactHistoryType, 1, roles[firstRole].Seat);
            }
        }

        void ApplyMood(int moodOwnerRole, int moodRow, int moodSourceRole)
        {
            var actor = roles[moodOwnerRole];
            int[] mood = CampusEncounterInterruptionEffects.MoodPoints(
                _fightStopMoods![moodRow],
                _fightStopTraits!,
                actor.HasTrait);
            if (mood.Sum() == 0)
            {
                return;
            }

            actor.Mood.Apply(
                mood,
                draw);
            var moodSourceActor = roles[moodSourceRole];
            actor.RecordMoodSources(moodSourceActor, mood);
        }
    }
}
