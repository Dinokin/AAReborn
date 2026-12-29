using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Class.Social;

internal sealed record CampusSocialOutcome(int Action, int InitiatorSeat, int RecipientSeat, int Response, int Score, int EffectRow, int? AboutSeat = null)
{
    internal CampusEncounterReplyFlags ReplyFlags { get; set; }

    internal CampusModuleEncounterRoute? ModuleRoute { get; set; }
}

internal sealed partial class CampusSocialState
{
    private const int SocialDefaultMoodAxis = 8;
    private const int SocialDefaultOrdinalTrait = 2;
    private readonly Dictionary<int, Actor> _actors = new();
    private readonly Dictionary<(int Initiator, int Recipient, int Action), CampusActionRecord> _daily = new();
    private readonly Func<string, string, byte[]?> _read;
    private readonly Dictionary<(int Initiator, int Recipient, int Action), CampusActionRecord> _recent = new();
    private readonly Dictionary<(int OwnerSeat, int OtherSeat), CampusSocialRelation> _relationships = new();
    private IReadOnlyList<Club> _clubs = [];
    private bool _loadedRules;
    private AauModuleSession? _modules;
    private int _playerSeat = -1;
    private CampusSocialRules? _rules;

    internal CampusSocialState(Func<string, string, byte[]?>? read = null)
    {
        _read = read ?? ((pack, member) => Assets.Instance.ReadMember(pack, member));
    }

    internal AauModuleSession? Modules
    {
        get => _modules;
        set
        {
            _modules = value;

            if (_rules is not null)
                _rules.Modules = value;
        }
    }

    internal bool PlayerIsTeacher => _playerSeat == GameSession.TeacherSeat;

    internal CampusSchoolDay? SchoolDay { get; set; }

    internal int MoodAxis(int seat) => _actors.TryGetValue(seat, out Actor? actor) ? actor.Mood.Mode : SocialDefaultMoodAxis;

