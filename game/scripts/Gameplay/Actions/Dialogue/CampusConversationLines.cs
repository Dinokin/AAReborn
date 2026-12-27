using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal readonly record struct CampusConversationLine(string Caption, string File, int Clip, CharacterFaceExpression? Face = null)
{
    internal int CameraMode { get; init; }

    internal string? SharedCaption { get; init; }

    internal CharacterVoiceClip? Voice(int personality) => string.IsNullOrEmpty(File) ? null : new CharacterVoiceClip(personality, new CharacterVoiceAddress(File, CharacterVoiceSource.Member));
}

internal sealed record EncounterPhaseScript(CampusConversationLine[] Lines, List<string> Captions);

internal sealed partial class CampusConversationLines(ClassData details, CampusSocialState social, CampusPeriod period)
{
    private const int StudyIntentMaximumScore = 100;
    private const int ForcedOpeningRowOffset = 0x153;
    private const int FirstHeightVariantClip = 1;
    private const int LastHeightVariantClip = 28;
    private const int HeightVariantClipStride = 3;
    private const int MaximumHeightVariant = 2;
    private const int RepeatedRefusalReplyRow = 0x1bd;
    private const int RepeatedRefusalMinimumPriorAttempts = 3;
    private const int PrivateDoorAcceptedRow = 0x148;
    private const int PrivateDoorRefusalRow = 0x1be;
    private const int FemaleEncounterEndingRow = 449;
    private const int MaleEncounterEndingRow = 499;
    private static readonly Dictionary<string, ConditionTable> ConditionTables = new(StringComparer.Ordinal);
    private readonly Dictionary<int, OriginalCampusDialogue> _personalities = [];
    private ILookup<(int Action, string Role), OriginalDialogueCondition>? _conditions;
    private CampusEncounterReplyFlags _openingEncounterFlags;

    internal CampusConversationLine[] HomeContinuation(CampusSocialOutcome outcome)
    {
        const int playerInvitedRow = 187;
        const int partnerInvitedRow = 188;
        const int rewardRow = 419;
        int speaker = outcome.InitiatorSeat == details.PlayerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
        int dialogueRowIndex = outcome.Action == (int)CampusAction.LewdReward ? rewardRow : outcome.InitiatorSeat == details.PlayerSeat ? playerInvitedRow : partnerInvitedRow;

        return ReadDialogueRow(speaker, dialogueRowIndex, null);
    }

    internal CampusConversationLine[] ReadGreeting(int speakerSeat, CampusGreetingSelection selection)
    {
        var dialogueRowIndex = (int)selection.Row;

        return ReadDialogueRow(speakerSeat, dialogueRowIndex, null);
    }

    internal CampusConversationLine[] Opening(int actionId, int player, int partner, int? subject)
    {
        _openingEncounterFlags = CampusEncounterReplyFlags.None;

        if (CampusSocialState.IsForcedConversation(actionId))
        {
            int forcedOpeningRowIndex = actionId + ForcedOpeningRowOffset;

            return ReadDialogueRow(player, forcedOpeningRowIndex, subject);
        }

        return Select(actionId, "能動", player, partner, subject, opening: true);
    }

    internal CampusConversationLine[] FightResult(int speakerSeat, bool won)
    {
        string fightResultRole = won ? "勝利" : "敗北";

        return Select((int)CampusAction.Fight, fightResultRole, speakerSeat, details.PlayerSeat, null);
    }

    internal CampusConversationLine[] Interruption(int speakerSeat, int dialogueRowIndex) => ReadDialogueRow(speakerSeat, dialogueRowIndex, null);

    internal CampusConversationLine[] EncounterEnding(int speakerSeat, int encounterResultCode)
    {
        // 462210 selects the partner's authored ending row from the saved encounter result.
        int firstRow = details.Roster[speakerSeat].Gender == FemaleDialogueGender ? FemaleEncounterEndingRow : MaleEncounterEndingRow;
        int endingRowIndex = firstRow + encounterResultCode;

        return ReadDialogueRow(speakerSeat, endingRowIndex, null);
    }

