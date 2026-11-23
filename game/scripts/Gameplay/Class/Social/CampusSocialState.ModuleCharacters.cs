using System.Buffers.Binary;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Gameplay.Class.Social;

internal enum AauAbility
{
    Intelligence = 0,
    Strength = 1,
    Club = 2
}

internal enum AauAbilityField
{
    Tier,
    Value,
    Rank
}

internal enum AauCardText
{
    Family,
    Given,
    Description
}

internal enum AauCharacterField
{
    Virtue,
    Sociability,
    Personality,
    Pitch,
    Orientation,
    Club
}

internal sealed partial class CampusSocialState
{
    private Dictionary<int, RosterMember>? _moduleRoster;
    internal event Action<int, RosterMember>? AauRosterMemberChanged;

    internal int AauClubType(byte club)
    {
        return club < _clubs.Count ? _clubs[club].Category : -1;
    }

    internal sealed partial class Actor
    {
        internal const int LoadStaminaLimit = 1000;
        private const int NativeGradeTierCount = 6;
        private const int NativeOrientationCount = 5;
        private const int NativePitchCount = 5;
        private const int MaximumVirtue = 4;
        private readonly int[] _abilityTiers;

        internal int Stamina
        {
            get; set;
        }

        internal int StaminaCapacity()
        {
            return Math.Max(0, unchecked(AbilityValues[(int)AauAbility.Intelligence] + AbilityValues[(int)AauAbility.Strength]) / 2);
        }

        internal int AauAbilityTier(AauAbility ability)
        {
            return _abilityTiers[(int)ability];
        }

        internal int AauByte(int offset)
        {
            return Card[RosterCard.PreviewLength(Card) + offset];
        }

        internal void SetAauField(AauCharacterField field, int scalar)
        {
            switch (field)
            {
                case AauCharacterField.Virtue:
                    Virtue = Math.Clamp(scalar, 0, MaximumVirtue);
                    SetAauByte(ActorVirtueOffset, (byte)Virtue);
                    break;
                case AauCharacterField.Sociability:
                    Sociability = unchecked((byte)scalar);
                    SetAauByte(ActorSociabilityOffset, (byte)Sociability);
                    break;
                case AauCharacterField.Personality:
                    Personality = unchecked((byte)scalar);
                    SetAauByte(RosterCard.NativePersonalityOffset, (byte)Personality);
                    break;
                case AauCharacterField.Pitch:
                    SetAauByte(RosterCard.NativeVoicePitchOffset, unchecked((byte)(scalar % NativePitchCount)));
                    break;
                case AauCharacterField.Orientation:
                    Orientation = unchecked((byte)(scalar % NativeOrientationCount));
                    SetAauByte(ActorOrientationOffset, (byte)Orientation);
                    break;
                case AauCharacterField.Club:
                    byte club = unchecked((byte)(scalar % (RosterCard.MaximumClub + 1)));
                    Club = Math.Min((int)club, RosterCard.MaximumClub);
                    SetAauByte(RosterCard.NativeClubOffset, club);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(field));
            }
        }

        internal void SetAauAbility(AauAbility ability, AauAbilityField field, int scalar)
        {
            int index = (int)ability;
            switch (field)
            {
                case AauAbilityField.Tier:
                    int tierOffset = ability switch
                    {
                        AauAbility.Intelligence => ActorIntelligenceTierOffset,
                        AauAbility.Strength => ActorStrengthTierOffset,
                        _ => throw new ArgumentOutOfRangeException(nameof(ability))
                    };
                    byte tier = unchecked((byte)(scalar % NativeGradeTierCount));
                    _abilityTiers[index] = tier;
                    SetAauByte(tierOffset, tier);
                    break;
                case AauAbilityField.Value:
                    int valueOffset = ability switch
                    {
                        AauAbility.Intelligence => ActorIntelligenceValueOffset,
                        AauAbility.Strength => ActorStrengthValueOffset,
                        AauAbility.Club => ActorClubValueOffset,
                        _ => throw new ArgumentOutOfRangeException(nameof(ability))
                    };
                    AbilityValues[index] = scalar;
                    byte[] updated = (byte[])Card.Clone();
                    BinaryPrimitives.WriteInt32LittleEndian(updated.AsSpan(RosterCard.PreviewLength(updated) + valueOffset), scalar);
                    Card = updated;
                    AauCardChanged = true;
                    break;
                case AauAbilityField.Rank:
                    int rankOffset = ability switch
                    {
                        AauAbility.Intelligence => ActorIntelligenceGradeOffset,
                        AauAbility.Strength => ActorStrengthGradeOffset,
                        AauAbility.Club => ActorClubGradeOffset,
                        _ => throw new ArgumentOutOfRangeException(nameof(ability))
                    };
                    byte rank = unchecked((byte)scalar);
                    Grades[index] = rank;
                    SetAauByte(rankOffset, rank);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(field));
            }
        }

        internal void SetAauTrait(int trait, bool enabled)
        {
            // DEVIATION: original only checks the upper bound; now ignores negative indexes. Reason: those indexes fall outside the native trait array.
            if ((uint)trait >= _traits.Length)
                return;

            byte flag = enabled ? (byte)1 : (byte)0;
            _traits[trait] = flag;
            SetAauByte(ActorTraitsOffset + trait, flag);
        }

        internal int? AauTraitFlag(int trait)
        {
            return (uint)trait < _traits.Length ? _traits[trait] : null;
        }

        internal void SetAauText(AauCardText field, string text)
        {
            Card = RosterCard.WriteAauText(Card, field, text);
            AauCardChanged = true;
        }

        private void SetAauByte(int offset, byte scalar)
        {
            byte[] updated = (byte[])Card.Clone();
            updated[RosterCard.PreviewLength(updated) + offset] = scalar;
            Card = updated;
            AauCardChanged = true;
        }
    }

    internal void PublishAauRosterMember(Actor actor, AauCardNames? renamed = null)
    {
        if (_moduleRoster is null || !_moduleRoster.TryGetValue(actor.Seat, out var member))
            return;

        var current = member with
        {
            NativeCard = actor.Card,
            Club = actor.Club,
            Personality = actor.Personality
        };
        if (renamed is not null)
        {
            current = current with
            {
                Family = RosterCard.AauDisplayName(renamed.Family),
                Given = RosterCard.AauDisplayName(renamed.Given)
            };
            actor.EncounterName = $"{current.Family} {current.Given}".Trim();
        }

        _moduleRoster[actor.Seat] = current;
        AauRosterMemberChanged?.Invoke(actor.Seat, current);
    }
}
