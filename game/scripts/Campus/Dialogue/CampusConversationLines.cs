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
        var id = CampusLowTalk.VoiceCode(personality);

        if (id is null || File is null)
        {
            return null;
        }
        string prefix = id + "_";
        if (!File.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !File.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var assets = Assets.Instance;
        string suffix = File[id.Length..^WaveExtensionLength];

        return assets.Voice(id, suffix);
    }
}

internal sealed partial class CampusConversationLines(ClassData details, CampusSocialState social, CampusPeriod period)
{
    private const string Pack = "jg2p00_00_00";
    private const int LineColumns = 18;
    private const int DialogueCodePage = 932;
    private const int GrievanceGreetingRow = 0;
    private const int ClothingGreetingRow = 2;
    private const int ClassTogetherGreetingRow = 10;
    private const int NeutralGreetingRow = 33;
    private const int MoodGreetingRowOffset = 26;
    private const int LastGreetingMood = 6;
    private const int GreetingNativeRelationshipAxis3 = 3;
    private const int GreetingRelationshipLevel = 2;
    private const int GrievanceOpinionFlag = 6;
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
        int row = outcome.Action == (int)CampusAction.LewdReward
            ? rewardRow : outcome.InitiatorSeat == details.PlayerSeat ? playerInvitedRow : partnerInvitedRow;

