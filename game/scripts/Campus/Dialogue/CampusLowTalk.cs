using System.Text;
using Godot;

internal readonly record struct CampusSpeechLine(int Seat, string Voice, string Suffix)
{
    internal AudioStream? Load(int variant)
    {
        return Assets.Instance.Voice(Voice, FormattableString.Invariant($"_{Suffix}{variant:D2}"));
    }
}

internal sealed partial class CampusLowTalk
{
    private readonly record struct Row(
        string Role,
        int Response,
        string[] Conditions,
        string Female,
        string Male);

    private readonly ILookup<int, Row> _rows = ReadRows().ToLookup(
        entry => entry.Action,
        entry => entry.Row);

    internal IEnumerable<CampusSpeechLine> Select(CampusSocialOutcome outcome, ClassData details, CampusSocialState social)
    {
        var rows = _rows[outcome.Action];
        foreach (string role in rows.Select(
            row => row.Role).Distinct())
        {
            bool answers = role is "Psv" or "Ans";
            if (role is "Win" or "Lose")
            {
                continue;
            }

            int speaker = answers ? outcome.RecipientSeat : outcome.InitiatorSeat;
            int listener = answers ? outcome.InitiatorSeat : outcome.RecipientSeat;
            if (!details.Roster.TryGetValue(speaker, out var member) ||
                VoiceCode(member.Personality) is not { } voice ||
                role == "Ans" && outcome.Response == 0 && !RetainsRepeatedRefusal(outcome.Action) &&
                social.RecentAttempts(listener, speaker, outcome.Action) > 2)
            {
                continue;
            }

            foreach (var row in rows)
            {
                if (row.Role != role || row.Response != -1 && row.Response != outcome.Response)
                {
                    continue;
                }
                // 4639B0 picks the first matching row. Leave a phase silent if an earlier row's
                // conditions cannot be evaluated, since its fallback may be the wrong line.
                var conditions = row.Conditions.Select(
                    condition => Matches(
                        condition,
                        speaker,
                        listener,
                        outcome.AboutSeat,
                        details,
                        social,
                        studyIntent: outcome.Action == 31 ? true : null,
                        action: outcome.Action,
                        answerPhase: role == "Ans")).ToArray();
                if (conditions.Contains(false))
                {
                    continue;
                }

                string suffix = member.Gender == 1 ? row.Female : row.Male;
                if (!conditions.Contains(null) && suffix.EndsWith('_') &&
                    suffix.All(
                        character => char.IsAsciiLetterOrDigit(character) || character == '_'))
                {
                    yield return new(speaker, voice, suffix.ToLowerInvariant());
                }

                break;
            }
        }
    }

