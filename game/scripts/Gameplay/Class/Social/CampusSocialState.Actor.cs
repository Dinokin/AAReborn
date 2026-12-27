using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

internal enum CampusAbility
{
    Intelligence = 0,
    Strength = 1,
    Club = 2
}

internal sealed partial class CampusSocialState
{
    internal sealed partial class Actor
    {
        private const int ActorValueMinimum = 100;
        private const int ActorValueMaximum = 999;
        private const int ActorTierZeroMaximum = 200;
        private const int ActorTierOneMaximum = 400;
        private const int ActorTierTwoMaximum = 600;
        private const int ActorTierThreeMaximum = 800;
        private const int ActorTierFourMaximum = 900;
        private const int ActorGradeWidth = 100;
        private const int ActorWeightedAbility = 4;
        private const int ActorClubWeightSum = 5;
        private const int ActorStrengthWeightedCategoryLimit = 5;
        private const int ActorIntelligenceWeightedCategoryLimit = 7;
        private const int ActorApologyFlagsOffset = 0x45;
        private const int ActorApologyFlagCount = 10;
        private const int ActorGrievanceFlagThreshold = 3;
        private const int ActorConcernFlagsOffset = 0x50;
        private const int ActorConcernFlagCount = 6;
        private const byte NpcContactLocked = 1;
        private const int LoadStaminaLimit = 1000;
        private readonly int[] _abilityTiers;
        private readonly Dictionary<int, OpinionProgress> _changedOpinions = [];
        private readonly HashSet<int> _clearedContacts = new();
        private readonly Dictionary<int, LoverProgress> _lovers = [];
        private readonly byte[] _traits;
        private Dictionary<int, OpinionProgress>? _opinions;

        internal Actor(int seat, RosterMember member, MemberProgress? saved, Dictionary<Guid, int> seatsByCharacter)
        {
            Seat = seat;
            CharacterId = member.CharacterId;
            Card = member.NativeCard!;
            Gender = member.Gender;
            Personality = member.Personality;
            EncounterName = $"{member.Family} {member.Given}".Trim();
            Club = member.Club;
            // 0x537E80 writes these fields individually, omitting the in-memory padding bytes.
            RosterCard.CampusCardAbilities abilities = RosterCard.ReadCampusAbilities(Card);
            Grades = abilities.Grades;
            AbilityValues = abilities.Values;
            Stamina = Math.Min(LoadStaminaLimit, StaminaCapacity());
            _abilityTiers = abilities.Tiers;
            RosterCard.CampusCardTraits traits = RosterCard.ReadCampusTraits(Card);
            Sociability = traits.Sociability;
            Virtue = traits.Virtue;
            Orientation = traits.Orientation;
            _traits = traits.Traits;
            Mood = new CampusSocialMood(this, saved?.Mood);

            if (saved is not null)
            {
                _opinions = RestoreOpinions(saved.Opinions, seatsByCharacter);

                foreach ((Guid identity, LoverProgress lover) in saved.Lovers)
                {
                    if (seatsByCharacter.TryGetValue(identity, out int partner))
                        _lovers.Add(partner, lover);
                }
            }

            Status = new CampusSocialStatus(saved?.Memory, this);
            InitializeOrdinaryRelationshipSlots(saved, seatsByCharacter);
        }

        internal bool HasSavedSocialState => _opinions is not null;

        internal Guid CharacterId { get; }

        internal int Seat { get; }

        internal bool IsPlayer { get; set; }

        internal byte[] Card { get; set; }

        internal int Gender { get; }

        internal int Personality { get; private set; }

        internal int Club { get; set; }

        internal int Orientation { get; private set; }

        internal int Sociability { get; private set; }

        internal int Virtue { get; private set; }

        internal int[] Grades { get; }

        internal int[] AbilityValues { get; }

        internal CampusSocialMood Mood { get; }

        internal CampusSocialStatus Status { get; private set; }

        internal CampusAiState? NpcStatusOverride { get; set; }

