internal sealed partial class CampusConversationLines
{
    private const int PardonReplyRow = 0x1bb;
    private const int RepeatedRefusalReplyRow = 0x1bd;
    private const int RepeatedRefusalAttemptThreshold = 2;
    private const int RewardRefusalRangeStartAction = 80;
    private const int UnpromptedKissRefusalExclusionAction = 86;
    private const int AnnounceCheatingRefusalRangeStartAction = 89;
    private const int UnpromptedEncounterRefusalRangeEndAction = 99;
    private const int MinimumReactionFields = 4;
    private const int FemaleDialogueGender = 1;
    private const int MaleDialogueGender = 0;
    private string[][]? _reactions;

    internal CampusConversationLine[] IncomingReply(
        int actionId,
        int speaker,
        int? subject,
        int responseCode,
        CampusSocialOutcome? outcome = null)
    {
        // 458910 uses 460C90's ReactReact path, which preserves 460CF0's opening flags.
        if (actionId == (int)CampusAction.InviteToEncounter && responseCode == (int)CampusResponse.Accepted && outcome is not null)
        {
            outcome.ReplyFlags = _openingEncounterFlags;
        }

        if (responseCode == (int)CampusResponse.Pardon)
        {
            return Read(speaker, PardonReplyRow, subject);
        }

        int listener = details.PlayerSeat;
        // 0x462d50 skips the normal rejection line after the third attempt, except for
        // the action IDs excluded by 0x4e0ee0.
        if (responseCode == (int)CampusResponse.Refused && actionId is not ((int)CampusAction.Grumble or >= (int)CampusAction.Insult and <= (int)CampusAction.ForceEncounter or (int)CampusAction.FollowMe or (int)CampusAction.NeverMind or >= RewardRefusalRangeStartAction and <= (int)CampusAction.PublicSlap or UnpromptedKissRefusalExclusionAction or >= AnnounceCheatingRefusalRangeStartAction and <= UnpromptedEncounterRefusalRangeEndAction) &&
            social.RecentAttempts(speaker, listener, actionId) > RepeatedRefusalAttemptThreshold)
        {
            return Read(speaker, RepeatedRefusalReplyRow, subject);
        }

        return SelectIncomingReaction(actionId, speaker, subject, responseCode);
    }

    internal CampusConversationLine[] GustReply(int speaker, int responseCode)
    {
        if (responseCode == (int)CampusResponse.Pardon)
        {
            return Read(speaker, 529, null);
        }

        return SelectIncomingReaction((int)CampusAction.GustOfWind, speaker, null, responseCode);
    }

    private CampusConversationLine[] SelectIncomingReaction(int actionId, int speaker, int? subject, int responseCode)
    {
        int listener = details.PlayerSeat;
        _reactions ??= Rows("ReactReact.lst");
        string replyRole = responseCode == (int)CampusResponse.Accepted ? "Ｙｅｓ" : "Ｎｏ";
        foreach (var conditionRecord in _reactions)
        {
            if (conditionRecord.Length < MinimumReactionFields || !int.TryParse(conditionRecord[0], out int conditionActionId) || conditionActionId != actionId || conditionRecord[1] != replyRole ||
                !int.TryParse(conditionRecord[3], out int dialogueRowIndex))
            {
                continue;
            }

            if (conditionRecord[2].Split(',').All(
                condition => Matches(condition) == true))
            {
                return Read(speaker, dialogueRowIndex, subject);
            }
        }

        return [];

        bool? Matches(string condition)
        {
            return condition switch
            {
                "女" => details.Roster[speaker].Gender == FemaleDialogueGender,
                "相手女" => details.Roster[listener].Gender == FemaleDialogueGender,
                "相手男" => details.Roster[listener].Gender == MaleDialogueGender,
                _ => CampusLowTalk.Matches(
                    condition,
                    speaker,
                    listener,
                    subject,
                    details,
                    social),
            };
        }
    }
}
