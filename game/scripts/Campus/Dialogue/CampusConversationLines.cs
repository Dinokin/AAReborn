using System.Text;
using Godot;

internal readonly record struct CampusConversationLine(string Caption, string File, int Clip)
{
    internal AudioStream? LoadVoice(int personality)
    {
        var id = CampusLowTalk.VoiceCode(personality);
        return id is not null && File.StartsWith(id + "_", StringComparison.OrdinalIgnoreCase) &&
            File.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
            ? Assets.Instance.Voice(id, File[id.Length..^4]) : null;
    }
}

internal sealed partial class CampusConversationLines(ClassData details, CampusSocialState social, SchoolPeriod period)
{
    private const string Pack = "jg2p00_00_00";
    private const int LineColumns = 18;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
    private readonly string[][] _conditions = Rows("TalkCondition.lst");
    private readonly Dictionary<int, string[][]> _personalities = [];

    // 0x461350 gives an unresolved grievance priority over the neutral greeting captured in CAP-10.
    internal CampusConversationLine[] Greeting(int seat)
    {
        int player = details.PlayerSeat;
        int row = social.HasOpinionFlag(seat, player, 6) ? 0 : social.HadAcceptedAction(player, seat, 37) ? 2 : 33;
        return Read(seat, row, null);
    }

    internal CampusConversationLine[] Opening(int action, int player, int partner, int? subject) =>
        Select(action, "能動", player, partner, subject);

    internal CampusConversationLine[] FightResult(int seat, bool won) =>
        Select(34, won ? "勝利" : "敗北", seat, details.PlayerSeat, null);

    internal CampusConversationLine[] Reply(int action, int partner, int player, int? subject, int response, int score = 0) =>
        response == 2 ? Read(partner, 0x1bb, subject) : Select(action, action == 52 ? "受動" : response == 1 ? "Ｙｅｓ" : "Ｎｏ",
            partner, player, subject, studyIntent: action == 31 && score < 100);

    private CampusConversationLine[] Select(int action, string role, int speaker, int listener, int? subject, bool studyIntent = false)
    {
        foreach (var row in _conditions)
            if (row.Length >= 4 && int.TryParse(row[0], out int id) && id == action && row[1] == role &&
                int.TryParse(row[3], out int index) && row[2].Split(',').All(condition =>
                    Matches(action, condition, speaker, listener, subject, studyIntent)))
                return Read(speaker, index, subject);
        return [];
    }

    private bool Matches(int action, string token, int speaker, int listener, int? subject, bool studyIntent)
    {
        bool negated = token.StartsWith('!');
        string condition = negated ? token[1..] : token;
        bool? value = condition switch
        {
            "帰宅前" => period == SchoolPeriod.Evening,
            "サボりになる" => period is SchoolPeriod.BeforeClass or SchoolPeriod.Lunch or SchoolPeriod.BeforeClubs &&
                details.Weekday != DayOfWeek.Sunday &&
                !(period == SchoolPeriod.BeforeClass && details.Weekday == DayOfWeek.Saturday && details.CycleDay % 14 == 0),
            "Y返答済み" => social.HadAcceptedAction(listener, speaker, action),
            // 45B360 records the listener's intent before the accepted Study at Home reply.
            "勉強のつもり" when action == 31 => studyIntent,
            "Hのつもり" when action == 31 => !studyIntent,
            _ => null,
        };
        return value.HasValue ? value.Value != negated :
            CampusLowTalk.Matches(token, speaker, listener, subject, details, social) == true;
    }

    private CampusConversationLine[] Read(int seat, int index, int? subject)
    {
        int personality = details.Roster[seat].Personality;
        if (!_personalities.TryGetValue(personality, out var rows))
            _personalities.Add(personality, rows = Rows(FormattableString.Invariant($"jg2_02_00_{personality:D3}.lst")));
        if ((uint)index >= rows.Length)
            return [];
        var fields = rows[index];
        var lines = new List<CampusConversationLine>(3);
        for (int start = 0; start + 3 < fields.Length; start += LineColumns)
        {
            string file = fields[start];
            string caption = fields[start + 1];
            if (caption is "" or "-1")
                continue;
            if (subject is { } target)
                caption = caption.Replace("@", details.Roster[target].Family, StringComparison.Ordinal);
            lines.Add(new(caption, file, int.TryParse(fields[start + 3], out int clip) ? clip : -1));
        }
        return lines.ToArray();
    }

    private static string[][] Rows(string file, string? extraPacks = null)
    {
        var data = Assets.Instance.ReadMember(Pack, file) ??
            (extraPacks is null ? null : Assets.Instance.ReadRegisteredMember(extraPacks, file));
        if (data is null)
            return [];
        using var reader = new StringReader(ShiftJis.GetString(data));
        var rows = new List<string[]>();
        while (reader.ReadLine() is { } row)
            rows.Add(row.TrimEnd('\0').Split('\t'));
        return rows.ToArray();
    }
}
