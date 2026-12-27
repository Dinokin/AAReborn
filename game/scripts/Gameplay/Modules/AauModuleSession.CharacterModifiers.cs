using System.Globalization;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Modules.Triggers;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private static void RegisterModifiers(Operations operations)
    {
        Register(new AttributeModifier(CampusCardAttribute.Virtue, "virtue", 0, 4), AauActionOpcode.AddVirtueMod, AauIntegerOpcode.GetCardVirtueMod, AauIntegerOpcode.GetCardEffectiveVirtue);
        Register(new AttributeModifier(CampusCardAttribute.Sociability, "sociability", 0, 4), AauActionOpcode.AddSociabilityMod, AauIntegerOpcode.GetCardSociabilityMod, AauIntegerOpcode.GetCardEffectiveSociability);

        // The native effective-score getters omit "Value" from the keys used by their setters.
        Register(new AttributeModifier(CampusCardAttribute.IntelligenceScore, "intelligenceValue", 100, 999)
        {
            Grade = CampusCardAttribute.IntelligenceGrade,
            ReadName = "intelligence"
        }, AauActionOpcode.AddIntelligenceMod, AauIntegerOpcode.GetCardIntelligenceMod, AauIntegerOpcode.GetCardEffectiveIntelligenceValue);

        Register(new AttributeModifier(CampusCardAttribute.StrengthScore, "strengthValue", 100, 999)
        {
            Grade = CampusCardAttribute.StrengthGrade,
            ReadName = "strength"
        }, AauActionOpcode.AddStrengthMod, AauIntegerOpcode.GetCardStrengthMod, AauIntegerOpcode.GetCardEffectiveStrengthValue);

        Register(new AttributeModifier(CampusCardAttribute.ClubScore, "clubValue", 100, 999)
        {
            Grade = CampusCardAttribute.ClubGrade,
            ReadName = "club"
        }, AauActionOpcode.AddClubMod, AauIntegerOpcode.GetCardClubMod, AauIntegerOpcode.GetCardEffectiveClubValue);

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
                if (GetActor(context, p) is not { } actor || !context.Session._members.TryGetValue(actor.Seat, out ModuleMember? member))
                    return;

                int current = actor.ReadCardAttribute(definition.Attribute);
                int previous = member.Modifiers.GetValueOrDefault(definition.StorageName, new AauValue(current)).Integer;
                int corrected = previous + current - Math.Clamp(previous, definition.Minimum, definition.Maximum);
                string named = ModifierKey(definition.StorageName, p[1].String);
                int total = UpdateModifier(member, new ModifierChange(definition.StorageName, named, corrected, p[2].Integer));
                int bounded = Math.Clamp(total, definition.Minimum, definition.Maximum);
                actor.SetCardAttribute(definition.Attribute, bounded);

                if (definition.Grade is { } grade)
                    actor.SetCardAttribute(grade, (bounded - definition.Minimum) / 100);

                PublishCard(context, actor);
            }

            AauValue Get(Invocation context, AauValue[] p)
            {
                string key = ModifierKey(definition.StorageName, p[1].String);

                return new AauValue(context.Session._members.GetValueOrDefault(p[0].Integer)?.Modifiers.GetValueOrDefault(key).Integer ?? 0);
            }

            AauValue Effective(Invocation context, AauValue[] p)
            {
                if (GetActor(context, p) is not { } actor || !context.Session._members.TryGetValue(actor.Seat, out ModuleMember? member))
                    return new AauValue(0);

                return member.Modifiers.GetValueOrDefault(definition.ReadName, new AauValue(actor.ReadCardAttribute(definition.Attribute)));
            }
        }
    }

    private static int UpdateModifier(ModuleMember member, ModifierChange change)
    {
        int total = change.Corrected - member.Modifiers.GetValueOrDefault(change.NamedKey).Integer + change.Contribution;
        member.Modifiers[change.NamedKey] = new AauValue(change.Contribution);
        member.Modifiers[change.TotalKey] = new AauValue(total);
        member.StorageChanged = true;

        return total;
    }

    private static void ChangeTraitModifier(Invocation context, AauValue[] p)
    {
        int trait = p[1].Integer;

        if ((uint)trait >= TraitCount || GetActor(context, p) is not { } actor || !context.Session._members.TryGetValue(actor.Seat, out ModuleMember? member))
            return;

        string totalKey = TraitKey(trait);
        int current = actor.HasTrait(trait) ? 1 : 0;
        int old = member.Modifiers.GetValueOrDefault(totalKey, new AauValue(current)).Integer;
        int corrected = old + current - Math.Clamp(old, 0, 1);
        int total = UpdateModifier(member, new ModifierChange(totalKey, ModifierKey(totalKey, p[2].String), corrected, p[3].Integer));
        actor.SetTrait(trait, total > 0);
        PublishCard(context, actor);
    }

    private static AauValue TraitModifier(Invocation context, AauValue[] p)
    {
        string key = ModifierKey(TraitKey(p[1].Integer), p[2].String);

        return new AauValue(context.Session._members.GetValueOrDefault(p[0].Integer)?.Modifiers.GetValueOrDefault(key).Integer ?? 0);
    }

    private static AauValue UnboundTrait(Invocation context, AauValue[] p)
    {
        int trait = p[1].Integer;

        if ((uint)trait >= TraitCount || GetActor(context, p) is not { } actor || !context.Session._members.TryGetValue(actor.Seat, out ModuleMember? member))
            return new AauValue(0);

        return member.Modifiers.GetValueOrDefault(TraitKey(trait), new AauValue(actor.HasTrait(trait) ? 1 : 0));
    }

    private static string TraitKey(int trait) => "trait_" + trait.ToString(CultureInfo.InvariantCulture);

    private static string ModifierKey(string stat, string name) => stat + "/" + (NeedsNarrowStorageKey(name) ? NarrowStorageKey(name) : name);

    private sealed record AttributeModifier(CampusCardAttribute Attribute, string StorageName, int Minimum, int Maximum)
    {
        internal CampusCardAttribute? Grade { get; init; }
        internal string ReadName { get; init; } = StorageName;
    }

    private readonly record struct ModifierChange(string TotalKey, string NamedKey, int Corrected, int Contribution);
}