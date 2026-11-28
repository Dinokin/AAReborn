using AAReborn.Characters;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using Actor = AAReborn.Gameplay.Class.Social.CampusSocialState.Actor;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private const int PreferenceCount = 13;
    private const int MoodAxes = 9;
    private const int TraitCount = 39;

    static partial void AddCharacterOperations(Operations operations)
    {
        Attribute(AauActionOpcode.SetCardVirtue, AauIntegerOpcode.GetCardVirtue, CampusCardAttribute.Virtue);
        Attribute(AauActionOpcode.SetCardPersonality, AauIntegerOpcode.GetCardPersonality, CampusCardAttribute.Personality);
        Attribute(AauActionOpcode.SetCardVoicePitch, AauIntegerOpcode.GetCardVoicePitch, CampusCardAttribute.VoicePitch);
        Attribute(AauActionOpcode.SetCardClub, AauIntegerOpcode.GetCardClub, CampusCardAttribute.Club);
        Attribute(AauActionOpcode.SetCardClubValue, AauIntegerOpcode.GetCardClubValue, CampusCardAttribute.ClubScore);
        Attribute(AauActionOpcode.SetCardClubRank, AauIntegerOpcode.GetCardClubRank, CampusCardAttribute.ClubGrade);
        Attribute(AauActionOpcode.SetCardIntelligence, AauIntegerOpcode.GetCardIntelligence, CampusCardAttribute.Intelligence);
        Attribute(AauActionOpcode.SetCardIntelligenceValue, AauIntegerOpcode.GetCardIntelligenceValue, CampusCardAttribute.IntelligenceScore);
        Attribute(AauActionOpcode.SetCardIntelligenceRank, AauIntegerOpcode.GetCardIntelligenceRank, CampusCardAttribute.IntelligenceGrade);
        Attribute(AauActionOpcode.SetCardStrength, AauIntegerOpcode.GetCardStrength, CampusCardAttribute.Strength);
        Attribute(AauActionOpcode.SetCardStrengthValue, AauIntegerOpcode.GetCardStrengthValue, CampusCardAttribute.StrengthScore);
        Attribute(AauActionOpcode.SetCardStrengthRank, AauIntegerOpcode.GetCardStrengthRank, CampusCardAttribute.StrengthGrade);
        Attribute(AauActionOpcode.SetCardSociability, AauIntegerOpcode.GetCardSociability, CampusCardAttribute.Sociability);
        Attribute(AauActionOpcode.SetCardOrientation, AauIntegerOpcode.GetCardOrientation, CampusCardAttribute.Orientation);
        Attribute(AauActionOpcode.SetCardFightingStyle, AauIntegerOpcode.GetCardFightingStyle, CampusCardAttribute.FightingStyle);

        Counter(AauActionOpcode.SetCardPartnerCount, AauIntegerOpcode.GetCardPartnerCount, MemberStatusCounter.PartnerCount, -1);
        Counter(AauActionOpcode.SetCardHPartnerCount, AauIntegerOpcode.GetCardHPartnerCount, MemberStatusCounter.EncounterPartnerCount, -1);
        Counter(AauActionOpcode.SetVictoryCount, AauIntegerOpcode.GetCardVictoryCount, MemberStatusCounter.FightVictories, 0);
        Counter(AauActionOpcode.SetClassesSkipped, AauIntegerOpcode.GetCardSkipCount, MemberStatusCounter.ClassesSkipped, 0);
        Counter(AauActionOpcode.SetWinningCount, AauIntegerOpcode.GetCardWinCount, MemberStatusCounter.WinsOverOthers, 0);
        Counter(AauActionOpcode.SetRejectCount, AauIntegerOpcode.GetCardRejectCount, MemberStatusCounter.Rejections, 0);
        Counter(AauActionOpcode.SetAcademicGrade, AauIntegerOpcode.GetCardAcademicExamGrade, MemberStatusCounter.AcademicGrade, -1);
        Counter(AauActionOpcode.SetSportGrade, AauIntegerOpcode.GetCardSportsExamGrade, MemberStatusCounter.SportsGrade, -1);
        Counter(AauActionOpcode.SetClubGrade, AauIntegerOpcode.GetCardClubExamGrade, MemberStatusCounter.ClubGrade, -1);

        PairCounter(AauActionOpcode.SetCardCumStatInVagina, AauIntegerOpcode.GetCardCumStatInVagina, AauIntegerOpcode.GetCardCumStatInVaginaTotal, EncounterCounterKind.InternalFinishes);
        PairCounter(AauActionOpcode.SetCardCumStatInAnal, AauIntegerOpcode.GetCardCumStatInAnal, AauIntegerOpcode.GetCardCumStatInAnalTotal, EncounterCounterKind.AnalFinishes);
        PairCounter(AauActionOpcode.SetCardCumStatInMouth, AauIntegerOpcode.GetCardCumStatInMouth, AauIntegerOpcode.GetCardCumStatInMouthTotal, EncounterCounterKind.OralFinishes);
        PairCounter(AauActionOpcode.SetCardCumStatTotalCum, AauIntegerOpcode.GetCardCumStatTotalCum, AauIntegerOpcode.GetCardCumStatTotalCumTotal, EncounterCounterKind.WeightedFinishes);
        PairCounter(AauActionOpcode.SetCardCumStatClimaxCount, AauIntegerOpcode.GetCardCumStatClimaxCount, AauIntegerOpcode.GetCardCumStatClimaxCountTotal, EncounterCounterKind.CombinedClimaxes);
        PairCounter(AauActionOpcode.SetCardCumStatCondomsUsed, AauIntegerOpcode.GetCardCumStatCondomsUsed, AauIntegerOpcode.GetCardCumStatCondomsUsedTotal, EncounterCounterKind.ProtectionUses);
        PairCounter(AauActionOpcode.SetCardVaginalSex, AauIntegerOpcode.GetCardVaginalSex, AauIntegerOpcode.GetCardVaginalSexTotal, EncounterCounterKind.VaginalContacts);
        PairCounter(AauActionOpcode.SetCardAnalSex, AauIntegerOpcode.GetCardAnalSex, AauIntegerOpcode.GetCardAnalSexTotal, EncounterCounterKind.AnalContacts);
        PairCounter(AauActionOpcode.SetCardAllSex, AauIntegerOpcode.GetCardAllSex, AauIntegerOpcode.GetCardAllSexTotal, EncounterCounterKind.PairEncounters);
        PairCounter(AauActionOpcode.SetCardCumStatRiskyCums, AauIntegerOpcode.GetCardCumStatRiskyCums, AauIntegerOpcode.GetCardCumStatRiskyCumsTotal, EncounterCounterKind.RiskyInternalFinishes);

        TextField(AauActionOpcode.SetCardFirstName, AauStringOpcode.GetCardLastName, CampusCardText.Family);
        TextField(AauActionOpcode.SetCardSecondName, AauStringOpcode.GetCardFirstName, CampusCardText.Given);
        TextField(AauActionOpcode.SetCardDescription, AauStringOpcode.GetCardDescription, CampusCardText.Description);
        Item(AauActionOpcode.SetCardLoversItem, AauStringOpcode.GetCardLoversItem, CreatorItem.Lover);
        Item(AauActionOpcode.SetCardFriendItem, AauStringOpcode.GetCardFriendItem, CreatorItem.Friend);
        Item(AauActionOpcode.SetCardSexualItem, AauStringOpcode.GetCardSexualItem, CreatorItem.Sexual);
        Partner(AauActionOpcode.SetCardFirstHPartner, AauStringOpcode.GetCardFirstHPartner, 0);
        Partner(AauActionOpcode.SetCardFirstAnalPartner, AauStringOpcode.GetCardFirstAnalPartner, 1);
        Partner(AauActionOpcode.SetCardLatestHPartner, AauStringOpcode.GetCardLastHPartner, 2);
        // The two simultaneous-climax expressions use the single-climax function pointers in the native table.
        operations.Action(AauActionOpcode.SetCardCumStatSimClimaxCount, static (context, p) => SetPairCount(context, p, EncounterCounterKind.SharedClimaxes));
        operations.Expression(AauIntegerOpcode.ClimaxStatSimultaneous, static (context, p) => PairCount(context, p, EncounterCounterKind.CombinedClimaxes));
        operations.Expression(AauIntegerOpcode.ClimaxStatTotalSimultaneous, static (context, p) => TotalCount(context, p, EncounterCounterKind.CombinedClimaxes));
        RegisterCharacterDetails(operations);
        RegisterModifiers(operations);

        void Attribute(AauActionOpcode write, AauIntegerOpcode read, CampusCardAttribute attribute)
        {
            operations.Action(write, Write);
            operations.Expression(read, Read);

            void Write(Invocation context, AauValue[] operands)
            {
                if (GetActor(context, operands) is not { } actor)
                    return;

                int amount = NormalizeAttribute(attribute, operands[1].Integer);
                actor.SetCardAttribute(attribute, amount);
                PublishCard(context, actor);
            }

            AauValue Read(Invocation context, AauValue[] operands)
            {
                return new(GetActor(context, operands)?.ReadCardAttribute(attribute) ?? -1);
            }
        }

        void Counter(AauActionOpcode write, AauIntegerOpcode read, MemberStatusCounter counter, int missing)
        {
            operations.Action(write, Set);
            operations.Expression(read, Get);

            void Set(Invocation context, AauValue[] p)
            {
                GetActor(context, p)?.Status.SetCounter(counter, p[1].Integer);
            }

            AauValue Get(Invocation context, AauValue[] p)
            {
                return new(GetActor(context, p)?.Status.Counter(counter) ?? missing);
            }
        }

        void PairCounter(AauActionOpcode set, AauIntegerOpcode get, AauIntegerOpcode total, EncounterCounterKind kind)
        {
            operations.Action(set, (context, p) => SetPairCount(context, p, kind));
            operations.Expression(get, (context, p) => PairCount(context, p, kind));
            operations.Expression(total, (context, p) => TotalCount(context, p, kind));
        }

        void TextField(AauActionOpcode set, AauStringOpcode get, CampusCardText field)
        {
            operations.Action(set, Write);
            operations.Expression(get, Read);

            void Write(Invocation context, AauValue[] operands)
            {
                if (GetActor(context, operands) is not { } actor || context.Session._game.ModuleMemberAt(actor.Seat) is not { } member)
                    return;

                context.Session._game.PublishModuleCharacter(actor.Seat, actor.ChangeCardText(member, field, operands[1].String));
            }

            AauValue Read(Invocation context, AauValue[] operands)
            {
                return new(GetActor(context, operands) is { } actor ? RosterCard.ReadModuleText(actor.Card, field) : "");
            }
        }

        void Item(AauActionOpcode set, AauStringOpcode get, CreatorItem item)
        {
            operations.Action(set, Write);
            operations.Expression(get, Read);

            void Write(Invocation context, AauValue[] operands)
            {
                if (GetActor(context, operands) is not { } actor)
                    return;

                actor.SetItemStorageName(item, operands[1].String);
                PublishCard(context, actor);
            }

            AauValue Read(Invocation context, AauValue[] operands)
            {
                return new(GetActor(context, operands)?.ItemStorageName(item) ?? "");
            }
        }

        void Partner(AauActionOpcode set, AauStringOpcode get, int slot)
        {
            operations.Action(set, Write);
            operations.Expression(get, Read);

            void Write(Invocation context, AauValue[] operands)
            {
                GetActor(context, operands)?.Status.SetEncounterPartner(slot, NativeClassProgress.NormalizePartnerName(operands[1].String) ?? "");
            }

            AauValue Read(Invocation context, AauValue[] operands)
            {
                return new(GetActor(context, operands) is { } actor ? actor.Status.EncounterPartner(slot) ?? "" : "-");
            }
        }
    }

    private static int NormalizeAttribute(CampusCardAttribute attribute, int amount)
    {
        return attribute switch
        {
            CampusCardAttribute.Virtue => Math.Clamp(amount, 0, 4),
            CampusCardAttribute.VoicePitch or CampusCardAttribute.Orientation => amount % 5,
            CampusCardAttribute.Club => amount % 8,
            CampusCardAttribute.Intelligence or CampusCardAttribute.Strength => amount % 6,
            CampusCardAttribute.FightingStyle => amount % 3,
            _ => amount
        };
    }

    private static Actor? GetActor(Invocation context, AauValue[] operands)
    {
        return context.Session._game.Social.ActorAt(operands[0].Integer);
    }

    private static void PublishCard(Invocation context, Actor actor)
    {
        var game = context.Session._game;
        if (game.ModuleMemberAt(actor.Seat) is not { } member)
            return;

        if (ReferenceEquals(member.NativeCard, actor.Card) && member.Personality == actor.Personality && member.Club == actor.Club)
            return;

        game.PublishModuleCharacter(actor.Seat, member with { NativeCard = actor.Card, Personality = actor.Personality, Club = actor.Club });
    }

    private static void SetPairCount(Invocation context, AauValue[] operands, EncounterCounterKind kind)
    {
        int target = operands[1].Integer;
        if (context.Session._game.Social.ActorAt(target) != null)
            GetActor(context, operands)?.Status.SetEncounterCounter(kind, operands[2].Integer, target);
    }

    private static AauValue PairCount(Invocation context, AauValue[] operands, EncounterCounterKind kind)
    {
        int target = operands[1].Integer;
        return new(context.Session._game.Social.ActorAt(target) == null ? 0 : GetActor(context, operands)?.Status.EncounterCounter(kind, target) ?? 0);
    }

    private static AauValue TotalCount(Invocation context, AauValue[] operands, EncounterCounterKind kind)
    {
        if (GetActor(context, operands) is not { } actor)
            return new(0);

        int total = 0;
        for (int seat = 0; seat < GameSession.SeatCount; seat++)
        {
            if (seat != actor.Seat && context.Session._game.Social.ActorAt(seat) != null)
                total = unchecked(total + actor.Status.EncounterCounter(kind, seat));
        }

        return new(total);
    }
}
