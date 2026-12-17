using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Class;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal sealed partial class CampusConversationLines
{
    private const int NoGroupLineClip = -1;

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
}