using AAReborn.Gameplay.Class;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial class AauModuleRuntime
{
    private const int SmallChestSizeMaximum = 33;
    private const int NormalChestSizeMaximum = 66;

    private enum CharacterAction
    {
        SetVirtue = 32,
        SetTrait = 33,
        SetPersonality = 34,
        SetVoicePitch = 35,
        SetClub = 36,
        SetClubValue = 37,
        SetClubRank = 38,
        SetIntelligence = 39,
        SetIntelligenceValue = 40,
        SetIntelligenceRank = 41,
        SetStrength = 42,
        SetStrengthValue = 43,
        SetStrengthRank = 44,
        SetSociability = 45,
        SetFirstName = 46,
        SetLastName = 47,
        SetOrientation = 48,
        SetDescription = 49,
        ModifyVirtue = 114,
        ModifySociability = 115,
        ModifyStrength = 116,
        ModifyIntelligence = 117,
        ModifyClub = 118,
        ModifyTrait = 122
    }

    private enum CharacterInteger
    {
        Personality = 26,
        VoicePitch = 27,
        Club = 28,
        ClubValue = 29,
        ClubRank = 30,
        Intelligence = 31,
        Strength = 34,
        Orientation = 41,
        FindSeat = 56,
        Height = 106,
        Figure = 111,
        ChestSize = 113,
        VirtueModifier = 123,
        RealVirtue = 124,
        SociabilityModifier = 125,
        RealSociability = 126,
        IntelligenceModifier = 127,
        RealIntelligence = 128,
        StrengthModifier = 129,
        RealStrength = 130,
        ClubModifier = 131,
        RealClub = 132,
        TraitModifier = 137,
        UnboundTrait = 138
    }

    private enum CharacterString
    {
        LastName = 5,
        FirstName = 6,
        Description = 12
    }

    private enum CharacterFloat
    {
        Orientation = 12,
        LikeOrientation = 14
    }

    private static bool SupportsCharacterAction(int id)
    {
        return (CharacterAction)id is >= CharacterAction.SetVirtue and <= CharacterAction.SetDescription
            or >= CharacterAction.ModifyVirtue and <= CharacterAction.ModifyClub or CharacterAction.ModifyTrait;
    }

    private static bool SupportsCharacterExpression(AauValueType type, int id)
    {
        return type switch
        {
            AauValueType.Integer => (CharacterInteger)id is >= CharacterInteger.Personality and <= CharacterInteger.Intelligence
                or CharacterInteger.Strength or CharacterInteger.Orientation or CharacterInteger.FindSeat
                or CharacterInteger.Height or CharacterInteger.Figure or CharacterInteger.ChestSize
                or >= CharacterInteger.VirtueModifier and <= CharacterInteger.RealClub
                or CharacterInteger.TraitModifier or CharacterInteger.UnboundTrait,
            AauValueType.String => (CharacterString)id is CharacterString.LastName or CharacterString.FirstName or CharacterString.Description,
            AauValueType.Float => (CharacterFloat)id is CharacterFloat.Orientation or CharacterFloat.LikeOrientation,
            AauValueType.Invalid or AauValueType.Boolean => false,
            _ => false
        };
    }

    private sealed partial class AauInvocation
    {
        private void ExecuteCharacterAction(int id, AauValue[] arguments)
        {
            int seat = arguments[0].Integer;
            if (runtime.CardActor(seat) is not { } actor)
                return;

            AauCardNames? renamed = null;
            switch ((CharacterAction)id)
            {
                case CharacterAction.SetVirtue:
                    actor.SetAauField(AauCharacterField.Virtue, arguments[1].Integer);
                    break;
                case CharacterAction.SetTrait:
                    actor.SetAauTrait(arguments[1].Integer, arguments[2].Boolean);
                    break;
                case CharacterAction.SetPersonality:
                    actor.SetAauField(AauCharacterField.Personality, arguments[1].Integer);
                    break;
                case CharacterAction.SetVoicePitch:
                    actor.SetAauField(AauCharacterField.Pitch, arguments[1].Integer);
                    break;
                case CharacterAction.SetClub:
                    actor.SetAauField(AauCharacterField.Club, arguments[1].Integer);
                    break;
                case CharacterAction.SetClubValue:
                    actor.SetAauAbility(AauAbility.Club, AauAbilityField.Value, arguments[1].Integer);
                    break;
                case CharacterAction.SetClubRank:
                    actor.SetAauAbility(AauAbility.Club, AauAbilityField.Rank, arguments[1].Integer);
                    break;
                case CharacterAction.SetIntelligence:
                    actor.SetAauAbility(AauAbility.Intelligence, AauAbilityField.Tier, arguments[1].Integer);
                    break;
                case CharacterAction.SetIntelligenceValue:
                    actor.SetAauAbility(AauAbility.Intelligence, AauAbilityField.Value, arguments[1].Integer);
                    break;
                case CharacterAction.SetIntelligenceRank:
                    actor.SetAauAbility(AauAbility.Intelligence, AauAbilityField.Rank, arguments[1].Integer);
                    break;
                case CharacterAction.SetStrength:
                    actor.SetAauAbility(AauAbility.Strength, AauAbilityField.Tier, arguments[1].Integer);
                    break;
                case CharacterAction.SetStrengthValue:
                    actor.SetAauAbility(AauAbility.Strength, AauAbilityField.Value, arguments[1].Integer);
                    break;
                case CharacterAction.SetStrengthRank:
                    actor.SetAauAbility(AauAbility.Strength, AauAbilityField.Rank, arguments[1].Integer);
                    break;
                case CharacterAction.SetSociability:
                    actor.SetAauField(AauCharacterField.Sociability, arguments[1].Integer);
                    break;
                case CharacterAction.SetFirstName:
                case CharacterAction.SetLastName:
                    // The native setters write the opposite buffers from their corresponding getters.
                    actor.SetAauText((CharacterAction)id == CharacterAction.SetFirstName ? AauCardText.Family : AauCardText.Given, arguments[1].String);
                    renamed = RosterCard.AauNames(actor.Card);
                    runtime._cards[seat].Rename(renamed);
                    break;
                case CharacterAction.SetOrientation:
                    actor.SetAauField(AauCharacterField.Orientation, arguments[1].Integer);
                    break;
                case CharacterAction.SetDescription:
                    actor.SetAauText(AauCardText.Description, arguments[1].String);
                    break;
                case CharacterAction.ModifyVirtue:
                case CharacterAction.ModifySociability:
                case CharacterAction.ModifyIntelligence:
                case CharacterAction.ModifyStrength:
                case CharacterAction.ModifyClub:
                    SetNamedStatModifier(actor, (CharacterAction)id, arguments[1].String, arguments[2].Integer);
                    break;
                case CharacterAction.ModifyTrait:
                    SetNamedTraitModifier(actor, arguments[1].Integer, arguments[2].String, arguments[3].Integer);
                    break;
                default:
                    throw new InvalidDataException($"AA2U character action {id} was not bound.");
            }
            runtime.Social!.PublishAauRosterMember(actor, renamed);
        }

        private AauValue EvaluateCharacterExpression(AauValueType type, int id, AauValue[] arguments)
        {
            return type switch
            {
                AauValueType.Integer when (CharacterInteger)id == CharacterInteger.FindSeat => new(FindSeat(arguments[0].String)),
                AauValueType.Integer when (CharacterInteger)id is >= CharacterInteger.VirtueModifier and <= CharacterInteger.RealClub
                    or CharacterInteger.TraitModifier or CharacterInteger.UnboundTrait => new(ReadCharacterModifier((CharacterInteger)id, arguments)),
                AauValueType.Integer => new(ReadCharacterInteger((CharacterInteger)id, arguments[0].Integer)),
                AauValueType.String => new(ReadCharacterString((CharacterString)id, arguments[0].Integer)),
                AauValueType.Float => new(ReadOrientationMultiplier((CharacterFloat)id, arguments[0].Integer, arguments[1].Integer)),
                _ => throw new InvalidDataException($"AA2U character expression {type}/{id} was not bound.")
            };
        }

        private int FindSeat(string name)
        {
            string narrow = AauClassStorage.Narrow(name);
            for (int seat = 0; seat < ClassData.SeatCount; seat++)
                if (runtime._cards.TryGetValue(seat, out var candidate) && $"{candidate.Names.Family} {candidate.Names.Given}" == narrow)
                    return seat;

            return MissingSeat;
        }

        private int ReadCharacterInteger(CharacterInteger expression, int seat)
        {
            if (runtime.CardActor(seat) is not { } actor)
                return MissingCardAttribute;

            return expression switch
            {
                CharacterInteger.Personality => actor.ReadAauField(AauCharacterField.Personality),
                CharacterInteger.VoicePitch => actor.ReadAauField(AauCharacterField.Pitch),
                CharacterInteger.Club => actor.ReadAauField(AauCharacterField.Club),
                CharacterInteger.ClubValue => actor.AbilityValues[(int)AauAbility.Club],
                CharacterInteger.ClubRank => actor.Grades[(int)AauAbility.Club],
                CharacterInteger.Intelligence => actor.AauAbilityTier(AauAbility.Intelligence),
                CharacterInteger.Strength => actor.AauAbilityTier(AauAbility.Strength),
                CharacterInteger.Orientation => actor.Orientation,
                CharacterInteger.Height => BodyField(OriginalCardFields.BodyField.Height),
                CharacterInteger.Figure => BodyField(OriginalCardFields.BodyField.Figure),
                CharacterInteger.ChestSize => BodyField(OriginalCardFields.BodyField.ChestSize) switch
                {
                    <= SmallChestSizeMaximum => 0,
                    <= NormalChestSizeMaximum => 1,
                    _ => 2
                },
                _ => throw new ArgumentOutOfRangeException(nameof(expression))
            };

            int BodyField(OriginalCardFields.BodyField field)
            {
                return runtime._appearanceCards[seat].StyleBodyByte(field) ?? actor.AauBodyField(field);
            }
        }

        private string ReadCharacterString(CharacterString expression, int seat)
        {
            if (!runtime._cards.TryGetValue(seat, out var member))
                return "";

            string narrow = expression switch
            {
                CharacterString.LastName => member.Names.Family,
                CharacterString.FirstName => member.Names.Given,
                CharacterString.Description => runtime.CardActor(seat) is { } actor ? RosterCard.AauDescription(actor.Card) : "",
                _ => throw new ArgumentOutOfRangeException(nameof(expression))
            };

            return AauClassStorage.Widen(narrow);
        }

        private float ReadOrientationMultiplier(CharacterFloat expression, int from, int towards)
        {
            if (runtime.CardActor(from) is not { } owner || runtime.CardActor(towards) is not { } target)
                return 0f;

            const int eitherGender = 2;
            bool sameGender = (owner.Gender == target.Gender) != (expression == CharacterFloat.LikeOrientation);
            if (sameGender)
                return owner.Orientation switch
                {
                    >= eitherGender => 1f,
                    0 => 0f,
                    _ => 0.5f
                };

            return owner.Orientation switch
            {
                <= eitherGender => 1f,
                4 => 0f,
                _ => 0.5f
            };
        }
    }
}
