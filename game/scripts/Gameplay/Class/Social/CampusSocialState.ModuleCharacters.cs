using AAReborn.Characters;
using AAReborn.Formats.AA2U;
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

        internal int AauBodyField(OriginalCardFields.BodyField field)
        {
            return RosterCard.ReadBodyByte(Card, field);
        }

        internal int ReadAauField(AauCharacterField field)
        {
            return RosterCard.ReadCampusCharacterField(Card, field);
        }

        internal void SetAauField(AauCharacterField field, int scalar)
        {
            byte encoded;
            switch (field)
            {
                case AauCharacterField.Virtue:
                    Virtue = Math.Clamp(scalar, 0, MaximumVirtue);
                    encoded = (byte)Virtue;
                    break;
                case AauCharacterField.Sociability:
                    encoded = unchecked((byte)scalar);
                    Sociability = encoded;
                    break;
                case AauCharacterField.Personality:
                    encoded = unchecked((byte)scalar);
                    Personality = encoded;
                    break;
                case AauCharacterField.Pitch:
                    encoded = unchecked((byte)(scalar % NativePitchCount));
                    break;
                case AauCharacterField.Orientation:
                    encoded = unchecked((byte)(scalar % NativeOrientationCount));
                    Orientation = encoded;
                    break;
                case AauCharacterField.Club:
                    encoded = unchecked((byte)(scalar % (RosterCard.MaximumClub + 1)));
                    Club = Math.Min((int)encoded, RosterCard.MaximumClub);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(field));
            }

            byte[] card = (byte[])Card.Clone();
            RosterCard.WriteCampusCharacterField(card, field, encoded);
            CommitAauCard(card);
        }

        internal void SetAauAbility(AauAbility ability, AauAbilityField field, int scalar)
        {
            int encoded = field switch
            {
                AauAbilityField.Tier => unchecked((byte)(scalar % NativeGradeTierCount)),
                AauAbilityField.Value => scalar,
                AauAbilityField.Rank => unchecked((byte)scalar),
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };
            byte[] card = (byte[])Card.Clone();
            RosterCard.WriteCampusAbility(card, ability, field, encoded);
            switch (field)
            {
                case AauAbilityField.Tier:
                    _abilityTiers[(int)ability] = encoded;
                    break;
                case AauAbilityField.Value:
                    AbilityValues[(int)ability] = encoded;
                    break;
                case AauAbilityField.Rank:
                    Grades[(int)ability] = encoded;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(field));
            }
            CommitAauCard(card);
        }

        internal void SetAauTrait(int trait, bool enabled)
        {
            // DEVIATION: original only checks the upper bound; now ignores negative indexes. Reason: those indexes fall outside the native trait array.
            if ((uint)trait >= _traits.Length)
                return;

            byte flag = enabled ? (byte)1 : (byte)0;
            _traits[trait] = flag;
            byte[] card = (byte[])Card.Clone();
            RosterCard.WriteCampusTrait(card, trait, flag);
            CommitAauCard(card);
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

        private void CommitAauCard(byte[] card)
        {
            Card = card;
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
