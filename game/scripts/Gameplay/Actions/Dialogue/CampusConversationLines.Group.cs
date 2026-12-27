using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Personalities;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal sealed partial class CampusConversationLines
{
    private const int NoGroupLineClip = -1;
    private const int PlayerGroupProposalRowOffset = 14;
    private const int SkipClassLineRow = 52;
    private const int SkipClassEncounterLineRow = 53;

    internal static int GroupInvitationRow(int actionId) =>
        // 59DEA0 maps actions 53–60 to rows 39–46, followed by the introduction at 47.
        actionId - PlayerGroupProposalRowOffset;

    internal static SkipClassSpeech? SkipClassLine(ClassData details, CampusSocialOutcome outcome)
    {
        int speaker = outcome.InitiatorSeat == details.PlayerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
        int personality = details.Roster[speaker].Personality;
        int row = outcome.Action == (int)CampusAction.SkipClassWithEncounter ? SkipClassEncounterLineRow : SkipClassLineRow;

        return GroupLine(details, personality, row, null) is { } line ? new SkipClassSpeech(speaker, personality, line) : null;
    }

    internal static CampusConversationLine? GroupLine(ClassData details, int personality, int dialogueRowIndex, int? subject)
    {
        // 59DEA0 selects the group speaker's one-line table. 59D960 substitutes the introduced classmate.
        byte[]? table = Assets.Instance.ReadPersonalityResource(personality, PersonalityResourceKind.GroupConversation);

        if (OriginalDialogueLines.ReadGroupLine(table, dialogueRowIndex) is not { } line)
            return null;

        string caption = line.Caption;

        if (subject is { } seat && details.Roster.TryGetValue(seat, out RosterMember? member))
            caption = caption.Replace("@", member.Family, StringComparison.Ordinal);

        return new CampusConversationLine(caption, line.File, NoGroupLineClip);
    }

    internal readonly record struct SkipClassSpeech(int Speaker, int Personality, CampusConversationLine Line);
}