using System.Text;
using Godot;

internal readonly record struct CampusConversationLine(
    string Caption,
    string File,
    int Clip,
    CharacterFaceExpression? Face = null)
{
    private const int WaveExtensionLength = 4;
    internal int CameraMode
    {
        get; init;
    }

    internal AudioStream? LoadVoice(int personality)
    {
        var personalityVoiceCode = CampusLowTalk.VoiceCode(personality);

        if (personalityVoiceCode is null || File is null)
        {
            return null;
        }
        string prefix = personalityVoiceCode + "_";
        if (!File.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !File.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var assets = Assets.Instance;
        string suffix = File[personalityVoiceCode.Length..^WaveExtensionLength];

        return assets.Voice(personalityVoiceCode, suffix);
    }
}

internal sealed partial class CampusConversationLines(ClassData details, CampusSocialState social, CampusPeriod period)
{
    private const string Pack = "jg2p00_00_00";
    private const int LineColumns = 18;
    private const int DialogueCodePage = 932;
    private const int StudyIntentMaximumScore = 100;
    private const int ForcedOpeningRowOffset = 0x153;
    private const int AlternateSaturdayCycleDays = 14;
    private const int DialogueInitialLineCapacity = 3;
    private const float FaceCoordinateMaximum = 9;
    private const float MouthWidthMaximum = 1.2f;
    private const float MouthWidthMinimum = 0.8f;
    private const float DialogueBlushScale = 0.1f;
    private const int FirstHeightVariantClip = 1;
    private const int LastHeightVariantClip = 28;
    private const int HeightVariantClipStride = 3;
    private const int MaximumHeightVariant = 2;
    private const int NativeHeightOffset = 0x42a;
    private const int PrivateDoorRefusalRow = 0x1be;
    private const int ConditionColumnCount = 4;
    private const int FemaleEncounterEndingRow = 449;
    private const int MaleEncounterEndingRow = 499;

    private enum ConditionColumn
    {
        Action = 0,
        Role = 1,
        Conditions = 2,
        Row = 3,
    }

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
        RepeatedRefusal = 303,
    }
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(DialogueCodePage)!;
    private readonly string[][] _conditions = Rows("TalkCondition.lst");
    private readonly Dictionary<int, string[][]> _personalities = [];
    private CampusEncounterReplyFlags _openingEncounterFlags;

    internal CampusConversationLine[] HomeContinuation(CampusSocialOutcome outcome)
    {
        const int playerInvitedRow = 187;
        const int partnerInvitedRow = 188;
        const int rewardRow = 419;
        int speaker = outcome.InitiatorSeat == details.PlayerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
        int dialogueRowIndex = outcome.Action == (int)CampusAction.LewdReward
            ? rewardRow : outcome.InitiatorSeat == details.PlayerSeat ? playerInvitedRow : partnerInvitedRow;

        return Read(speaker, dialogueRowIndex, null);
    }

    internal CampusConversationLine[] Greeting(int speakerSeat)
    {
        var greetingContext = new CampusGreetingContext(0, [], []);
        var selection = social.SelectGreeting(
            speakerSeat,
            details.PlayerSeat,
            details,
            period,
            greetingContext);

        return ReadGreeting(speakerSeat, selection);
    }

    internal CampusConversationLine[] ReadGreeting(int speakerSeat, CampusGreetingSelection selection)
    {
        int dialogueRowIndex = (int)selection.Row;

        return Read(speakerSeat, dialogueRowIndex, null);
    }

    internal CampusConversationLine[] Opening(
        int actionId,
        int player,
        int partner,
        int? subject)
    {
        _openingEncounterFlags = CampusEncounterReplyFlags.None;
        if (CampusSocialState.IsForcedConversation(actionId))
        {
            int forcedOpeningRowIndex = actionId + ForcedOpeningRowOffset;

            return Read(player, forcedOpeningRowIndex, subject);
        }

        return Select(
            actionId,
            "能動",
            player,
            partner,
            subject,
            opening: true);
    }

    internal CampusConversationLine[] FightResult(int speakerSeat, bool won)
    {
        string fightResultRole = won ? "勝利" : "敗北";

        return Select(
            (int)CampusAction.Fight,
            fightResultRole,
            speakerSeat,
            details.PlayerSeat,
            null);
    }

    internal CampusConversationLine[] Interruption(int speakerSeat, int dialogueRowIndex)
    {
        return Read(speakerSeat, dialogueRowIndex, null);
    }

    internal CampusConversationLine[] EncounterEnding(int speakerSeat, int encounterResultCode)
    {
        // 462210 selects the partner's authored ending row from the saved encounter result.
        int firstRow = details.Roster[speakerSeat].Gender == FemaleDialogueGender ? FemaleEncounterEndingRow : MaleEncounterEndingRow;
        int endingRowIndex = firstRow + encounterResultCode;

        return Read(speakerSeat, endingRowIndex, null);
    }

    internal CampusConversationLine[] Reply(
        int actionId,
        int partner,
        int player,
        int? subject,
        int responseCode,
        int score = 0,
        CampusSocialOutcome? outcome = null)
    {
        if (responseCode == (int)CampusResponse.Pardon)
        {
            return Read(partner, PardonReplyRow, subject);
        }
        string replyRole = actionId == (int)CampusAction.NeverMind ? "受動" : responseCode == (int)CampusResponse.Accepted ? "Ｙｅｓ" : "Ｎｏ";
        bool studyIntent = actionId == (int)CampusAction.StudyAtHome && score < StudyIntentMaximumScore;
        var encounterOutcome = actionId == (int)CampusAction.InviteToEncounter && responseCode == (int)CampusResponse.Accepted ? outcome : null;

        return Select(
            actionId,
            replyRole,
            partner,
            player,
            subject,
            studyIntent: studyIntent,
            outcome: encounterOutcome);
    }

    // 565750 -> 56FBB0/570DA0 -> 457610: action 102, initiator marker 1,
    // response 0 selects 460CF0's dedicated private-door refusal (not generic No).
    internal CampusConversationLine[] SpecialDoorRefusal(int partner)
    {
        return Read(partner, PrivateDoorRefusalRow, null);
    }

    private CampusConversationLine[] Select(
        int actionId,
        string role,
        int speaker,
        int listener,
        int? subject,
        bool studyIntent = false,
        CampusSocialOutcome? outcome = null,
        bool opening = false)
    {
        foreach (var conditionRecord in _conditions)
        {
            if (conditionRecord.Length < ConditionColumnCount)
            {
                continue;
            }
            string actionField = conditionRecord[(int)ConditionColumn.Action];
            if (!int.TryParse(actionField, out int conditionActionId) || conditionActionId != actionId || conditionRecord[(int)ConditionColumn.Role] != role)
            {
                continue;
            }
            string dialogueRowField = conditionRecord[(int)ConditionColumn.Row];
            if (!int.TryParse(dialogueRowField, out int dialogueRowIndex))
            {
                continue;
            }
            var conditionTokens = conditionRecord[(int)ConditionColumn.Conditions].Split(',');
            if (conditionTokens.All(
                condition =>
                Matches(
                    actionId,
                    condition,
                    speaker,
                    listener,
                    subject,
                    studyIntent)))
            {
                if (opening)
                {
                    _openingEncounterFlags = EncounterFlags(dialogueRowIndex);
                }

                if (outcome is not null)
                {
                    outcome.ReplyFlags = EncounterFlags(dialogueRowIndex);
                }

                return Read(speaker, dialogueRowIndex, subject);
            }
        }

        return [];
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
            _ => CampusEncounterReplyFlags.None,
        };
    }

    private bool Matches(
        int actionId,
        string conditionToken,
        int speaker,
        int listener,
        int? subject,
        bool studyIntent)
    {
        bool negated = conditionToken.StartsWith('!');
        string condition = negated ? conditionToken[1..] : conditionToken;
        bool? knownConditionMatch = condition switch
        {
            "帰宅前" => period == CampusPeriod.Evening,
            "サボりになる" => period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs &&
                details.Weekday != DayOfWeek.Sunday &&
                !(period == CampusPeriod.BeforeClass && details.Weekday == DayOfWeek.Saturday && details.CycleDay % AlternateSaturdayCycleDays == 0),
            "Y返答済み" => social.HadAcceptedAction(listener, speaker, actionId),
            // 45B360 records the listener's intent before the accepted Study at Home reply.
            "勉強のつもり" when actionId == (int)CampusAction.StudyAtHome => studyIntent,
            "Hのつもり" when actionId == (int)CampusAction.StudyAtHome => !studyIntent,
            _ => null,
        };

        return knownConditionMatch.HasValue ? knownConditionMatch.Value != negated :
            CampusLowTalk.Matches(
                conditionToken,
                speaker,
                listener,
                subject,
                details,
                social,
                actionId: actionId) == true;
    }

    private CampusConversationLine[] Read(int speakerSeat, int dialogueRowIndex, int? subject)
    {
        int personality = details.Roster[speakerSeat].Personality;
        if (!_personalities.TryGetValue(personality, out var rows))
        {
            global::System.Collections.Generic.Dictionary<int, string[][]> personalityDialogueCache = _personalities;
            int personalityCacheKey = personality;
            global::System.FormattableString dialogueFileTemplate = $"jg2_02_00_{personality:D3}.lst";
            string personalityDialogueFile = FormattableString.Invariant(dialogueFileTemplate);
            rows = Rows(personalityDialogueFile, "jg2p05_");
            string[][] personalityDialogueRows = rows;
            personalityDialogueCache.Add(personalityCacheKey, personalityDialogueRows);
        }

        if ((uint)dialogueRowIndex >= rows.Length)
        {
            return [];
        }

        var dialogueFields = rows[dialogueRowIndex];
        var lines = new List<CampusConversationLine>(DialogueInitialLineCapacity);
        for (int lineFieldOffset = 0; lineFieldOffset + (int)CampusDialogueColumn.Clip < dialogueFields.Length; lineFieldOffset += LineColumns)
        {
            string file = dialogueFields[lineFieldOffset];
            if (file is "0" or "")
            {
                break; // 452EC0: voice records end here, independently of captions.
            }

            string caption = dialogueFields[lineFieldOffset + (int)CampusDialogueColumn.Caption];
            if (caption is "" or "-1" && (lines.Count == 0 || !file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (caption is "" or "-1")
            {
                caption = lines[^1].Caption;
            }
            else if (subject is { } subjectSeat)
            {
                caption = caption.Replace("@", details.Roster[subjectSeat].Family, StringComparison.Ordinal);
            }
            // 453010 reads tokens using one-based counts; these are zero-based columns.
            // 472290 applies eye maximum7, mouth maximum10 and mouth minimum11.
            CharacterFaceExpression? face = ReadFace();
            global::System.Collections.Generic.List<global::CampusConversationLine> conversationLines = lines;
            string lineCaption = caption;
            string voiceFile = file;
            int authoredClipId = ReadIntegerColumn(CampusDialogueColumn.Clip, NoGroupLineClip);
            int resolvedClipId = ResolveClip(authoredClipId);
            global::CampusConversationLine conversationLine = new(
                lineCaption,
                voiceFile,
                resolvedClipId,
                face)
            {
                CameraMode = ReadIntegerColumn(CampusDialogueColumn.Camera)
            };
            conversationLines.Add(conversationLine);

            int ReadIntegerColumn(CampusDialogueColumn dialogueColumn, int fallback = 0)
            {
                string columnText = dialogueFields[lineFieldOffset + (int)dialogueColumn];

                return int.TryParse(columnText, out int parsedInteger) ? parsedInteger : fallback;
            }

            float Decimal(CampusDialogueColumn dialogueColumn, float fallback = 0)
            {
                string columnText = dialogueFields[lineFieldOffset + (int)dialogueColumn];

                return float.TryParse(
                    columnText,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out float parsedDecimal) && float.IsFinite(parsedDecimal) ? parsedDecimal : fallback;
            }

            CharacterFaceExpression? ReadFace()
            {
                if (lineFieldOffset + (int)CampusDialogueColumn.EyeHighlights >= dialogueFields.Length)
                {
                    return null;
                }

                int eyes = ReadIntegerColumn(CampusDialogueColumn.Eyes);
                float rawEyeMaximum = Decimal(CampusDialogueColumn.EyeMaximum, FaceCoordinateMaximum);
                float eyeMaximum = Math.Clamp(rawEyeMaximum, 0, FaceCoordinateMaximum);
                int mouth = ReadIntegerColumn(CampusDialogueColumn.Mouth);
                float rawMouthMaximum = Decimal(CampusDialogueColumn.MouthMaximum, FaceCoordinateMaximum);
                float mouthMaximum = Math.Clamp(rawMouthMaximum, 0, FaceCoordinateMaximum);
                int tearModeCode = ReadIntegerColumn(CampusDialogueColumn.Tears);
                bool tears = tearModeCode is (int)CharacterFaceEffects.TearMode.Tears or (int)CharacterFaceEffects.TearMode.TearsAndShimmer;

                return new(
                    eyes,
                    eyeMaximum,
                    mouth,
                    mouthMaximum,
                    tears)
                {
                    Gaze = ReadIntegerColumn(CampusDialogueColumn.Gaze),
                    Brow = ReadIntegerColumn(CampusDialogueColumn.Brow),
                    NarrowEyes = ReadIntegerColumn(CampusDialogueColumn.NarrowEyes) != 0,
                    MouthMinimum = ReadMouthMinimum(),
                    MouthWidthMaximum = Decimal(CampusDialogueColumn.MouthWidthMaximum, MouthWidthMaximum),
                    MouthWidthMinimum = Decimal(CampusDialogueColumn.MouthWidthMinimum, MouthWidthMinimum),
                    BlushLines = ReadIntegerColumn(CampusDialogueColumn.BlushLines) * DialogueBlushScale,
                    Blush = ReadIntegerColumn(CampusDialogueColumn.Blush) * DialogueBlushScale,
                    TearMode = ReadIntegerColumn(CampusDialogueColumn.Tears),
                    EyeHighlights = ReadIntegerColumn(CampusDialogueColumn.EyeHighlights) != 0,
                };
            }

            float ReadMouthMinimum()
            {
                float mouthMinimumCoordinate = Decimal(CampusDialogueColumn.MouthMinimum);

                return Math.Clamp(mouthMinimumCoordinate, 0, FaceCoordinateMaximum);
            }
        }

        return lines.ToArray();
    }

    private int ResolveClip(int clip)
    {
        // 455490 chooses height variants for the ten three-clip groups at the start of the list.
        if (clip is >= FirstHeightVariantClip and <= LastHeightVariantClip && (clip - FirstHeightVariantClip) % HeightVariantClipStride == 0 &&
            details.Roster[details.PlayerSeat].NativeCard is { } card)
        {
            int originalClip = clip;
            int previewLength = RosterCard.PreviewLength(card);
            int heightIndex = previewLength + NativeHeightOffset;
            int nativeHeight = card[heightIndex];
            int heightVariant = Math.Min(MaximumHeightVariant, nativeHeight);

            return originalClip + heightVariant;
        }

        return clip;
    }

    private static string[][] Rows(string file, string? extraPacks = null)
    {
        var dialogueTableBytes = Assets.Instance.ReadMember(Pack, file) ?? Assets.Instance.ReadRegisteredMember("jg2p00_", file) ??
            (extraPacks is null ? null : Assets.Instance.ReadRegisteredMember(extraPacks, file));
        if (dialogueTableBytes is null)
        {
            return [];
        }

        string text = ShiftJis.GetString(dialogueTableBytes);
        using var reader = new StringReader(text);
        var rows = new List<string[]>();
        while (reader.ReadLine() is { } tableLine)
        {
            global::System.Collections.Generic.List<string[]> parsedRows = rows;
            string[] rowFields = tableLine.TrimEnd('\0').Split('\t');
            parsedRows.Add(rowFields);
        }

        return rows.ToArray();
    }
}