    internal CampusConversationLine[] Reply(int actionId, int partner, int player, int? subject, int responseCode, int score = 0, CampusSocialOutcome? outcome = null)
    {
        if (responseCode == (int)CampusResponse.Pardon)
            return ReadDialogueRow(partner, PardonReplyRow, subject);

        // 45B360 selects the reply before recording this attempt. 462D50 honors the 4E0EE0 exemptions.
        if (responseCode == (int)CampusResponse.Refused && (CampusAction)actionId is not (CampusAction.Grumble or >= CampusAction.Insult and <= CampusAction.ForceEncounter or CampusAction.FollowMe or CampusAction.NeverMind or >= CampusAction.LewdReward and <= CampusAction.PublicSlap or CampusAction.UnpromptedKiss or >= CampusAction.AnnounceCheating and <= CampusAction.UnpromptedEncounter) && social.RecentAttempts(player, partner, actionId) >= RepeatedRefusalMinimumPriorAttempts)
            return ReadDialogueRow(partner, RepeatedRefusalReplyRow, subject);

        string replyRole = actionId == (int)CampusAction.NeverMind ? "受動" : responseCode == (int)CampusResponse.Accepted ? "Ｙｅｓ" : "Ｎｏ";
        bool studyIntent = actionId == (int)CampusAction.StudyAtHome && score < StudyIntentMaximumScore;
        CampusSocialOutcome? encounterOutcome = actionId == (int)CampusAction.InviteToEncounter && responseCode == (int)CampusResponse.Accepted ? outcome : null;

        return Select(actionId, replyRole, partner, player, subject, studyIntent, encounterOutcome);
    }

    // 460CF0 selects the follower's reply using the PC initiator marker and the action-102 response.
    internal CampusConversationLine[] SpecialDoorReply(int partner, CampusResponse response)
    {
        int row = response switch
        {
            CampusResponse.Accepted => PrivateDoorAcceptedRow,
            CampusResponse.Refused => PrivateDoorRefusalRow,
            _ => throw new ArgumentOutOfRangeException(nameof(response))
        };

        return ReadDialogueRow(partner, row, null);
    }

    private CampusConversationLine[] Select(int actionId, string role, int speaker, int listener, int? subject, bool studyIntent = false, CampusSocialOutcome? outcome = null, bool opening = false)
    {
        _conditions ??= DialogueConditions();

        foreach (OriginalDialogueCondition conditionRecord in _conditions[(actionId, role)])
        {
            int dialogueRowIndex = conditionRecord.Row;

            if (conditionRecord.Conditions.All(condition => Matches(actionId, condition, speaker, listener, subject, studyIntent)))
            {
                if (opening)
                    _openingEncounterFlags = EncounterFlags(dialogueRowIndex);

                if (outcome is not null)
                    outcome.ReplyFlags = EncounterFlags(dialogueRowIndex);

                if (actionId == (int)CampusAction.ExchangeItems)
                {
                    ExchangeParticipants exchange = opening ? new ExchangeParticipants(speaker, listener) : new ExchangeParticipants(listener, speaker);

                    return ReadDialogueRow(speaker, dialogueRowIndex, subject, exchange);
                }

                return ReadDialogueRow(speaker, dialogueRowIndex, subject);
            }
        }

        return [];
    }

    private static ILookup<(int Action, string Role), OriginalDialogueCondition> DialogueConditions(string file = "TalkCondition.lst")
    {
        byte[] source = Assets.Instance.ReadSharedMember(OriginalConversationTables.Pack, file, true) ?? Assets.Instance.ReadRegisteredMember("jg2p00_", file) ?? [];

        lock (ConditionTables)
        {
            if (ConditionTables.TryGetValue(file, out ConditionTable? cached) && source.AsSpan().SequenceEqual(cached.Source))
                return cached.Conditions;

            ILookup<(int Action, string Role), OriginalDialogueCondition> conditions = OriginalConversationTables.ReadConditions(source).ToLookup(static condition => (condition.Action, condition.Role));
            ConditionTables[file] = new ConditionTable(source, conditions);

            return conditions;
        }
    }

