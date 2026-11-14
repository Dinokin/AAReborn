internal sealed partial class CampusSocialState
{
    private const int FightStopMoodRows = 62;
    private const int FightStopMoodColumns = 9;
    private const int FightStopTraitRows = 40;
    private const int FightStopTraitColumns = 2;
    private float[][]? _fightStopMoods, _fightStopTraits;

    internal bool CanResolveFightInterruption(int observer, int selected, int other)
    {
        _fightStopMoods ??= ReadActivityTable("jg2_01_01_03.lst", FightStopMoodRows, FightStopMoodColumns);
        _fightStopTraits ??= ReadActivityTable("jg2_00_00_04.lst", FightStopTraitRows, FightStopTraitColumns);

        return observer != selected && observer != other && selected != other &&
            _actors.ContainsKey(observer) && _actors.ContainsKey(selected) && _actors.ContainsKey(other) &&
            GetRules() is not null && LoadActivityRelationships() is not null &&
            _fightStopMoods is not null && _fightStopTraits is not null &&
            !HasFightIgnoreHistory(selected, observer);
    }

    internal CampusConversationInterruptionOutcome? ResolveFightInterruption(
        int observer,
        int selected,
        int other,
        Func<int> draw)
    {
        if (!CanResolveFightInterruption(observer, selected, other))
        {
            return null;
        }

        Actor[] roles = [_actors[observer], _actors[selected], _actors[other]];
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
        var key = (observer, selected, (int)CampusAction.FightIntervention);
        _recent[key] = _recent.GetValueOrDefault(key).Add(0);
        _daily[key] = _daily.GetValueOrDefault(key).Add(0);
        //43C280 emits31 on the intervening actor, with original fighter order.
        roles[0].RecordEvent(
            31,
            0,
            selected,
            other);
        var points = LoadActivityRelationships()![34];
        rules.ApplyRelationshipValues(
            points,
            roles[1],
            roles[2],
            _relationships[(selected, other)],
            draw);
        rules.ApplyRelationshipValues(
            points,
            roles[2],
            roles[1],
            _relationships[(other, selected)],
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
        foreach (var owner in roles)
        {
            foreach (var recipient in roles.Where(
                recipient => recipient != owner))
            {
                owner.RefreshContactHistory(recipient.Seat);
            }
        }

        return new(
            (int)CampusAction.FightIntervention,
            observer,
            selected,
            other,
            0,
            0,
            0,
            -1,
            null);

        void Contact(int first, int second)
        {
            foreach (int type in new[]
            {
                0,
                1
            })
            {
                roles[first].RecordEvent(type, 1, roles[second].Seat);
                roles[second].RecordEvent(type, 1, roles[first].Seat);
            }
        }

        void ApplyMood(int role, int row, int target)
        {
            var actor = roles[role];
            int[] mood = CampusEncounterInterruptionEffects.MoodPoints(
                _fightStopMoods![row],
                _fightStopTraits!,
                actor.HasTrait);
            if (mood.Sum() == 0)
            {
                return;
            }

            actor.Mood.Apply(
                mood,
                draw);
            var other = roles[target];
            actor.RecordMoodSources(other, mood);
        }
    }
}