        internal byte NpcInteractionLock { get; set; }

        internal IdleGreetingPhase? RequestedIdlePose { get; set; }

        internal bool IsNpcInteractionLocked => NpcInteractionLock == NpcContactLocked;

        internal bool Trained { get; private set; }

        internal bool CardChanged { get; set; }

        internal int Stamina { get; set; }

        internal int StaminaCapacity() => Math.Max(0, unchecked(AbilityValues[(int)CampusAbility.Intelligence] + AbilityValues[(int)CampusAbility.Strength]) / 2);

        internal void Train(int intelligence, int strength, int clubCategory)
        {
            int trainedIntelligence = AbilityValues[0] + intelligence;
            AbilityValues[0] = Math.Clamp(trainedIntelligence, ActorValueMinimum, ActorValueMaximum);
            int trainedStrength = AbilityValues[1] + strength;
            AbilityValues[1] = Math.Clamp(trainedStrength, ActorValueMinimum, ActorValueMaximum);

            AbilityValues[2] = clubCategory switch
            {
                < ActorStrengthWeightedCategoryLimit => (AbilityValues[0] + ActorWeightedAbility * AbilityValues[1]) / ActorClubWeightSum,
                < ActorIntelligenceWeightedCategoryLimit => (ActorWeightedAbility * AbilityValues[0] + AbilityValues[1]) / ActorClubWeightSum,
                _ => (AbilityValues[0] + AbilityValues[1]) / 2
            };

            for (var abilityIndex = 0; abilityIndex < Grades.Length; abilityIndex++)
            {
                int abilityGrade = AbilityValues[abilityIndex] / ActorGradeWidth - 1;
                Grades[abilityIndex] = Math.Max(0, abilityGrade);
            }

            _abilityTiers[(int)CampusAbility.Intelligence] = AbilityTier(AbilityValues[(int)CampusAbility.Intelligence]);
            _abilityTiers[(int)CampusAbility.Strength] = AbilityTier(AbilityValues[(int)CampusAbility.Strength]);

            Trained = true;
        }

        internal RosterMember WithUpdatedCard(RosterMember member)
        {
            // Wardrobe edits can replace the style metadata while this actor remains active.
            byte[] original = member.NativeCard!;
            int previewLength = RosterCard.PreviewLength(original);
            ReadOnlySpan<byte> fields = original.AsSpan(previewLength, RosterCard.V103HeaderSize);
            Span<byte> updated = stackalloc byte[RosterCard.V103HeaderSize];
            fields.CopyTo(updated);
            UpdateCardFields(updated);

            if (updated.SequenceEqual(fields))
                return member;

            var card = (byte[])original.Clone();
            updated.CopyTo(card.AsSpan(previewLength));

            return member with
            {
                NativeCard = card
            };
        }

        internal void UpdateCardFields(Span<byte> fields)
        {
            if (Trained || CardChanged)
                RosterCard.WriteCampusAbilities(fields, _abilityTiers, Grades, AbilityValues);

            WriteEncounterCardFields(fields);
        }

        private static byte AbilityTier(int abilityValue)
        {
            return abilityValue switch
            {
                <= ActorTierZeroMaximum => 0,
                <= ActorTierOneMaximum => 1,
                <= ActorTierTwoMaximum => 2,
                <= ActorTierThreeMaximum => 3,
                <= ActorTierFourMaximum => 4,
                _ => 5
            };
        }

        internal bool HasTrait(int traitIndex) => (uint)traitIndex < _traits.Length && _traits[traitIndex] != 0;

        internal bool HasLover(int targetSeat) => (uint)targetSeat < GameSession.SeatCount && ReadLoverProgress(targetSeat).Flag != 0;

        internal bool Opinion(int targetSeat, int opinionFieldOffset)
        {
            if (OpinionEntry(targetSeat) is { } opinion)
                return opinion.Flag(opinionFieldOffset) != 0;

            return HasOpinion(targetSeat) && OpinionProgress.InitialFlag(opinionFieldOffset) != 0;
        }