    private static CampusEncounterReplyFlags EncounterFlags(int dialogueRowIndex)
    {
        // 460CF0 replaces global+9C with the exact selected TalkCondition row's flag.
        return (EncounterReplyRow)dialogueRowIndex switch
        {
            EncounterReplyRow.ProtectionRequired => CampusEncounterReplyFlags.ProtectionRequired,
            EncounterReplyRow.ProtectionRejected => CampusEncounterReplyFlags.ProtectionRejected,
            EncounterReplyRow.SavedAgreement => CampusEncounterReplyFlags.SavedAgreement,
            EncounterReplyRow.ProtectionRequested => CampusEncounterReplyFlags.ProtectionRequested,
            EncounterReplyRow.UnprotectedRequested => CampusEncounterReplyFlags.UnprotectedRequested,
            EncounterReplyRow.InternalAllowed => CampusEncounterReplyFlags.InternalAllowed,
            EncounterReplyRow.WithdrawRequested => CampusEncounterReplyFlags.WithdrawRequested,
            EncounterReplyRow.Lover => CampusEncounterReplyFlags.Lover,
            EncounterReplyRow.RepeatedRefusal => CampusEncounterReplyFlags.RepeatedRefusal,
            _ => CampusEncounterReplyFlags.None
        };
    }

    private bool Matches(int actionId, string conditionToken, int speaker, int listener, int? subject, bool studyIntent)
    {
        bool negated = conditionToken.StartsWith('!');
        string condition = negated ? conditionToken[1..] : conditionToken;

        bool? knownConditionMatch = condition switch
        {
            "帰宅前" => period == CampusPeriod.Evening,
            "サボりになる" => period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs && details.Weekday != DayOfWeek.Sunday && !(period == CampusPeriod.BeforeClass && CampusSchedule.IsExamDay(details.Weekday, details.CycleDay)),
            "Y返答済み" => social.HadAcceptedAction(listener, speaker, actionId),
            // 45B360 records the listener's intent before the accepted Study at Home reply.
            "勉強のつもり" when actionId == (int)CampusAction.StudyAtHome => studyIntent,
            "Hのつもり" when actionId == (int)CampusAction.StudyAtHome => !studyIntent,
            _ => null
        };

        return knownConditionMatch.HasValue ? knownConditionMatch.Value != negated : CampusLowTalk.Matches(conditionToken, speaker, listener, subject, details, social, actionId: actionId) == true;
    }

    internal Task Prepare(int speakerSeat)
    {
        int personality = details.Roster[speakerSeat].Personality;

        return Assets.Instance.PrepareInBackground(ReadOpening, CancellationToken.None);

        CampusConversationLines ReadOpening(CancellationToken stop)
        {
            _conditions = DialogueConditions();
            ReadPersonality(personality);

            return this;
        }
    }

    private OriginalCampusDialogue ReadPersonality(int personality)
    {
        if (!_personalities.TryGetValue(personality, out OriginalCampusDialogue? table))
        {
            table = new OriginalCampusDialogue(Assets.Instance.ReadPersonalityResource(personality, PersonalityResourceKind.Conversation));
            _personalities.Add(personality, table);
        }

        return table;
    }

    private CampusConversationLine[] ReadDialogueRow(int speakerSeat, int dialogueRowIndex, int? subject, ExchangeParticipants? exchange = null)
    {
        if (ReadPersonality(details.Roster[speakerSeat].Personality).ReadRow(dialogueRowIndex) is not { } row)
            return [];

        string? exchangeCaption = exchange is { } participants ? ReadExchangeCaption(row.Captions, participants) : null;
        string? sharedCaption = exchange is null ? string.Join('\n', row.Captions) : null;
        string? subjectName = subject is { } subjectSeat ? details.Roster[subjectSeat].Family : null;

        if (sharedCaption is not null && subjectName is not null)
            sharedCaption = sharedCaption.Replace("@", subjectName, StringComparison.Ordinal);

        var lines = new CampusConversationLine[row.Lines.Length];

        for (var index = 0; index < lines.Length; index++)
        {
            OriginalDialogueLine line = row.Lines[index];
            string caption;

            if (exchangeCaption is not null)
                caption = index == 0 ? exchangeCaption : "";
            else if (line.Caption is not { } authoredCaption)
                caption = index == 0 ? "" : lines[index - 1].Caption;
            else
                caption = subjectName is null ? authoredCaption : authoredCaption.Replace("@", subjectName, StringComparison.Ordinal);

            lines[index] = new CampusConversationLine(caption, line.File, ResolveClip(line.Clip), line.Face)
            {
                CameraMode = line.CameraMode,
                SharedCaption = sharedCaption
            };
        }

        return lines;
    }

