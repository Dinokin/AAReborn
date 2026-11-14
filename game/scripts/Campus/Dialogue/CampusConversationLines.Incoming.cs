internal sealed partial class CampusConversationLines
{
    private string[][]? _reactions;

    internal CampusConversationLine[] IncomingReply(
        int action,
        int speaker,
        int? subject,
        int response)
    {
        if (response == 2)
        {
            return Read(speaker, 0x1bb, subject);
        }

        int listener = details.PlayerSeat;
        // 0x462d50 skips the normal rejection line after the third attempt, except for
        // the action IDs excluded by 0x4e0ee0.
        if (response == 0 && action is not (3 or >= 33 and <= 38 or 49 or 52 or >= 80 and <= 83 or 86 or >= 89 and <= 99) &&
            social.RecentAttempts(speaker, listener, action) > 2)
        {
            return Read(speaker, 0x1bd, subject);
        }

        _reactions ??= Rows("ReactReact.lst");
        string role = response == 1 ? "Ｙｅｓ" : "Ｎｏ";
        foreach (var row in _reactions)
        {
            if (row.Length < 4 || !int.TryParse(row[0], out int id) || id != action || row[1] != role ||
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
                "女" => details.Roster[speaker].Gender == 1,
                "相手女" => details.Roster[listener].Gender == 1,
                "相手男" => details.Roster[listener].Gender == 0,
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
