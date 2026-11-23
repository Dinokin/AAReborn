using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial class AauModuleRuntime
{
    private enum ModifierStat
    {
        Virtue,
        Sociability,
        Intelligence,
        Strength,
        Club
    }

    private sealed record StatModifierFields(string Effective, string Modifiers, string Real);

    private sealed partial class AauInvocation
    {
        private const int MaximumSocialStat = 4;
        private const int MinimumGradedStat = 100;
        private const int MaximumGradedStat = 999;
        private const int StatRankWidth = 100;

        private void SetNamedStatModifier(CampusSocialState.Actor actor, CharacterAction action, string name, int amount)
        {
            ModifierStat stat = action switch
            {
                CharacterAction.ModifyVirtue => ModifierStat.Virtue,
                CharacterAction.ModifySociability => ModifierStat.Sociability,
                CharacterAction.ModifyIntelligence => ModifierStat.Intelligence,
                CharacterAction.ModifyStrength => ModifierStat.Strength,
                CharacterAction.ModifyClub => ModifierStat.Club,
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
            var fields = StatFields(stat);
            string cardKey = runtime._cards[actor.Seat].StorageKey;
            int current = ReadStat(actor, stat);
            int previous = runtime.Storage.ReadCardData(cardKey, fields.Effective, current);
            int previousAmount = runtime.Storage.ReadCardModifier(cardKey, fields.Modifiers, name);
            var ability = StatAbility(stat);
            int minimum = ability is null ? 0 : MinimumGradedStat;
            int maximum = ability is null ? MaximumSocialStat : MaximumGradedStat;
            int effective = unchecked(previous + current - Math.Clamp(previous, minimum, maximum) - previousAmount + amount);
            runtime.Storage.SetCardData(cardKey, fields.Effective, effective);
            runtime.Storage.SetCardModifier(cardKey, fields.Modifiers, name, amount);
            int clamped = Math.Clamp(effective, minimum, maximum);
            if (ability is { } graded)
            {
                actor.SetAauAbility(graded, AauAbilityField.Value, clamped);
                actor.SetAauAbility(graded, AauAbilityField.Rank, (clamped - minimum) / StatRankWidth);
            }
            else
            {
                actor.SetAauField(stat == ModifierStat.Virtue ? AauCharacterField.Virtue : AauCharacterField.Sociability, clamped);
            }
        }

        private void SetNamedTraitModifier(CampusSocialState.Actor actor, int trait, string name, int amount)
        {
            // DEVIATION: original indexes the native trait array without a bounds check; now ignores invalid indexes. Reason: no trait owns those bytes.
            if (actor.AauTraitFlag(trait) is not { } current)
                return;

            string cardKey = runtime._cards[actor.Seat].StorageKey;
            string effectiveKey = FormattableString.Invariant($"trait_{trait}");
            string modifiersKey = FormattableString.Invariant($"traitMods_{trait}");
            int effective = runtime.Storage.ReadCardData(cardKey, effectiveKey, current);
            effective = unchecked(effective + (current == 0 ? 0 : 1) - (effective > 0 ? 1 : 0));
            effective = unchecked(effective - runtime.Storage.ReadCardModifier(cardKey, modifiersKey, name) + amount);
            runtime.Storage.SetCardData(cardKey, effectiveKey, effective);
            runtime.Storage.SetCardModifier(cardKey, modifiersKey, name, amount);
            actor.SetAauTrait(trait, effective > 0);
        }

        private int ReadCharacterModifier(CharacterInteger expression, AauValue[] arguments)
        {
            int seat = arguments[0].Integer;
            if (runtime.CardActor(seat) is not { } actor)
                return 0;

            string cardKey = runtime._cards[seat].StorageKey;
            if (expression == CharacterInteger.TraitModifier)
                return runtime.Storage.ReadCardModifier(cardKey, FormattableString.Invariant($"traitMods_{arguments[1].Integer}"), arguments[2].String);
            if (expression == CharacterInteger.UnboundTrait)
                return runtime.Storage.ReadCardData(cardKey, FormattableString.Invariant($"trait_{arguments[1].Integer}"), actor.AauTraitFlag(arguments[1].Integer) ?? 0);

            ModifierStat stat = expression switch
            {
                CharacterInteger.VirtueModifier or CharacterInteger.RealVirtue => ModifierStat.Virtue,
                CharacterInteger.SociabilityModifier or CharacterInteger.RealSociability => ModifierStat.Sociability,
                CharacterInteger.IntelligenceModifier or CharacterInteger.RealIntelligence => ModifierStat.Intelligence,
                CharacterInteger.StrengthModifier or CharacterInteger.RealStrength => ModifierStat.Strength,
                CharacterInteger.ClubModifier or CharacterInteger.RealClub => ModifierStat.Club,
                _ => throw new ArgumentOutOfRangeException(nameof(expression))
            };
            var fields = StatFields(stat);

            return arguments.Length == 2 ? runtime.Storage.ReadCardModifier(cardKey, fields.Modifiers, arguments[1].String)
                : runtime.Storage.ReadCardData(cardKey, fields.Real, ReadStat(actor, stat));
        }

        private static StatModifierFields StatFields(ModifierStat stat)
        {
            // The original Real Value getters for the three abilities look up the shorter keys.
            return stat switch
            {
                ModifierStat.Virtue => new("virtue", "virtueMods", "virtue"),
                ModifierStat.Sociability => new("sociability", "sociabilityMods", "sociability"),
                ModifierStat.Intelligence => new("intelligenceValue", "intelligenceValueMods", "intelligence"),
                ModifierStat.Strength => new("strengthValue", "strengthValueMods", "strength"),
                ModifierStat.Club => new("clubValue", "clubValueMods", "club"),
                _ => throw new ArgumentOutOfRangeException(nameof(stat))
            };
        }

        private static AauAbility? StatAbility(ModifierStat stat)
        {
            return stat switch
            {
                ModifierStat.Virtue or ModifierStat.Sociability => null,
                ModifierStat.Intelligence => AauAbility.Intelligence,
                ModifierStat.Strength => AauAbility.Strength,
                ModifierStat.Club => AauAbility.Club,
                _ => throw new ArgumentOutOfRangeException(nameof(stat))
            };
        }

        private static int ReadStat(CampusSocialState.Actor actor, ModifierStat stat)
        {
            return stat switch
            {
                ModifierStat.Virtue => actor.Virtue,
                ModifierStat.Sociability => actor.Sociability,
                _ => actor.AbilityValues[(int)StatAbility(stat)!.Value]
            };
        }
    }
}