        private OpinionProgress? OpinionEntry(int targetSeat) => _changedOpinions.GetValueOrDefault(targetSeat) ?? (_clearedContacts.Contains(targetSeat) ? null : _opinions?.GetValueOrDefault(targetSeat));

        internal void ClearApologyFlags(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
                return;

            OpinionProgress changed = EditOpinion(targetSeat);

            for (int flag = ActorApologyFlagsOffset; flag < ActorApologyFlagsOffset + ActorApologyFlagCount; flag++)
                changed.SetFlag(flag, 0);

            changed.SetFlag(6, 0);
        }

        internal void RefreshContactHistory(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
                return;

            bool noContactHistory = !Status.Events(0).Any(contactEvent =>
            {
                var historySeat = (byte)targetSeat;

                return contactEvent.Seats.Contains(historySeat);
            });

            SetOpinion(targetSeat, OpinionProgress.NoContactHistoryFlag, noContactHistory);
        }

        internal void RefreshGrievance(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
                return;

            bool hasGrievance = !HasTrait(35) && Enumerable.Range(ActorApologyFlagsOffset, ActorApologyFlagCount).Count(apologyFlagOffset => Opinion(targetSeat, apologyFlagOffset)) >= ActorGrievanceFlagThreshold;
            SetOpinion(targetSeat, 6, hasGrievance);
        }

        internal void RecordRomanticConcern(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
                return;

            if (!Opinion(targetSeat, 0x51))
            {
                SetOpinion(targetSeat, 0x51, true);
                ResetConcernDays(targetSeat);
            }

            RefreshRomanticConcern(targetSeat);
        }

        internal void SetOpinion(int targetSeat, int opinionFieldOffset, bool enabled)
        {
            byte nextFlag = enabled ? (byte)1 : (byte)0;

            if (ReadOpinionFlag(targetSeat, opinionFieldOffset) != nextFlag)
                SetOpinionFlag(targetSeat, opinionFieldOffset, nextFlag);
        }

        private byte ReadOpinionFlag(int targetSeat, int opinionFieldOffset) => OpinionEntry(targetSeat)?.Flag(opinionFieldOffset) ?? OpinionProgress.InitialFlag(opinionFieldOffset);

        private void SetOpinionFlag(int targetSeat, int opinionFieldOffset, byte strength)
        {
            EditOpinion(targetSeat).SetFlag(opinionFieldOffset, strength);
        }

        private OpinionProgress EditOpinion(int targetSeat)
        {
            if (!_changedOpinions.TryGetValue(targetSeat, out OpinionProgress? changed))
            {
                changed = OpinionEntry(targetSeat)?.Copy() ?? OpinionProgress.Initial();
                _changedOpinions.Add(targetSeat, changed);
            }

            return changed;
        }

        internal bool HasOpinion(int targetSeat) => _opinions is null || _clearedContacts.Contains(targetSeat) || _opinions.ContainsKey(targetSeat);

        internal void ClearContact(int targetSeat)
        {
            InvalidateActivityOpinion(targetSeat);
            _clearedContacts.Add(targetSeat);
            _changedOpinions[targetSeat] = OpinionProgress.Initial();
            _ordinarySavedRelationshipSlots.Remove(targetSeat);
            SetRomanceLover(targetSeat, false);
            SetCompatibility(targetSeat, 0);
            _moodSources.RemoveWhere(moodSource => moodSource.SourceSeat == targetSeat);
            Status.ClearContact(targetSeat);
        }

        internal bool HasEvent(int historyType, int? historyValue, int? maxClass, int firstSeat, int secondSeat = -1, int thirdSeat = -1)
        {
            return Status.Events(historyType).Any(historyEvent => (historyValue is null || historyEvent.Payload == historyValue) && (maxClass is null || historyEvent.Class <= maxClass) && historyEvent.Matches(firstSeat, secondSeat, thirdSeat));
        }
    }
}