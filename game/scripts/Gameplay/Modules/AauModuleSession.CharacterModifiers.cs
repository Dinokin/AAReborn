using System.Globalization;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Class.Social;
using Actor = AAReborn.Gameplay.Class.Social.CampusSocialState.Actor;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private sealed record AttributeModifier(CampusCardAttribute Attribute, string StorageName, int Minimum, int Maximum)
    {
        internal CampusCardAttribute? Grade { get; init; }
        internal string ReadName { get; init; } = StorageName;
    }

    private static void RegisterModifiers(Operations operations)
    {
        Register(new(CampusCardAttribute.Virtue, "virtue", 0, 4), AauActionOpcode.AddVirtueMod, AauIntegerOpcode.GetCardVirtueMod, AauIntegerOpcode.GetCardEffectiveVirtue);
        Register(new(CampusCardAttribute.Sociability, "sociability", 0, 4), AauActionOpcode.AddSociabilityMod, AauIntegerOpcode.GetCardSociabilityMod, AauIntegerOpcode.GetCardEffectiveSociability);
        // The native effective-score getters omit "Value" from the keys used by their setters.
        Register(new(CampusCardAttribute.IntelligenceScore, "intelligenceValue", 100, 999) { Grade = CampusCardAttribute.IntelligenceGrade, ReadName = "intelligence" }, AauActionOpcode.AddIntelligenceMod, AauIntegerOpcode.GetCardIntelligenceMod, AauIntegerOpcode.GetCardEffectiveIntelligenceValue);
        Register(new(CampusCardAttribute.StrengthScore, "strengthValue", 100, 999) { Grade = CampusCardAttribute.StrengthGrade, ReadName = "strength" }, AauActionOpcode.AddStrengthMod, AauIntegerOpcode.GetCardStrengthMod, AauIntegerOpcode.GetCardEffectiveStrengthValue);
        Register(new(CampusCardAttribute.ClubScore, "clubValue", 100, 999) { Grade = CampusCardAttribute.ClubGrade, ReadName = "club" }, AauActionOpcode.AddClubMod, AauIntegerOpcode.GetCardClubMod, AauIntegerOpcode.GetCardEffectiveClubValue);
        operations.Action(AauActionOpcode.AddTraitMod, ChangeTraitModifier);
        operations.Expression(AauIntegerOpcode.GetCardTraitMod, TraitModifier);
        operations.Expression(AauIntegerOpcode.GetCardUnboundTrait, UnboundTrait);

        void Register(AttributeModifier definition, AauActionOpcode set, AauIntegerOpcode get, AauIntegerOpcode effective)
        {
            operations.Action(set, Set);
            operations.Expression(get, Get);
            operations.Expression(effective, Effective);

            void Set(Invocation context, AauValue[] p)
            {
                if (GetActor(context, p) is not { } actor || !context.Session._members.TryGetValue(actor.Seat, out var member))
                    return;

                int current = actor.ReadCardAttribute(definition.Attribute);
                int previous = member.Modifiers.GetValueOrDefault(definition.StorageName, new(current)).Integer;
                int corrected = previous + current - Math.Clamp(previous, definition.Minimum, definition.Maximum);
                string named = ModifierKey(definition.StorageName, p[1].String);
                int total = UpdateModifier(member, new(definition.StorageName, named, corrected, p[2].Integer));
                int bounded = Math.Clamp(total, definition.Minimum, definition.Maximum);
                actor.SetCardAttribute(definition.Attribute, bounded);
                if (definition.Grade is { } grade)
                    actor.SetCardAttribute(grade, (bounded - definition.Minimum) / 100);

                PublishCard(context, actor);
            }

            AauValue Get(Invocation context, AauValue[] p)
            {
                string key = ModifierKey(definition.StorageName, p[1].String);
                return new(context.Session._members.GetValueOrDefault(p[0].Integer)?.Modifiers.GetValueOrDefault(key).Integer ?? 0);
            }

            AauValue Effective(Invocation context, AauValue[] p)
            {
                if (GetActor(context, p) is not { } actor || !context.Session._members.TryGetValue(actor.Seat, out var member))
                    return new(0);

                return member.Modifiers.GetValueOrDefault(definition.ReadName, new(actor.ReadCardAttribute(definition.Attribute)));
            }
        }
    }

    private readonly record struct ModifierChange(string TotalKey, string NamedKey, int Corrected, int Contribution);

    private static int UpdateModifier(ModuleMember member, ModifierChange change)
    {
        int total = change.Corrected - member.Modifiers.GetValueOrDefault(change.NamedKey).Integer + change.Contribution;
        member.Modifiers[change.NamedKey] = new(change.Contribution);
        member.Modifiers[change.TotalKey] = new(total);
        member.StorageChanged = true;

        return total;
    }

    private static void ChangeTraitModifier(Invocation context, AauValue[] p)
    {
        int trait = p[1].Integer;
        if ((uint)trait >= TraitCount || GetActor(context, p) is not { } actor || !context.Session._members.TryGetValue(actor.Seat, out var member))
            return;

        string totalKey = TraitKey(trait);
        int current = actor.HasTrait(trait) ? 1 : 0;
        int old = member.Modifiers.GetValueOrDefault(totalKey, new(current)).Integer;
        int corrected = old + current - Math.Clamp(old, 0, 1);
        int total = UpdateModifier(member, new(totalKey, ModifierKey(totalKey, p[2].String), corrected, p[3].Integer));
        actor.SetTrait(trait, total > 0);
        PublishCard(context, actor);
    }

    private static AauValue TraitModifier(Invocation context, AauValue[] p)
    {
        string key = ModifierKey(TraitKey(p[1].Integer), p[2].String);
        return new(context.Session._members.GetValueOrDefault(p[0].Integer)?.Modifiers.GetValueOrDefault(key).Integer ?? 0);
    }

    private static AauValue UnboundTrait(Invocation context, AauValue[] p)
    {
        int trait = p[1].Integer;
        if ((uint)trait >= TraitCount || GetActor(context, p) is not { } actor || !context.Session._members.TryGetValue(actor.Seat, out var member))
            return new(0);

        return member.Modifiers.GetValueOrDefault(TraitKey(trait), new(actor.HasTrait(trait) ? 1 : 0));
    }

    private static string TraitKey(int trait)
    {
        return "trait_" + trait.ToString(CultureInfo.InvariantCulture);
    }

    private static string ModifierKey(string stat, string name)
    {
        // AAU narrows each UTF-16 code unit to a byte for its JSON object key.
        return stat + "/" + string.Create(name.Length, name, Narrow);

        static void Narrow(Span<char> destination, string source)
        {
            for (int index = 0; index < source.Length; index++)
                destination[index] = (char)(byte)source[index];
        }
    }
}
