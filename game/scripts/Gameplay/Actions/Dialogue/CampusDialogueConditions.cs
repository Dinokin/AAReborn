using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal static class CampusDialogueConditions
{
    private const int LoveSpeechAxis = 0;
    private const int LikeSpeechAxis = 1;
    private const int DislikeSpeechAxis = 2;
    private const int HateSpeechAxis = 3;
    private const int StrongestSpeechRelationshipLevel = 0;
    private const int ModerateSpeechRelationshipBoundary = 2;
    private const int GrievanceSpeechOpinionFlag = 6;
    private const int CheaterSpeechOpinionFlag = 7;
    private const int FirstKissHistoryEvent = 4;
    private const int EmbarrassedSpeechMood = 1;
    private const int AngrySpeechMood = 3;
    private const int SadSpeechMood = 4;
    private const int ArousedSpeechMood = 6;
    private const int IntelligenceSpeechAbility = 0;
    private const int GroupLunchCompletionAction = 56;
    private const uint AnswerPhaseAcceptances = 2;
    private const uint OtherPhaseAcceptances = 1;
    private const int DarkHeartSpeechTrait = 33;
    private const int OppositeSexOrientationFirst = 0;
    private const int OppositeSexOrientationSecond = 1;
    private const int EitherSexOrientation = 2;
    private const int SameSexOrientationFirst = 3;
    private const int SameSexOrientationSecond = 4;
    private const int NormalSpeechVirtue = 2;
    private const int SafeSpeechCyclePhase = 1;
    private const int DangerousSpeechCyclePhase = 2;
    private const int MaleSpeechGender = 0;
    private const int LargeChestMinimumExclusive = 66;
    private const int SmallChestMaximum = 33;
    private const int WitnessedEncounterHistoryEvent = 7;
    private const int WitnessedSoloHistoryEvent = 8;
    private const int RecentWitnessMaximumClass = 1;
    private const int AloneOtherActorCount = 1;
    private const int MissingSpeechMap = -1;
    internal const int FemaleSpeechGender = 1;
    internal const int RepeatedRefusalMinimumPriorAttempts = 3;

    internal static bool RetainsRepeatedRefusal(int actionId) => (CampusAction)actionId is CampusAction.Grumble or >= CampusAction.Insult and <= CampusAction.ForceEncounter or CampusAction.FollowMe or CampusAction.NeverMind or >= CampusAction.LewdReward and <= CampusAction.PublicSlap or CampusAction.UnpromptedKiss or >= CampusAction.AnnounceCheating and <= CampusAction.UnpromptedEncounter;

    // Predicate names and enum order are in AA2Play 0x722628. Evaluation follows 441E60.
    internal static bool? Matches(string conditionToken, int speaker, int listener, int? about, ClassData details, CampusSocialState social, bool? studyIntent = null, int? actionId = null, bool answerPhase = false)
    {
        bool negated = conditionToken.StartsWith('!');
        ReadOnlySpan<char> condition = conditionToken.AsSpan(negated ? 1 : 0);

        int Love(int ownerSeat, int targetSeat) => social.RelationshipLevel(ownerSeat, targetSeat, LoveSpeechAxis);

        int Like(int ownerSeat, int targetSeat) => social.RelationshipLevel(ownerSeat, targetSeat, LikeSpeechAxis);

        bool? conditionMatch = condition switch
        {
            "-" => true,
            "落胆" => EffectiveMoodAxis() == SadSpeechMood,
            "立腹" => EffectiveMoodAxis() == AngrySpeechMood,
            "愛か友中以上" => Love(speaker, listener) < ModerateSpeechRelationshipBoundary || Like(speaker, listener) < ModerateSpeechRelationshipBoundary,
            "絶許" => social.HasOpinionFlag(speaker, listener, GrievanceSpeechOpinionFlag),
            "あの人嫌中以上" => about is { } seat && social.RelationshipLevel(speaker, seat, HateSpeechAxis) < ModerateSpeechRelationshipBoundary,
            "あの人相手" => about == listener,
            "あの人愛か友中以上" => about is { } seat && (Love(speaker, seat) < ModerateSpeechRelationshipBoundary || Like(speaker, seat) < ModerateSpeechRelationshipBoundary),
            "あの人愛高" => about is { } seat && Love(speaker, seat) == StrongestSpeechRelationshipLevel,
            "愛高" => Love(speaker, listener) == StrongestSpeechRelationshipLevel,
            "初キス" => !social.History(speaker, FirstKissHistoryEvent).Any(),
            "発情" => EffectiveMoodAxis() == ArousedSpeechMood,
            "H未経験" => social.IsEncounterInexperienced(speaker),
            "相手H未経験" => social.IsEncounterInexperienced(listener),
            "自慰を見られた" => social.HasHistorySeat(listener, WitnessedSoloHistoryEvent, RecentWitnessMaximumClass, speaker),
            "今日H済み" => social.EncounterTargetState(speaker, listener).ContactCount != 0,
            "相手にHを見られた" => social.HasHistorySeat(listener, WitnessedEncounterHistoryEvent, RecentWitnessMaximumClass, speaker),
            "相手のHを見た" => social.HasHistorySeat(speaker, WitnessedEncounterHistoryEvent, RecentWitnessMaximumClass, listener),
            "やられたことがある" => social.HasPriorReceivingRoute(listener, speaker),
            "ご褒美H達成済み" => social.EncounterTargetState(speaker, listener).AgreementTo is > 0,
            "アナル嗜好" => social.HasEncounterPreference(speaker, CreatorPreference.AnalPlay),
            "H済み相手" => social.EncounterTargetState(speaker, listener).PairCount != 0,
            "やられてた" => social.AiActivity(speaker).ForcedEncounterRecipient,
            // 441E60:00442772 compares ordinal36 then jumps directly to false.
            "オートPC" => false,
            "愛中以上" => Love(speaker, listener) < ModerateSpeechRelationshipBoundary,
            "友高" => Like(speaker, listener) == StrongestSpeechRelationshipLevel,
            "生徒→先生" => listener == GameSession.TeacherSeat,
            "先生→生徒" => speaker == GameSession.TeacherSeat,
            "生徒同士知力高" => BothStudents() && social.OrdinaryAbilityValue(speaker, IntelligenceSpeechAbility) > social.OrdinaryAbilityValue(listener, IntelligenceSpeechAbility),
            "生徒同士知力低" => BothStudents() && social.OrdinaryAbilityValue(speaker, IntelligenceSpeechAbility) <= social.OrdinaryAbilityValue(listener, IntelligenceSpeechAbility),
            "同部活" => details.Roster[speaker].Club == details.Roster[listener].Club,
            "勉強のつもり" => studyIntent,
            "Hのつもり" => !studyIntent,
            "恋人" => social.HasLover(speaker, listener),
            "食事済み" => social.HasGroupCompletion(speaker, GroupLunchCompletionAction),
            "サボりになる" => social.SchoolDay is { } day ? CampusTime(day.Period) : null,
            "Y返答済み" => actionId is { } conversationActionId ? social.DailyConversation(listener, speaker, conversationActionId).Acceptances >= (answerPhase ? AnswerPhaseAcceptances : OtherPhaseAcceptances) : null,
            "N返答済み" => actionId is { } conversationActionId ? social.DailyConversation(listener, speaker, conversationActionId).Refusals != 0 : null,
            "他の恋人がいる" => social.HasOtherLover(speaker, listener),
            "デート約束" => social.HasDatePromise(speaker, listener),
            "デート先約" => social.HasDatePromiseOnlyWithOthers(speaker, listener),
            "相手に恋人有り" => !social.HasLover(listener, speaker) && social.HasOtherLover(listener, speaker),
            "相手が元恋人" => social.IsFormerLover(speaker, listener),
            "心の闇" => social.HasTrait(speaker, DarkHeartSpeechTrait),
            "どちらかが先生" => !BothStudents(),
            "愛がない" => social.RelationshipCount(speaker, listener, LoveSpeechAxis) == 0,
            "愛>友" => social.RelationshipCount(speaker, listener, LoveSpeechAxis) > social.RelationshipCount(speaker, listener, LikeSpeechAxis),
            "異性同士" => !SameGender(),
            "同性同士" => SameGender(),
            "嫌最多" => social.HateDominates(speaker, listener),
            "性愛対象のみ" => social.Orientation(speaker) switch
            {
                OppositeSexOrientationFirst or OppositeSexOrientationSecond => !SameGender(),
                EitherSexOrientation => true,
                SameSexOrientationFirst or SameSexOrientationSecond => SameGender(),
                _ => false
            },
            "浮気者" => social.HasOpinionFlag(speaker, listener, CheaterSpeechOpinionFlag),
            "愛高が他にいる" => LovesSomeoneElse(),
            "相手以外に浮気者" => social.HasOtherCheater(speaker, listener),
            "羞恥" => EffectiveMoodAxis() == EmbarrassedSpeechMood,
            "二人きり" => AloneWithOneOther(),
            "同マップで他にH中" => AnotherEncounterInRoom(),
            "嫌か無中以上" => social.RelationshipLevel(speaker, listener, DislikeSpeechAxis) < ModerateSpeechRelationshipBoundary || social.RelationshipLevel(speaker, listener, HateSpeechAxis) < ModerateSpeechRelationshipBoundary,
            "あの人自分" => about == speaker,
            "相手があの人を好き" => about is { } seat && Love(listener, seat) == StrongestSpeechRelationshipLevel,
            "女" => details.Roster[speaker].Gender == FemaleSpeechGender,
            "男" => details.Roster[speaker].Gender == MaleSpeechGender,
            "相手女" => details.Roster[listener].Gender == FemaleSpeechGender,
            "相手男" => details.Roster[listener].Gender == MaleSpeechGender,
            // Native medium also admits large sizes; the ordered rows give the large reply priority.
            "胸大" => ChestSize() > LargeChestMinimumExclusive,
            "胸中" => ChestSize() > SmallChestMaximum,
            "胸小" => ChestSize() <= SmallChestMaximum,
            "貞操高め以上" => social.Virtue(speaker) > NormalSpeechVirtue,
            "貞操低め以下" => social.Virtue(speaker) < NormalSpeechVirtue,
            "貞操普通以上" => social.Virtue(speaker) >= NormalSpeechVirtue,
            "安全日" => social.CycleRisk(speaker, details.CycleDay) == SafeSpeechCyclePhase,
            "危険日" => social.CycleRisk(speaker, details.CycleDay) == DangerousSpeechCyclePhase,
            "強制生" => CampusSocialRules.AdditionalFlag("force_condom_enabled") && !CampusSocialRules.AdditionalFlag("force_condom"),
            "強制ゴム" => CampusSocialRules.AdditionalFlag("force_condom_enabled") && CampusSocialRules.AdditionalFlag("force_condom"),
            "帰宅前" => social.SchoolDay is { } day ? day.Period == CampusPeriod.Evening : null,
            _ => null
        };

        return negated ? !conditionMatch : conditionMatch;

        int EffectiveMoodAxis() => CampusSocialRules.AdditionalFlag("everyone_in_mood") ? ArousedSpeechMood : social.MoodAxis(speaker);

        bool BothStudents() => speaker != GameSession.TeacherSeat && listener != GameSession.TeacherSeat;

        bool LovesSomeoneElse()
        {
            foreach (int seat in details.Roster.Keys)
            {
                if (seat != listener && Love(speaker, seat) == StrongestSpeechRelationshipLevel)
                    return true;
            }

            return false;
        }

        bool AloneWithOneOther()
        {
            int speakerRoomId = social.AiActivity(speaker).RoomId ?? MissingSpeechMap;
            var others = 0;

            foreach (int seat in details.Roster.Keys)
            {
                if (seat == speaker || (social.AiActivity(seat).RoomId ?? MissingSpeechMap) != speakerRoomId)
                    continue;

                others++;

                if (others > AloneOtherActorCount)
                    return false;
            }

            return others == AloneOtherActorCount;
        }

        bool AnotherEncounterInRoom()
        {
            int speakerRoomId = social.AiActivity(speaker).RoomId ?? MissingSpeechMap;

            foreach (int seat in details.Roster.Keys)
            {
                if (seat == speaker || seat == listener)
                    continue;

                CampusAiActivity activity = social.AiActivity(seat);

                if ((activity.RoomId ?? MissingSpeechMap) == speakerRoomId && activity.IsEncounterActive)
                    return true;
            }

            return false;
        }

        bool SameGender() => details.Roster[speaker].Gender == details.Roster[listener].Gender;

        int ChestSize() => RosterCard.ReadCampusChestSize(details.Roster[speaker].NativeCard!);

        bool CampusTime(CampusPeriod period) => details.Weekday != DayOfWeek.Sunday && (period is CampusPeriod.Lunch or CampusPeriod.BeforeClubs || (period == CampusPeriod.BeforeClass && !CampusSchedule.IsExamDay(details.Weekday, details.CycleDay)));
    }
}