    // Predicate names and enum order are in AA2Play 0x722628. Evaluation follows 441E60.
    internal static bool? Matches(
        string token,
        int speaker,
        int listener,
        int? about,
        ClassData details,
        CampusSocialState social,
        bool? studyIntent = null,
        int? action = null,
        bool answerPhase = false)
    {
        bool negated = token.StartsWith('!');
        string condition = negated ? token[1..] : token;

        int Love(int owner, int target)
        {
            return social.RelationshipLevel(owner, target, 0);
        }

        int Like(int owner, int target)
        {
            return social.RelationshipLevel(owner, target, 1);
        }

        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : social.Mood(speaker);
        bool? value = condition switch
        {
            "-" => true,
            "落胆" => mood == 4,
            "立腹" => mood == 3,
            "愛か友中以上" => Love(speaker, listener) < 2 || Like(speaker, listener) < 2,
            "絶許" => social.HasOpinionFlag(speaker, listener, 6),
            "あの人嫌中以上" => about is { } seat && social.RelationshipLevel(speaker, seat, 3) < 2,
            "あの人相手" => about == listener,
            "あの人愛か友中以上" => about is { } seat && (Love(speaker, seat) < 2 || Like(speaker, seat) < 2),
            "あの人愛高" => about is { } seat && Love(speaker, seat) == 0,
            "愛高" => Love(speaker, listener) == 0,
            "初キス" => !social.History(speaker, 4).Any(),
            "発情" => mood == 6,
            // 441E60:00442772 compares ordinal36 then jumps directly to false.
            "オートPC" => false,
            "愛中以上" => Love(speaker, listener) < 2,
            "友高" => Like(speaker, listener) == 0,
            "生徒→先生" => listener == ClassSaves.SeatCount - 1,
            "先生→生徒" => speaker == ClassSaves.SeatCount - 1,
            "生徒同士知力高" => BothStudents() && social.OrdinaryAbilityValue(speaker, 0) > social.OrdinaryAbilityValue(listener, 0),
            "生徒同士知力低" => BothStudents() && social.OrdinaryAbilityValue(speaker, 0) <= social.OrdinaryAbilityValue(listener, 0),
            "同部活" => details.Roster[speaker].Club == details.Roster[listener].Club,
            "勉強のつもり" => studyIntent,
            "Hのつもり" => !studyIntent,
            "恋人" => social.HasLover(speaker, listener),
            "食事済み" => social.HasGroupCompletion(speaker, 56),
            "サボりになる" => social.SchoolDay is { } day ? CampusTime(day.Period) : null,
            "Y返答済み" => action is { } id ? social.DailyConversation(listener, speaker, id).Acceptances >= (answerPhase ? 2u : 1u) : null,
            "N返答済み" => action is { } id ? social.DailyConversation(listener, speaker, id).Refusals != 0 : null,
            "他の恋人がいる" => social.HasOtherLover(speaker, listener),
            "デート約束" => social.HasDatePromise(speaker, listener),
            "デート先約" => social.HasOtherDatePromise(speaker, listener),
            "相手に恋人有り" => !social.HasLover(listener, speaker) && social.HasOtherLover(listener, speaker),
            "相手が元恋人" => social.IsFormerLover(speaker, listener),
            "心の闇" => social.HasTrait(speaker, 33),
            "どちらかが先生" => !BothStudents(),
            "愛がない" => social.RelationshipCount(speaker, listener, 0) == 0,
            "愛>友" => social.RelationshipCount(speaker, listener, 0) > social.RelationshipCount(speaker, listener, 1),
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
            "愛高が他にいる" => details.Roster.Keys.Any(
                seat => seat != listener && Love(speaker, seat) == 0),
            "相手以外に浮気者" => details.Roster.Keys.Any(
                seat => seat != listener && social.HasOpinionFlag(speaker, seat, 7)),
            "羞恥" => mood == 1,
            // 441E60 ordinals52/53 explicitly return false in this executable.
            "二人きり" or "同マップで他にH中" => false,
            "嫌か無中以上" => social.RelationshipLevel(speaker, listener, 2) < 2 ||
                social.RelationshipLevel(speaker, listener, 3) < 2,
            "あの人自分" => about == speaker,
            "相手があの人を好き" => about is { } seat && Love(listener, seat) == 0,
            "女" => details.Roster[speaker].Gender == 1,
            "男" => details.Roster[speaker].Gender == 0,
            "相手女" => details.Roster[listener].Gender == 1,
            "相手男" => details.Roster[listener].Gender == 0,
            "貞操高め以上" => social.Virtue(speaker) > 2,
            "貞操低め以下" => social.Virtue(speaker) < 2,
            "貞操普通以上" => social.Virtue(speaker) >= 2,
            "帰宅前" => social.SchoolDay is { } day ? day.Period == CampusPeriod.Evening : null,
            _ => null,
        };

        return negated ? !value : value;

        bool BothStudents()
        {
            return speaker != ClassSaves.SeatCount - 1 && listener != ClassSaves.SeatCount - 1;
        }

        bool SameGender()
        {
            return details.Roster[speaker].Gender == details.Roster[listener].Gender;
        }

        bool CampusTime(CampusPeriod period)
        {
            return details.Weekday != DayOfWeek.Sunday &&
                    (period is CampusPeriod.Lunch or CampusPeriod.BeforeClubs || period == CampusPeriod.BeforeClass &&
                        !(details.Weekday == DayOfWeek.Saturday && details.CycleDay % 14 == 0));
        }
    }

    // Explicit 4639B0 exemptions63..66, plus the exact 4E0EE0 action set.
    private static bool RetainsRepeatedRefusal(int action)
    {
        return action is >= 63 and <= 66 or 3 or
        >= 33 and <= 38 or 49 or 52 or >= 80 and <= 83 or 86 or >= 89 and <= 99;
    }

    private static IEnumerable<(int Action, Row Row)> ReadRows()
    {
        if (Assets.Instance.ReadMember("jg2p00_00_00", "LowTalk.lst") is not { } data)
        {
            yield break;
        }

        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
        using var reader = new StringReader(encoding.GetString(data));
        while (reader.ReadLine() is { } line)
        {
            var columns = line.TrimEnd('\0').Split('\t');
            if (columns.Length < 6 || !int.TryParse(columns[0], out int action))
            {
                continue;
            }

            int response = -1;
            if (columns[2] != "-" && !int.TryParse(columns[2], out response))
            {
                continue;
            }

            yield return (action, new(
                columns[1],
                response,
                columns[3].Split(','),
                columns[4],
                columns[5]));
        }
    }

    internal static string? VoiceCode(int personality)
    {
        if (personality is >= 0 and < 21)
        {
            return FormattableString.Invariant($"a{personality:D2}");
        }

        if (personality is >= 21 and < GameSettings.BasePersonalityCount)
        {
            return FormattableString.Invariant($"s{personality - 21:D2}");
        }

        int expansion = personality - GameSettings.BasePersonalityCount;

        return (uint)expansion < GameSettings.ExpansionVoiceIds.Length ? GameSettings.ExpansionVoiceIds[expansion] : null;
    }
}
