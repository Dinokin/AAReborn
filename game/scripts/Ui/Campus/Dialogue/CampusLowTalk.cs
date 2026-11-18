using System.Text;
using Godot;

internal readonly record struct CampusSpeechLine(int SpeakerSeat, string Voice, string Suffix)
{
    internal AudioStream? Load(int variant)
    {
        global::Assets voiceAssets = Assets.Instance;
        string personalityVoiceCode = Voice;
        global::System.FormattableString variantSuffixTemplate = $"_{Suffix}{variant:D2}";
        string variantVoiceSuffix = FormattableString.Invariant(variantSuffixTemplate);

        return voiceAssets.Voice(personalityVoiceCode, variantVoiceSuffix);
    }
}

internal sealed partial class CampusLowTalk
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
    private const int ChestSizeCardOffset = 0x42f;
    private const int LargeChestMinimumExclusive = 66;
    private const int SmallChestMaximum = 33;
    private const int RepeatedSpeechRefusalThreshold = 2;
    private const int AlternateSpeechSaturdayCycleDays = 14;
    private const int FirstInterruptionRefusalAction = (int)CampusAction.ContestConversation;
    private const int RewardRefusalRangeStartAction = 80;
    private const int UnpromptedKissRefusalExemptionAction = 86;
    private const int AnnounceCheatingRefusalRangeStartAction = 89;
    private const int UnpromptedEncounterRefusalRangeEndAction = 99;
    private const int LowTalkCodePage = 932;
    private const int LowTalkColumnCount = 6;
    private const int FirstSecondaryVoicePersonality = 21;
    private const int WitnessedEncounterHistoryEvent = 7;
    private const int WitnessedSoloHistoryEvent = 8;
    private const int RecentWitnessMaximumClass = 1;
    private const int AloneOtherActorCount = 1;
    private const int MissingSpeechMap = -1;

    private enum LowTalkColumn
    {
        Action = 0,
        Role = 1,
        Response = 2,
        Conditions = 3,
        Female = 4,
        Male = 5,
    }
    private readonly record struct Row(
        string Role,
        int Response,
        string[] Conditions,
        string Female,
        string Male);

    private readonly ILookup<int, Row> _rows = ReadRows().ToLookup(
        actionRow => actionRow.ActionId,
        actionRow => actionRow.Row);

    internal IEnumerable<CampusSpeechLine> Select(CampusSocialOutcome outcome, ClassData details, CampusSocialState social)
    {
        var rows = _rows[outcome.Action];
        foreach (string role in rows.Select(
            conditionRow => conditionRow.Role).Distinct())
        {
            bool answers = role is "Psv" or "Ans";
            if (role is "Win" or "Lose")
            {
                continue;
            }

            int speaker = answers ? outcome.RecipientSeat : outcome.InitiatorSeat;
            int listener = answers ? outcome.InitiatorSeat : outcome.RecipientSeat;
            if (!details.Roster.TryGetValue(speaker, out var member) ||
                VoiceCode(member.Personality) is not { } voice ||
                role == "Ans" && outcome.Response == (int)CampusResponse.Refused && !RetainsRepeatedRefusal(outcome.Action) &&
                social.RecentAttempts(listener, speaker, outcome.Action) > RepeatedSpeechRefusalThreshold)
            {
                continue;
            }

            foreach (var conditionRow in rows)
            {
                if (conditionRow.Role != role || conditionRow.Response != AnyReactionResponse && conditionRow.Response != outcome.Response)
                {
                    continue;
                }
                // 4639B0 picks the first matching row. Leave a phase silent if an earlier row's
                // conditions cannot be evaluated, since its fallback may be the wrong line.
                var conditionMatches = conditionRow.Conditions.Select(
                    condition =>
                    {
                        string conditionToken = condition;
                        int speakerSeat = speaker;
                        int listenerSeat = listener;
                        int? subjectSeat = outcome.AboutSeat;
                        global::ClassData classData = details;
                        global::CampusSocialState socialState = social;
                        bool? studyIntentOverride = outcome.Action == (int)CampusAction.StudyAtHome ? true : null;
                        int? conversationActionId = outcome.Action;
                        bool isAnswerPhase = role == "Ans";

                        return Matches(
                            conditionToken,
                            speakerSeat,
                            listenerSeat,
                            subjectSeat,
                            classData,
                            socialState,
                            studyIntent: studyIntentOverride,
                            actionId: conversationActionId,
                            answerPhase: isAnswerPhase);
                    }).ToArray();
                if (conditionMatches.Contains(false))
                {
                    continue;
                }

                string suffix = member.Gender == FemaleSpeechGender ? conditionRow.Female : conditionRow.Male;
                if (!conditionMatches.Contains(null) && suffix.EndsWith('_') &&
                    suffix.All(
                        character => char.IsAsciiLetterOrDigit(character) || character == '_'))
                {
                    string normalizedSuffix = suffix.ToLowerInvariant();
                    yield return new(speaker, voice, normalizedSuffix);
                }

                break;
            }
        }
    }

    // Predicate names and enum order are in AA2Play 0x722628. Evaluation follows 441E60.
    internal static bool? Matches(
        string conditionToken,
        int speaker,
        int listener,
        int? about,
        ClassData details,
        CampusSocialState social,
        bool? studyIntent = null,
        int? actionId = null,
        bool answerPhase = false)
    {
        bool negated = conditionToken.StartsWith('!');
        string condition = negated ? conditionToken[1..] : conditionToken;

        int Love(int ownerSeat, int targetSeat)
        {
            return social.RelationshipLevel(ownerSeat, targetSeat, LoveSpeechAxis);
        }

        int Like(int ownerSeat, int targetSeat)
        {
            return social.RelationshipLevel(ownerSeat, targetSeat, LikeSpeechAxis);
        }

        int effectiveMoodAxis = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? ArousedSpeechMood : social.MoodAxis(speaker);
        bool? conditionMatch = condition switch
        {
            "-" => true,
            "落胆" => effectiveMoodAxis == SadSpeechMood,
            "立腹" => effectiveMoodAxis == AngrySpeechMood,
            "愛か友中以上" => Love(speaker, listener) < ModerateSpeechRelationshipBoundary || Like(speaker, listener) < ModerateSpeechRelationshipBoundary,
            "絶許" => social.HasOpinionFlag(speaker, listener, GrievanceSpeechOpinionFlag),
            "あの人嫌中以上" => about is { } seat && social.RelationshipLevel(speaker, seat, HateSpeechAxis) < ModerateSpeechRelationshipBoundary,
            "あの人相手" => about == listener,
            "あの人愛か友中以上" => about is { } seat && (Love(speaker, seat) < ModerateSpeechRelationshipBoundary || Like(speaker, seat) < ModerateSpeechRelationshipBoundary),
            "あの人愛高" => about is { } seat && Love(speaker, seat) == StrongestSpeechRelationshipLevel,
            "愛高" => Love(speaker, listener) == StrongestSpeechRelationshipLevel,
            "初キス" => !social.History(speaker, FirstKissHistoryEvent).Any(),
            "発情" => effectiveMoodAxis == ArousedSpeechMood,
            "H未経験" => social.IsEncounterInexperienced(speaker),
            "自慰を見られた" => social.HasHistorySeat(
                listener,
                WitnessedSoloHistoryEvent,
                RecentWitnessMaximumClass,
                speaker),
            "今日H済み" => social.EncounterTargetState(speaker, listener).ContactCount != 0,
            "相手にHを見られた" => social.HasHistorySeat(
                listener,
                WitnessedEncounterHistoryEvent,
                RecentWitnessMaximumClass,
                speaker),
            "相手のHを見た" => social.HasHistorySeat(
                speaker,
                WitnessedEncounterHistoryEvent,
                RecentWitnessMaximumClass,
                listener),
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
            "嫌最多" => social.IsDominantRelationship(speaker, listener, HateSpeechAxis),
            "性愛対象のみ" => social.Orientation(speaker) switch
            {
                OppositeSexOrientationFirst or OppositeSexOrientationSecond => !SameGender(),
                EitherSexOrientation => true,
                SameSexOrientationFirst or SameSexOrientationSecond => SameGender(),
                _ => false,
            },
            "浮気者" => social.HasOpinionFlag(speaker, listener, CheaterSpeechOpinionFlag),
            "愛高が他にいる" => details.Roster.Keys.Any(
                seat => seat != listener && Love(speaker, seat) == StrongestSpeechRelationshipLevel),
            "相手以外に浮気者" => social.HasOtherCheater(speaker, listener),
            "羞恥" => effectiveMoodAxis == EmbarrassedSpeechMood,
            "二人きり" => SameMapOthers().Count() == AloneOtherActorCount,
            "同マップで他にH中" => SameMapOthers().Any(
                seat => seat != listener && social.AiActivity(seat).IsEncounterActive),
            "嫌か無中以上" => social.RelationshipLevel(speaker, listener, DislikeSpeechAxis) < ModerateSpeechRelationshipBoundary ||
                social.RelationshipLevel(speaker, listener, HateSpeechAxis) < ModerateSpeechRelationshipBoundary,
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
            _ => null,
        };

        return negated ? !conditionMatch : conditionMatch;

        bool BothStudents()
        {
            return speaker != GameSession.TeacherSeat && listener != GameSession.TeacherSeat;
        }

        IEnumerable<int> SameMapOthers()
        {
            int speakerRoomId = social.AiActivity(speaker).RoomId ?? MissingSpeechMap;

            return details.Roster.Keys.Where(
                seat => seat != speaker && (social.AiActivity(seat).RoomId ?? MissingSpeechMap) == speakerRoomId);
        }

        bool SameGender()
        {
            return details.Roster[speaker].Gender == details.Roster[listener].Gender;
        }

        int ChestSize()
        {
            var card = details.Roster[speaker].NativeCard!;
            int nativePayloadOffset = RosterCard.PreviewLength(card);

            return card[nativePayloadOffset + ChestSizeCardOffset];
        }

        bool CampusTime(CampusPeriod period)
        {
            return details.Weekday != DayOfWeek.Sunday &&
                    (period is CampusPeriod.Lunch or CampusPeriod.BeforeClubs || period == CampusPeriod.BeforeClass &&
                        !(details.Weekday == DayOfWeek.Saturday && details.CycleDay % AlternateSpeechSaturdayCycleDays == 0));
        }
    }

    // Explicit 4639B0 exemptions63..66, plus the exact 4E0EE0 action set.
    private static bool RetainsRepeatedRefusal(int actionId)
    {
        return actionId is >= FirstInterruptionRefusalAction and <= (int)CampusAction.ContestEncounter or (int)CampusAction.Grumble or
        >= (int)CampusAction.Insult and <= (int)CampusAction.ForceEncounter or (int)CampusAction.FollowMe or (int)CampusAction.NeverMind or >= RewardRefusalRangeStartAction and <= (int)CampusAction.PublicSlap or UnpromptedKissRefusalExemptionAction or >= AnnounceCheatingRefusalRangeStartAction and <= UnpromptedEncounterRefusalRangeEndAction;
    }

    private readonly record struct ActionRow(int ActionId, Row Row);

    private static IEnumerable<ActionRow> ReadRows()
    {
        if (Assets.Instance.ReadMember("jg2p00_00_00", "LowTalk.lst") is not { } lowTalkTableBytes)
        {
            yield break;
        }

        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(LowTalkCodePage)!;
        string text = encoding.GetString(lowTalkTableBytes);
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            var columns = line.TrimEnd('\0').Split('\t');
            if (columns.Length < LowTalkColumnCount)
            {
                continue;
            }

            string actionField = columns[(int)LowTalkColumn.Action];
            if (!int.TryParse(actionField, out int actionId))
            {
                continue;
            }
            int responseCode = AnyReactionResponse;
            string responseField = columns[(int)LowTalkColumn.Response];
            if (responseField != "-" && !int.TryParse(responseField, out responseCode))
            {
                continue;
            }

            var conditionTokens = columns[(int)LowTalkColumn.Conditions].Split(',');
            string speechRole = columns[(int)LowTalkColumn.Role];
            string femaleVoiceSuffix = columns[(int)LowTalkColumn.Female];
            string maleVoiceSuffix = columns[(int)LowTalkColumn.Male];
            var conditionRow = new Row(
                speechRole,
                responseCode,
                conditionTokens,
                femaleVoiceSuffix,
                maleVoiceSuffix);
            yield return new(actionId, conditionRow);
        }
    }

    internal static string? VoiceCode(int personality)
    {
        if (personality is >= 0 and < FirstSecondaryVoicePersonality)
        {
            global::System.FormattableString primaryVoiceCodeTemplate = $"a{personality:D2}";

            return FormattableString.Invariant(primaryVoiceCodeTemplate);
        }

        if (personality is >= FirstSecondaryVoicePersonality and < GameSettings.BasePersonalityCount)
        {
            global::System.FormattableString secondaryVoiceCodeTemplate = $"s{personality - FirstSecondaryVoicePersonality:D2}";

            return FormattableString.Invariant(secondaryVoiceCodeTemplate);
        }

        int expansion = personality - GameSettings.BasePersonalityCount;

        return (uint)expansion < GameSettings.ExpansionVoiceIds.Length ? GameSettings.ExpansionVoiceIds[expansion] : null;
    }
}