    internal int? LeadingRelationshipAxis(int ownerSeat, int otherSeat)
    {
        (int ownerSeat, int otherSeat) relationshipKey = (ownerSeat, otherSeat);

        return _relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relation) ? relation.LeadingAxis : null;
    }

    internal int Sociability(int seat) => _actors.TryGetValue(seat, out Actor? actor) ? actor.Sociability : SocialDefaultOrdinalTrait;

    internal int Virtue(int seat) => _actors.TryGetValue(seat, out Actor? actor) ? actor.Virtue : SocialDefaultOrdinalTrait;

    internal int Orientation(int seat) => _actors.TryGetValue(seat, out Actor? actor) ? actor.Orientation : SocialDefaultOrdinalTrait;

    internal int AbilityGrade(int seat, int abilityKind) => _actors.TryGetValue(seat, out Actor? actor) && (uint)abilityKind < OrdinaryAbilityCount ? actor.Grades[abilityKind] : 0;

    internal int StaminaCapacity(int seat) => _actors.GetValueOrDefault(seat)?.StaminaCapacity() ?? 0;

    internal int Stamina(int seat) => _actors.GetValueOrDefault(seat)?.Stamina ?? 0;

    internal void SetStamina(int seat, int stamina)
    {
        if (_actors.TryGetValue(seat, out Actor? actor))
            actor.Stamina = stamina;
    }

    internal void SpendPeriodStamina(int seat, int cost)
    {
        const int depletedStamina = -1;
        const int maximumStamina = 999;
        SetStamina(seat, Math.Clamp(Stamina(seat) - cost, depletedStamina, maximumStamina));
    }

    internal Actor? ActorAt(int seat) => _actors.GetValueOrDefault(seat);

    internal bool HasTrait(int seat, int nativeIndex) => _actors.TryGetValue(seat, out Actor? actor) && actor.HasTrait(nativeIndex);

    internal ReadOnlySpan<int> RelationshipLevels(int ownerSeat, int otherSeat)
    {
        if (_relationships.TryGetValue((ownerSeat, otherSeat), out CampusSocialRelation? relationship))
            return relationship.Levels;

        return
        [
            OrdinaryNeutralLevel,
            OrdinaryNeutralLevel,
            OrdinaryNeutralLevel,
            OrdinaryNeutralLevel
        ];
    }

    internal ReadOnlySpan<int> RelationshipCounts(int ownerSeat, int otherSeat)
    {
        if (_relationships.TryGetValue((ownerSeat, otherSeat), out CampusSocialRelation? relationship))
            return relationship.Counts;

        return [];
    }

    internal int RelationshipLevel(int ownerSeat, int otherSeat, int axis)
    {
        (int ownerSeat, int otherSeat) relationshipKey = (ownerSeat, otherSeat);

        return _relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relationship) && (uint)axis < OrdinaryRelationshipAxisCount ? relationship.Levels[axis] : OrdinaryNeutralLevel;
    }

    internal bool HasStrongLove(int ownerSeat, int targetSeat) => RelationshipLevel(ownerSeat, targetSeat, 0) == 0;

    private bool IsNeutral(int ownerSeat, int targetSeat)
    {
        ReadOnlySpan<int> levels = RelationshipLevels(ownerSeat, targetSeat);

        return levels[0] == OrdinaryNeutralLevel && levels[1] == OrdinaryNeutralLevel;
    }

    internal int RelationshipCount(int ownerSeat, int otherSeat, int axis)
    {
        (int ownerSeat, int otherSeat) relationshipKey = (ownerSeat, otherSeat);

        return _relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relationship) && (uint)axis < OrdinaryRelationshipAxisCount ? relationship.Counts[axis] : 0;
    }

    internal bool HasStatusSeatFlag(int ownerSeat, int flaggedSeat) => _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.Status.HasSeatFlag(flaggedSeat);

    internal bool HasLover(int ownerSeat, int loverSeat) => _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.HasLover(loverSeat);

    internal bool HasOtherLover(int ownerSeat, int excludedSeat)
    {
        return _actors.TryGetValue(ownerSeat, out Actor? actor) && Enumerable.Range(0, GameSession.SeatCount).Any(seat => seat != excludedSeat && actor.HasLover(seat));
    }

    internal bool HasOpinionFlag(int ownerSeat, int otherSeat, int nativeByteOffset) => _actors.TryGetValue(ownerSeat, out Actor? opinionOwner) && opinionOwner.Opinion(otherSeat, nativeByteOffset);

    internal void Load(ClassData? classData)
    {
        _highestPopularityTier = UnknownPopularityTier;
        _mostPopularSeats.Clear();
        AiActivitySource = null;
        ActiveAutonomy = null;
        Ambience = null;
        SchoolDay = null;
        ClearSpecialNotices();
        _actors.Clear();
        _relationships.Clear();
        InvalidateRelationships();
        _daily.Clear();
        BeginPeriod();
        LoadDayState(classData);
        SyncRoster(classData);
    }

    internal void SyncRoster(ClassData? classData, bool newcomers = false)
    {
        _playerSeat = classData?.PlayerSeat ?? -1;
        _clubs = classData?.Clubs ?? [];

        if (classData is null)
            return;

        foreach (int removedSeat in _actors.Keys.Where(seat => !classData.Roster.TryGetValue(seat, out RosterMember? member) || _actors[seat].CharacterId != member.CharacterId).ToArray())
        {
            InvalidateRelationships();
            _actors.Remove(removedSeat);
            _mostPopularSeats.Remove(removedSeat);
            _newcomerSeats.Remove(removedSeat);

            foreach (Actor actor in _actors.Values)
                actor.ClearContact(removedSeat);

            foreach ((int OwnerSeat, int OtherSeat) pair in _relationships.Keys)
            {
                if (pair.OwnerSeat == removedSeat || pair.OtherSeat == removedSeat)
                    _relationships.Remove(pair);
            }

            foreach ((int Initiator, int Recipient, int Action) recentActionKey in _recent.Keys)
            {
                if (recentActionKey.Initiator == removedSeat || recentActionKey.Recipient == removedSeat)
                    _recent.Remove(recentActionKey);
            }

            foreach ((int Initiator, int Recipient, int Action) dailyActionKey in _daily.Keys)
            {
                if (dailyActionKey.Initiator == removedSeat || dailyActionKey.Recipient == removedSeat)
                    _daily.Remove(dailyActionKey);
            }
        }

        Dictionary<Guid, int>? seatsByCharacter = null;
        Dictionary<int, MemberProgress?>? originalBySeat = null;

        foreach ((int seat, RosterMember member) in classData.Roster)
        {
            if (_actors.TryGetValue(seat, out Actor? actor))
            {
                actor.Club = member.Club;
                actor.IsPlayer = seat == _playerSeat;

                continue;
            }

            MemberProgress? original = SavedProgress(seat);
            seatsByCharacter ??= classData.Roster.ToDictionary(static entry => entry.Value.CharacterId, static entry => entry.Key);

            var newActor = new Actor(seat, member, original, seatsByCharacter)
            {
                IsPlayer = seat == _playerSeat,
                ActivityOpinionState = this
            };

            InvalidateRelationships();
            _actors.Add(seat, newActor);

            foreach (Actor observer in _actors.Values)
                observer.InvalidateActivityOpinion(seat);

            if (newcomers && !InitialDay && !_newcomerSeats.Contains(seat))
                _newcomerSeats.Add(seat);
        }

        foreach (int ownerSeat in _actors.Keys)
        {
            foreach (int otherSeat in _actors.Keys)
            {
                (int ownerSeat, int otherSeat) relationshipKey = (ownerSeat, otherSeat);

                if (ownerSeat == otherSeat || _relationships.ContainsKey(relationshipKey))
                    continue;

                RelationProgress? saved = null;

                if (SavedProgress(ownerSeat) is { } ownerProgress && SavedProgress(otherSeat) is not null)
                    ownerProgress.Relationships.TryGetValue(classData.Roster[otherSeat].CharacterId, out saved);

                var relation = new CampusSocialRelation(saved, _actors[ownerSeat], otherSeat);
                _relationships.Add(relationshipKey, relation);
            }
        }

        MemberProgress? SavedProgress(int seat)
        {
            originalBySeat ??= [];

            if (!originalBySeat.TryGetValue(seat, out MemberProgress? progress))
            {
                progress = classData.ProgressForSeat(seat);
                originalBySeat.Add(seat, progress);
            }

            return progress;
        }
    }

    internal void RebindSavedCards(ClassData classData)
    {
        foreach ((int seat, Actor actor) in _actors)
        {
            actor.Card = WithUpdatedCard(seat, classData.Roster[seat]).NativeCard!;
            actor.InvalidateActivityOpinionTargets();
        }

        _playerSeat = classData.PlayerSeat;
    }

    internal RosterMember WithUpdatedCard(int seat, RosterMember member) => _actors.TryGetValue(seat, out Actor? actor) && (actor.Trained || actor.EncounterCardChanged || actor.CardChanged) ? actor.WithUpdatedCard(member) : member;

    private float[][]? ReadActivityTable(string file, int rows, int columns, bool skipIndex = false)
    {
        try
        {
            return OriginalSocialTables.Read(_read, new OriginalCoefficientTableLayout(file, rows, columns, skipIndex));
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            var warningMessage = $"Could not load the original campus activity table. {error.Message}";
            Assets.Log?.Warn(warningMessage);

            return null;
        }
    }

    private CampusSocialRules? GetRules()
    {
        if (!_loadedRules)
        {
            _loadedRules = true;
            _rules = CampusSocialRules.Load(_read, RefreshRelationshipOpinions);

            if (_rules is not null)
                _rules.Modules = Modules;
        }

        return _rules;
    }
}