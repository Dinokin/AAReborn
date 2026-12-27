using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Gameplay.Class.Social;

internal enum CampusCardAttribute
{
    Virtue,
    Personality,
    VoicePitch,
    Club,
    ClubScore,
    ClubGrade,
    Intelligence,
    IntelligenceScore,
    IntelligenceGrade,
    Strength,
    StrengthScore,
    StrengthGrade,
    Sociability,
    Orientation,
    FightingStyle
}

internal sealed partial class CampusSocialState
{
    internal int ModuleRelationshipPoints(int owner, int target, int axis) => _relationships.TryGetValue((owner, target), out CampusSocialRelation? relation) ? relation.Points(axis) : 0;

    internal void ApplyModuleRelationship(CampusDirectedPair pair, ReadOnlySpan<int> points, bool replace, Func<int> draw)
    {
        if (!_relationships.TryGetValue((pair.Owner, pair.Target), out CampusSocialRelation? relation))
            return;

        Actor owner = _actors[pair.Owner];
        Actor target = _actors[pair.Target];

        if (replace)
            relation.ResetPoints();

        relation.Apply(points, draw);
        RefreshRelationshipOpinions(owner, target);
    }

    internal sealed partial class Actor
    {
        internal const int FirstOpinionFlag = 4;
        internal const int LastOpinionFlag = 0x55;
        internal const int OpinionTimerStart = 0x58;
        internal const int OpinionRecordSize = 0x5c;
        private byte[]? _ownedCard;

        internal int ReadCardAttribute(CampusCardAttribute attribute)
        {
            return attribute switch
            {
                CampusCardAttribute.Virtue => Virtue,
                CampusCardAttribute.Personality => RosterCard.NativeFields(Card)[OriginalCardFields.PersonalityField],
                CampusCardAttribute.VoicePitch => RosterCard.NativeFields(Card)[OriginalCardFields.VoicePitch],
                CampusCardAttribute.Club => Club,
                CampusCardAttribute.ClubScore => AbilityValues[(int)CampusAbility.Club],
                CampusCardAttribute.ClubGrade => Grades[(int)CampusAbility.Club],
                CampusCardAttribute.Intelligence => _abilityTiers[(int)CampusAbility.Intelligence],
                CampusCardAttribute.IntelligenceScore => AbilityValues[(int)CampusAbility.Intelligence],
                CampusCardAttribute.IntelligenceGrade => Grades[(int)CampusAbility.Intelligence],
                CampusCardAttribute.Strength => _abilityTiers[(int)CampusAbility.Strength],
                CampusCardAttribute.StrengthScore => AbilityValues[(int)CampusAbility.Strength],
                CampusCardAttribute.StrengthGrade => Grades[(int)CampusAbility.Strength],
                CampusCardAttribute.Sociability => Sociability,
                CampusCardAttribute.Orientation => Orientation,
                CampusCardAttribute.FightingStyle => RosterCard.ReadFightingStyle(Card),
                _ => throw new ArgumentOutOfRangeException(nameof(attribute))
            };
        }

        internal void SetCardAttribute(CampusCardAttribute attribute, int amount)
        {
            Span<byte> fields = EditableCardFields();

            switch (attribute)
            {
                case CampusCardAttribute.Virtue:
                    Virtue = fields[OriginalCardFields.Virtue] = (byte)amount;

                    return;
                case CampusCardAttribute.Personality:
                    Personality = fields[OriginalCardFields.PersonalityField] = (byte)amount;

                    return;
                case CampusCardAttribute.VoicePitch:
                    fields[OriginalCardFields.VoicePitch] = (byte)amount;

                    return;
                case CampusCardAttribute.Club:
                    Club = fields[RosterCard.NativeClubOffset] = (byte)amount;

                    return;
                case CampusCardAttribute.Sociability:
                    Sociability = fields[OriginalCardFields.Sociability] = (byte)amount;

                    return;
                case CampusCardAttribute.Orientation:
                    Orientation = fields[OriginalCardFields.Orientation] = (byte)amount;

                    return;
                case CampusCardAttribute.FightingStyle:
                    fields[OriginalCardFields.FightingStyle] = (byte)amount;

                    return;
                case CampusCardAttribute.Intelligence:
                    _abilityTiers[(int)CampusAbility.Intelligence] = (byte)amount;

                    break;
                case CampusCardAttribute.Strength:
                    _abilityTiers[(int)CampusAbility.Strength] = (byte)amount;

                    break;
                case CampusCardAttribute.ClubGrade:
                    Grades[(int)CampusAbility.Club] = (byte)amount;

                    break;
                case CampusCardAttribute.IntelligenceGrade:
                    Grades[(int)CampusAbility.Intelligence] = (byte)amount;

                    break;
                case CampusCardAttribute.StrengthGrade:
                    Grades[(int)CampusAbility.Strength] = (byte)amount;

                    break;
                case CampusCardAttribute.ClubScore:
                    AbilityValues[(int)CampusAbility.Club] = amount;

                    break;
                case CampusCardAttribute.IntelligenceScore:
                    AbilityValues[(int)CampusAbility.Intelligence] = amount;

                    break;
                case CampusCardAttribute.StrengthScore:
                    AbilityValues[(int)CampusAbility.Strength] = amount;

                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(attribute));
            }