    private string ReadExchangeCaption(List<string> captions, ExchangeParticipants participants)
    {
        CampusExchangeItemNames names = social.ReadExchangeItemNames(participants.InitiatorSeat, participants.RecipientSeat);

        // 454C90 replaces the first $ and then the first #, stopping when a marker is missing or starts its line.
        if (ReplaceFirst('$', names.InitiatorItem))
            ReplaceFirst('#', names.RecipientItem);

        return string.Join('\n', captions);

        bool ReplaceFirst(char marker, string itemName)
        {
            for (var line = 0; line < captions.Count; line++)
            {
                string caption = captions[line];
                int markerIndex = caption.IndexOf(marker);

                if (markerIndex < 0)
                    continue;

                if (markerIndex == 0)
                    return false;

                captions[line] = string.Concat(caption.AsSpan(0, markerIndex), itemName.AsSpan(), caption.AsSpan(markerIndex + 1));

                return true;
            }

            return false;
        }
    }

    private int ResolveClip(int clip)
    {
        return ResolveHeightClip(clip, ReadPlayerCard);

        byte[]? ReadPlayerCard() => details.Roster[details.PlayerSeat].NativeCard;
    }

    internal static EncounterPhaseScript ReadEncounterPhaseScript(byte[]? table, int rowIndex, ClassData details)
    {
        OriginalDialogueRow script = OriginalEncounterDialogue.ReadScript(table, rowIndex);
        var lines = new CampusConversationLine[script.Lines.Length];

        for (var index = 0; index < lines.Length; index++)
        {
            OriginalDialogueLine line = script.Lines[index];

            lines[index] = new CampusConversationLine(line.Caption ?? "", line.File, ResolveHeightClip(line.Clip, ReadPlayerCard), line.Face)
            {
                CameraMode = line.CameraMode
            };
        }

        return new EncounterPhaseScript(lines, script.Captions);

        byte[]? ReadPlayerCard() => details.Roster[details.PlayerSeat].NativeCard;
    }

    private static int ResolveHeightClip(int clip, Func<byte[]?> readPlayerCard)
    {
        // 455490 chooses height variants for the ten three-clip groups at the start of the list.
        if (clip is >= FirstHeightVariantClip and <= LastHeightVariantClip && (clip - FirstHeightVariantClip) % HeightVariantClipStride == 0 && readPlayerCard() is { } card)
            return clip + Math.Min(MaximumHeightVariant, RosterCard.ReadStoredCampusHeight(card));

        return clip;
    }

    internal CampusConversationLine[] GameEnding(int speaker, int action) => Interruption(speaker, action + ForcedOpeningRowOffset);

    internal EncounterPhaseScript TeacherDismissal(GameSession session)
    {
        const int npcTeacherDismissalRow = 369;
        int seat = session.SelectTeacherDismissalTableSeat(details);

        return ReadEncounterPhaseScript(details.Roster[seat].Personality, npcTeacherDismissalRow);
    }

    private sealed record ConditionTable(byte[] Source, ILookup<(int Action, string Role), OriginalDialogueCondition> Conditions);

    private enum EncounterReplyRow
    {
        ProtectionRequired = 286,
        ProtectionRejected = 292,
        SavedAgreement = 295,
        ProtectionRequested = 296,
        UnprotectedRequested = 297,
        InternalAllowed = 298,
        WithdrawRequested = 299,
        Lover = 302,
        RepeatedRefusal = 303
    }

    private readonly record struct ExchangeParticipants(int InitiatorSeat, int RecipientSeat);
}