        return Read(speaker, row, null);
    }

    // 0x461350 gives an unresolved grievance priority over the neutral greeting captured in CAP-10.
    internal CampusConversationLine[] Greeting(int seat)
    {
        int player = details.PlayerSeat;
        int row = social.HasOpinionFlag(seat, player, GrievanceOpinionFlag) ? GrievanceGreetingRow : social.HadAcceptedAction(player, seat, (int)CampusAction.AskToWear) ? ClothingGreetingRow : NeutralGreetingRow;
        if (row == NeutralGreetingRow && social.BeginClassTogetherGreeting(seat, player))
        {
            row = ClassTogetherGreetingRow;
        }

        // 461350 admits the seven mood greetings when the dislike level at relationship +40 is 2.
        int mood = social.Mood(seat);
        if (row == NeutralGreetingRow && mood is >= 0 and <= LastGreetingMood && social.RelationshipLevel(seat, player, GreetingNativeRelationshipAxis3) == GreetingRelationshipLevel)
        {
            row = MoodGreetingRowOffset + mood;
        }

        return Read(seat, row, null);
    }

    internal CampusConversationLine[] Opening(
        int action,
        int player,
        int partner,
        int? subject)
    {
        _openingEncounterFlags = CampusEncounterReplyFlags.None;
        if (CampusSocialState.IsForcedConversation(action))
        {
            int row = action + ForcedOpeningRowOffset;

            return Read(player, row, subject);
        }

        return Select(
            action,
            "能動",
            player,
            partner,
            subject,
            opening: true);
    }

    internal CampusConversationLine[] FightResult(int seat, bool won)
    {
        string computedRole = won ? "勝利" : "敗北";

        return Select(
            (int)CampusAction.Fight,
            computedRole,
            seat,
            details.PlayerSeat,
            null);
    }

    internal CampusConversationLine[] Interruption(int seat, int row)
    {
        return Read(seat, row, null);
    }

    internal CampusConversationLine[] EncounterEnding(int seat, int result)
    {
        // 462210 selects the partner's authored ending row from the saved encounter result.
        int firstRow = details.Roster[seat].Gender == FemaleDialogueGender ? FemaleEncounterEndingRow : MaleEncounterEndingRow;
        int row = firstRow + result;

        return Read(seat, row, null);
    }

    internal CampusConversationLine[] Reply(
        int action,
        int partner,
        int player,
        int? subject,
        int response,
        int score = 0,
        CampusSocialOutcome? outcome = null)
    {
        if (response == (int)CampusResponse.Pardon)
        {
            return Read(partner, PardonReplyRow, subject);
        }
        string role = action == (int)CampusAction.NeverMind ? "受動" : response == (int)CampusResponse.Accepted ? "Ｙｅｓ" : "Ｎｏ";
        bool studyIntent = action == (int)CampusAction.StudyAtHome && score < StudyIntentMaximumScore;
        var encounterOutcome = action == (int)CampusAction.InviteToEncounter && response == (int)CampusResponse.Accepted ? outcome : null;

        return Select(
            action,
            role,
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
        int action,
        string role,
        int speaker,
        int listener,
        int? subject,
        bool studyIntent = false,
        CampusSocialOutcome? outcome = null,
        bool opening = false)
    {
        foreach (var row in _conditions)
        {
            if (row.Length < ConditionColumnCount)
            {
                continue;
            }
            string actionField = row[(int)ConditionColumn.Action];
            if (!int.TryParse(actionField, out int id) || id != action || row[(int)ConditionColumn.Role] != role)
            {
                continue;
            }
            string rowField = row[(int)ConditionColumn.Row];
            if (!int.TryParse(rowField, out int index))
            {
                continue;
            }
            var conditions = row[(int)ConditionColumn.Conditions].Split(',');
            if (conditions.All(
                condition =>
                Matches(
                    action,
                    condition,
                    speaker,
                    listener,
                    subject,
                    studyIntent)))
            {
                if (opening)
                {
                    _openingEncounterFlags = EncounterFlags(index);
                }

                if (outcome is not null)
                {
                    outcome.ReplyFlags = EncounterFlags(index);
                }

                return Read(speaker, index, subject);
            }
        }

        return [];
    }

    private static CampusEncounterReplyFlags EncounterFlags(int row)
    {
        // 460CF0 replaces global+9C with the exact selected TalkCondition row's flag.
        return (EncounterReplyRow)row switch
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
        int action,
        string token,
        int speaker,
        int listener,
        int? subject,
        bool studyIntent)
    {
        bool negated = token.StartsWith('!');
        string condition = negated ? token[1..] : token;
        bool? value = condition switch
        {
            "帰宅前" => period == CampusPeriod.Evening,
            "サボりになる" => period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs &&
                details.Weekday != DayOfWeek.Sunday &&
                !(period == CampusPeriod.BeforeClass && details.Weekday == DayOfWeek.Saturday && details.CycleDay % AlternateSaturdayCycleDays == 0),
            "Y返答済み" => social.HadAcceptedAction(listener, speaker, action),
            // 45B360 records the listener's intent before the accepted Study at Home reply.
            "勉強のつもり" when action == (int)CampusAction.StudyAtHome => studyIntent,
            "Hのつもり" when action == (int)CampusAction.StudyAtHome => !studyIntent,
            _ => null,
        };

        return value.HasValue ? value.Value != negated :
            CampusLowTalk.Matches(
                token,
                speaker,
                listener,
                subject,
                details,
                social,
                action: action) == true;
    }

    private CampusConversationLine[] Read(int seat, int index, int? subject)
    {
        int personality = details.Roster[seat].Personality;
        if (!_personalities.TryGetValue(personality, out var rows))
        {
            global::System.Collections.Generic.Dictionary<int, string[][]> receiverPersonalities = _personalities;
            int computedKey = personality;
            global::System.FormattableString computedFormattable16 = $"jg2_02_00_{personality:D3}.lst";
            string computedFile5 = FormattableString.Invariant(computedFormattable16);
            rows = Rows(computedFile5, "jg2p05_");
            string[][] computedValue = rows;
            receiverPersonalities.Add(computedKey, computedValue);
        }

        if ((uint)index >= rows.Length)
        {
            return [];
        }

        var fields = rows[index];
        var lines = new List<CampusConversationLine>(DialogueInitialLineCapacity);
        for (int start = 0; start + (int)CampusDialogueColumn.Clip < fields.Length; start += LineColumns)
        {
            string file = fields[start];
            if (file is "0" or "")
            {
                break; // 452EC0: voice records end here, independently of captions.
            }

            string caption = fields[start + (int)CampusDialogueColumn.Caption];
            if (caption is "" or "-1" && (lines.Count == 0 || !file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (caption is "" or "-1")
            {
                caption = lines[^1].Caption;
            }
            else if (subject is { } target)
            {
                caption = caption.Replace("@", details.Roster[target].Family, StringComparison.Ordinal);
            }
            // 453010 reads tokens using one-based counts; these are zero-based columns.
            // 472290 applies eye maximum7, mouth maximum10 and mouth minimum11.
            CharacterFaceExpression? face = ReadFace();
            global::System.Collections.Generic.List<global::CampusConversationLine> receiverLines = lines;
            string computedCaption = caption;
            string computedFile6 = file;
            int computedClip3 = Number(CampusDialogueColumn.Clip, NoGroupLineClip);
            int computedClip2 = ResolveClip(computedClip3);
            global::CampusConversationLine computedItem = new(
                computedCaption,
                computedFile6,
                computedClip2,
                face)
            {
                CameraMode = Number(CampusDialogueColumn.Camera)
            };
            receiverLines.Add(computedItem);

            int Number(CampusDialogueColumn column, int fallback = 0)
            {
                string field = fields[start + (int)column];

                return int.TryParse(field, out int value) ? value : fallback;
            }

            float Decimal(CampusDialogueColumn column, float fallback = 0)
            {
                string field = fields[start + (int)column];

                return float.TryParse(
                    field,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out float value) && float.IsFinite(value) ? value : fallback;
            }

            CharacterFaceExpression? ReadFace()
            {
                if (start + (int)CampusDialogueColumn.EyeHighlights >= fields.Length)
                {
                    return null;
                }

                int eyes = Number(CampusDialogueColumn.Eyes);
                float rawEyeMaximum = Decimal(CampusDialogueColumn.EyeMaximum, FaceCoordinateMaximum);
                float eyeMaximum = Math.Clamp(rawEyeMaximum, 0, FaceCoordinateMaximum);
                int mouth = Number(CampusDialogueColumn.Mouth);
                float rawMouthMaximum = Decimal(CampusDialogueColumn.MouthMaximum, FaceCoordinateMaximum);
                float mouthMaximum = Math.Clamp(rawMouthMaximum, 0, FaceCoordinateMaximum);
                int tearMode = Number(CampusDialogueColumn.Tears);
                bool tears = tearMode is (int)CharacterFaceEffects.TearMode.Tears or (int)CharacterFaceEffects.TearMode.TearsAndShimmer;

                return new(
                    eyes,
                    eyeMaximum,
                    mouth,
                    mouthMaximum,
                    tears)
                {
                    Gaze = Number(CampusDialogueColumn.Gaze),
                    Brow = Number(CampusDialogueColumn.Brow),
                    NarrowEyes = Number(CampusDialogueColumn.NarrowEyes) != 0,
                    MouthMinimum = ReadMouthMinimum(),
                    MouthWidthMaximum = Decimal(CampusDialogueColumn.MouthWidthMaximum, MouthWidthMaximum),
                    MouthWidthMinimum = Decimal(CampusDialogueColumn.MouthWidthMinimum, MouthWidthMinimum),
                    BlushLines = Number(CampusDialogueColumn.BlushLines) * DialogueBlushScale,
                    Blush = Number(CampusDialogueColumn.Blush) * DialogueBlushScale,
                    TearMode = Number(CampusDialogueColumn.Tears),
                    EyeHighlights = Number(CampusDialogueColumn.EyeHighlights) != 0,
                };
            }

            float ReadMouthMinimum()
            {
                float value = Decimal(CampusDialogueColumn.MouthMinimum);

                return Math.Clamp(value, 0, FaceCoordinateMaximum);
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
        var data = Assets.Instance.ReadMember(Pack, file) ?? Assets.Instance.ReadRegisteredMember("jg2p00_", file) ??
            (extraPacks is null ? null : Assets.Instance.ReadRegisteredMember(extraPacks, file));
        if (data is null)
        {
            return [];
        }

        string text = ShiftJis.GetString(data);
        using var reader = new StringReader(text);
        var rows = new List<string[]>();
        while (reader.ReadLine() is { } row)
        {
            global::System.Collections.Generic.List<string[]> receiverRows = rows;
            string[] computedItem2 = row.TrimEnd('\0').Split('\t');
            receiverRows.Add(computedItem2);
        }

        return rows.ToArray();
    }
}
