using AAReborn.AssetLoading;
using AAReborn.Characters.Personalities;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters.Shared.Face;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal sealed record EncounterPhaseScript(CampusConversationLine[] Lines, List<string> Captions);

internal sealed partial class CampusConversationLines
{
    private const int FemaleEncounterEndingRow = 449;
    private const int MaleEncounterEndingRow = 499;

    internal CampusConversationLine[] EncounterEnding(int speakerSeat, int encounterResultCode)
    {
        // 462210 selects the partner's authored ending row from the saved encounter result.
        int firstRow = details.Roster[speakerSeat].Gender == CampusDialogueConditions.FemaleSpeechGender ? FemaleEncounterEndingRow : MaleEncounterEndingRow;
        int endingRowIndex = firstRow + encounterResultCode;

        return ReadDialogueRow(speakerSeat, endingRowIndex, null);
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

    internal EncounterPhaseScript ReadEncounterPhaseScript(int personality, int rowIndex)
    {
        byte[]? table = Assets.Instance.ReadPersonalityResource(personality, PersonalityResourceKind.Conversation);

        return ReadEncounterPhaseScript(table, rowIndex, details);
    }

    internal static EncounterPhaseScript ReadEncounterPhaseScript(byte[]? table, int rowIndex, ClassData details)
    {
        OriginalDialogueRow script = OriginalEncounterDialogue.ReadScript(table, rowIndex);
        var lines = new CampusConversationLine[script.Lines.Length];

        for (var index = 0; index < lines.Length; index++)
        {
            OriginalDialogueLine line = script.Lines[index];

            lines[index] = new CampusConversationLine(line.Caption ?? "", line.File, ResolveHeightClip(line.Clip, ReadPlayerCard), CharacterFaceExpression.FromDialogue(line.Face))
            {
                CameraMode = line.CameraMode
            };
        }

        return new EncounterPhaseScript(lines, script.Captions);

        byte[]? ReadPlayerCard() => details.Roster[details.PlayerSeat].NativeCard;
    }

    internal EncounterPhaseScript TeacherDismissal()
    {
        const int npcTeacherDismissalRow = 369;
        int selected = social.SelectNewcomer(CampusRandom.Draw);
        int seat = details.Roster.ContainsKey(selected) ? selected : ClassData.TeacherSeat;

        return ReadEncounterPhaseScript(details.Roster[seat].Personality, npcTeacherDismissalRow);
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
        RepeatedRefusal = 303
    }
}