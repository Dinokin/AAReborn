using System.Text;
using Godot;

internal readonly record struct CampusSpeechLine(int Seat, string Voice, string Suffix)
{
    internal AudioStream? Load(int variant) =>
        Assets.Instance.Voice(Voice, FormattableString.Invariant($"_{Suffix}{variant:D2}"));
}

internal sealed class CampusLowTalk
{
    private readonly record struct Row(string Role, int Response, string[] Conditions, string Female, string Male);

    private readonly ILookup<int, Row> _rows = ReadRows().ToLookup(entry => entry.Action, entry => entry.Row);

    internal IEnumerable<CampusSpeechLine> Select(CampusSocialOutcome outcome, ClassData details, CampusSocialState social)
    {
        var rows = _rows[outcome.Action];
        foreach (string role in rows.Select(row => row.Role).Distinct())
        {
            bool answers = role is "Psv" or "Ans";
            if (role is "Win" or "Lose")
                continue;
            int speaker = answers ? outcome.RecipientSeat : outcome.InitiatorSeat;
            int listener = answers ? outcome.InitiatorSeat : outcome.RecipientSeat;
            if (!details.Roster.TryGetValue(speaker, out var member) ||
                VoiceCode(member.Personality) is not { } voice ||
                role == "Ans" && outcome.Response == 0 && outcome.Action != 3 &&
                social.RecentAttempts(listener, speaker, outcome.Action) > 2)
                continue;

            foreach (var row in rows)
            {
                if (row.Role != role || row.Response != -1 && row.Response != outcome.Response)
                    continue;
                // 4639B0 picks the first matching row. Leave a phase silent if an earlier row's
                // conditions cannot be evaluated, since its fallback may be the wrong line.
                var conditions = row.Conditions.Select(condition => Matches(condition, speaker, listener,
                    outcome.AboutSeat, details, social, studyIntent: outcome.Action == 31 ? true : null)).ToArray();
                if (conditions.Contains(false))
                    continue;
                string suffix = member.Gender == 1 ? row.Female : row.Male;
                if (!conditions.Contains(null) && suffix.EndsWith('_') &&
                    suffix.All(character => char.IsAsciiLetterOrDigit(character) || character == '_'))
                    yield return new(speaker, voice, suffix.ToLowerInvariant());
                break;
            }
        }
    }

    // Predicate names and enum order are in AA2Play 0x722628. Evaluation follows 441E60.
    internal static bool? Matches(string token, int speaker, int listener, int? about, ClassData details,
        CampusSocialState social, bool? studyIntent = null)
    {
        bool negated = token.StartsWith('!');
        string condition = negated ? token[1..] : token;
        int Love(int owner, int target) => social.RelationshipLevel(owner, target, 0);
        int Like(int owner, int target) => social.RelationshipLevel(owner, target, 1);
        bool? value = condition switch
        {
            "-" => true,
            "落胆" => social.Mood(speaker) == 4,
            "立腹" => social.Mood(speaker) == 3,
            "愛か友中以上" => Love(speaker, listener) < 2 || Like(speaker, listener) < 2,
            "絶許" => social.HasOpinionFlag(speaker, listener, 6),
            "あの人嫌中以上" => about is { } seat && social.RelationshipLevel(speaker, seat, 3) < 2,
            "あの人相手" => about == listener,
            "あの人愛か友中以上" => about is { } seat && (Love(speaker, seat) < 2 || Like(speaker, seat) < 2),
            "あの人愛高" => about is { } seat && Love(speaker, seat) == 0,
            "愛高" => Love(speaker, listener) == 0,
            "初キス" => !social.History(speaker, 4).Any(),
            "発情" => social.Mood(speaker) == 6,
            "オートPC" => CampusSocialRules.AdditionalFlag("pc_auto_mode"),
            "愛中以上" => Love(speaker, listener) < 2,
            "友高" => Like(speaker, listener) == 0,
            "生徒→先生" => listener == ClassSaves.SeatCount - 1,
            "先生→生徒" => speaker == ClassSaves.SeatCount - 1,
            "生徒同士知力高" => BothStudents() && social.Grade(speaker, 0) > social.Grade(listener, 0),
            "生徒同士知力低" => BothStudents() && social.Grade(speaker, 0) <= social.Grade(listener, 0),
            "同部活" => details.Roster[speaker].Club == details.Roster[listener].Club,
            "勉強のつもり" => studyIntent,
            "Hのつもり" => !studyIntent,
            "恋人" => social.HasLover(speaker, listener),
            "他の恋人がいる" => social.HasOtherLover(speaker, listener),
            "デート約束" => social.HasDatePromise(speaker, listener),
            "デート先約" => social.HasOtherDatePromise(speaker, listener),
            "相手に恋人有り" => !social.HasLover(listener, speaker) && social.HasOtherLover(listener, speaker),
            "相手が元恋人" => social.IsFormerLover(speaker, listener),
            "心の闇" => social.HasTrait(speaker, 33),
            "どちらかが先生" => !BothStudents(),
            "異性同士" => !SameGender(),
            "同性同士" => SameGender(),
            "嫌最多" => social.IsDominantRelationship(speaker, listener, 3),
            "性愛対象のみ" => social.Orientation(speaker) switch
            {
                0 or 1 => !SameGender(),
                2 => true,
                3 or 4 => SameGender(),
                _ => false,
            },
            "浮気者" => social.HasOpinionFlag(speaker, listener, 7),
            "愛高が他にいる" => details.Roster.Keys.Any(seat => seat != listener && Love(speaker, seat) == 0),
            "嫌か無中以上" => social.RelationshipLevel(speaker, listener, 2) < 2 ||
                social.RelationshipLevel(speaker, listener, 3) < 2,
            "あの人自分" => about == speaker,
            "相手があの人を好き" => about is { } seat && Love(listener, seat) == 0,
            _ => null,
        };
        return negated ? !value : value;

        bool BothStudents() => speaker != ClassSaves.SeatCount - 1 && listener != ClassSaves.SeatCount - 1;
        bool SameGender() => details.Roster[speaker].Gender == details.Roster[listener].Gender;
    }

    private static IEnumerable<(int Action, Row Row)> ReadRows()
    {
        if (Assets.Instance.ReadMember("jg2p00_00_00", "LowTalk.lst") is not { } data)
            yield break;

        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
        using var reader = new StringReader(encoding.GetString(data));
        while (reader.ReadLine() is { } line)
        {
            var columns = line.TrimEnd('\0').Split('\t');
            if (columns.Length < 6 || !int.TryParse(columns[0], out int action))
                continue;
            int response = -1;
            if (columns[2] != "-" && !int.TryParse(columns[2], out response))
                continue;
            yield return (action, new(columns[1], response, columns[3].Split(','), columns[4], columns[5]));
        }
    }

    internal static string? VoiceCode(int personality)
    {
        if (personality is >= 0 and < 21)
            return FormattableString.Invariant($"a{personality:D2}");
        if (personality is >= 21 and < GameSettings.BasePersonalityCount)
            return FormattableString.Invariant($"s{personality - 21:D2}");

        int expansion = personality - GameSettings.BasePersonalityCount;
        return (uint)expansion < GameSettings.ExpansionVoiceIds.Length ? GameSettings.ExpansionVoiceIds[expansion] : null;
    }
}
