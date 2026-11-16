internal sealed partial class CampusConversationLines
{
    private const int PardonReplyRow = 0x1bb;
    private const int RepeatedRefusalReplyRow = 0x1bd;
    private const int RepeatedRefusalAttemptThreshold = 2;
    private const int FirstNativeRefusalExclusion = 80;
    private const int NativeRefusalExclusion86 = 86;
    private const int FirstLateNativeRefusalExclusion = 89;
    private const int LastLateNativeRefusalExclusion = 99;
    private const int MinimumReactionFields = 4;
    private const int FemaleDialogueGender = 1;
    private const int MaleDialogueGender = 0;
    private string[][]? _reactions;

    internal CampusConversationLine[] IncomingReply(
        int action,
        int speaker,
        int? subject,
        int response,
        CampusSocialOutcome? outcome = null)
    {
        // 458910 uses 460C90's ReactReact path, which preserves 460CF0's opening flags.
        if (action == (int)CampusAction.InviteToEncounter && response == (int)CampusResponse.Accepted && outcome is not null)
        {
            outcome.ReplyFlags = _openingEncounterFlags;
        }

        if (response == (int)CampusResponse.Pardon)
        {
            return Read(speaker, PardonReplyRow, subject);
        }

        int listener = details.PlayerSeat;
        // 0x462d50 skips the normal rejection line after the third attempt, except for
        // the action IDs excluded by 0x4e0ee0.
        if (response == (int)CampusResponse.Refused && action is not ((int)CampusAction.Grumble or >= (int)CampusAction.Insult and <= (int)CampusAction.ForceEncounter or (int)CampusAction.FollowMe or (int)CampusAction.NeverMind or >= FirstNativeRefusalExclusion and <= (int)CampusAction.PublicSlap or NativeRefusalExclusion86 or >= FirstLateNativeRefusalExclusion and <= LastLateNativeRefusalExclusion) &&
            social.RecentAttempts(speaker, listener, action) > RepeatedRefusalAttemptThreshold)
        {
            return Read(speaker, RepeatedRefusalReplyRow, subject);
        }

        return SelectIncomingReaction(action, speaker, subject, response);
    }

    internal CampusConversationLine[] GustReply(int speaker, int response)
    {
        if (response == (int)CampusResponse.Pardon)
        {
            return Read(speaker, 529, null);
        }

        return SelectIncomingReaction((int)CampusAction.GustOfWind, speaker, null, response);
    }

    private CampusConversationLine[] SelectIncomingReaction(int action, int speaker, int? subject, int response)
    {
        int listener = details.PlayerSeat;
        _reactions ??= Rows("ReactReact.lst");
        string role = response == (int)CampusResponse.Accepted ? "Ｙｅｓ" : "Ｎｏ";
        foreach (var row in _reactions)
        {
            if (row.Length < MinimumReactionFields || !int.TryParse(row[0], out int id) || id != action || row[1] != role ||
                !int.TryParse(row[3], out int index))
            {
                continue;
            }

            if (row[2].Split(',').All(
                condition => Matches(condition) == true))
            {
                return Read(speaker, index, subject);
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