            RosterCard.WriteCampusAbilities(fields, _abilityTiers, Grades, AbilityValues);
        }

        internal void SetTrait(int index, bool enabled)
        {
            if ((uint)index >= _traits.Length)
                return;

            _traits[index] = EditableCardFields()[OriginalCardFields.Traits + index] = enabled ? (byte)1 : (byte)0;
        }

        internal void SetCardPreference(int index, bool enabled)
        {
            EditableCardFields()[OriginalCardFields.Preferences + index] = enabled ? (byte)1 : (byte)0;
        }

        internal void SetCardExperience(bool anal, bool experienced)
        {
            _encounterExperience &= ~(anal ? EncounterFirstAnalExperienceFlag : EncounterFirstExperienceFlag);
            RosterCard.WriteEncounterExperience(EditableCardFields(), anal, experienced);
        }

        internal void SetCycleRisk(int day, int risk)
        {
            EditableCardFields();
            RosterCard.WriteCycleRisk(Card, day, (byte)risk);
        }

        internal RosterMember ChangeCardText(RosterMember member, CampusCardText field, string text)
        {
            EditableCardFields();
            string stored = RosterCard.WriteModuleText(Card, field, text);

            RosterMember updated = field switch
            {
                CampusCardText.Family => member with
                {
                    Family = stored,
                    NativeCard = Card
                },
                CampusCardText.Given => member with
                {
                    Given = stored,
                    NativeCard = Card
                },
                CampusCardText.Description => member with
                {
                    NativeCard = Card
                },
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };

            EncounterName = $"{updated.Family} {updated.Given}".Trim();

            return updated;
        }

        internal void SetModuleLoverFlag(int other, bool lover)
        {
            LoverProgress previous = ReadLoverProgress(other);

            _lovers[other] = previous with
            {
                Flag = (byte)(lover ? 1 : 0)
            };

            if (previous.Flag != 0 != lover)
                InvalidateActivityOpinion(other);
        }

        internal byte ModuleOpinion(int seat, int offset)
        {
            if (offset >= OpinionTimerStart)
                return (byte)((OpinionEntry(seat)?.ConcernDays ?? OpinionProgress.InitialConcernDays) >> ((offset - OpinionTimerStart) * 8));

            return ReadOpinionFlag(seat, offset);
        }

        internal void SetModuleOpinion(int seat, int offset, byte strength)
        {
            if (offset >= OpinionTimerStart)
            {
                OpinionProgress opinion = EditOpinion(seat);
                int shift = (offset - OpinionTimerStart) * 8;
                opinion.ConcernDays = (opinion.ConcernDays & ~(byte.MaxValue << shift)) | (strength << shift);
            }
            else
            {
                SetOpinionFlag(seat, offset, strength);

                if (Array.IndexOf(ActivityOpinionFields, (OpinionField)offset) >= 0)
                    InvalidateActivityOpinion(seat);
            }
        }

        private Span<byte> EditableCardFields()
        {
            if (!ReferenceEquals(_ownedCard, Card))
            {
                _ownedCard = (byte[])Card.Clone();
                Card = _ownedCard;
            }

            CardChanged = true;

            return Card.AsSpan(RosterCard.PreviewLength(Card));
        }
    }
}