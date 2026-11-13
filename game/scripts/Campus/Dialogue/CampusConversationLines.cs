using System.Text;
using Godot;

internal readonly record struct CampusConversationLine(
    string Caption,
    string File,
    int Clip,
    CharacterFaceExpression? Face = null)
{
    internal int CameraMode
    {
        get; init;
    }

    internal AudioStream? LoadVoice(int personality)
    {
        var id = CampusLowTalk.VoiceCode(personality);

        return id is not null && File is not null && File.StartsWith(id + "_", StringComparison.OrdinalIgnoreCase) &&
            File.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
            ? Assets.Instance.Voice(id, File[id.Length..^4]) : null;
    }
}

internal sealed partial class CampusConversationLines(ClassData details, CampusSocialState social, CampusPeriod period)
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
        // 461350 admits the seven mood greetings when the dislike level at relationship +40 is 2.
        int mood = social.Mood(seat);
        if (row == 33 && mood is >= 0 and <= 6 && social.RelationshipLevel(seat, player, 3) == 2)
        {
            row = 26 + mood;
        }

        return Read(seat, row, null);
    }

    internal CampusConversationLine[] Opening(
        int action,
        int player,
        int partner,
        int? subject)
    {
        return Select(
            action,
            "能動",
            player,
            partner,
            subject);
    }

    internal CampusConversationLine[] FightResult(int seat, bool won)
    {
        return Select(
            34,
            won ? "勝利" : "敗北",
            seat,
            details.PlayerSeat,
            null);
    }

    internal CampusConversationLine[] Interruption(int seat, int row)
    {
        return Read(seat, row, null);
    }

    internal CampusConversationLine[] Reply(
        int action,
        int partner,
        int player,
        int? subject,
        int response,
        int score = 0)
    {
        return response == 2 ? Read(partner, 0x1bb, subject) : Select(
            action,
            action == 52 ? "受動" : response == 1 ? "Ｙｅｓ" : "Ｎｏ",
            partner,
            player,
            subject,
            studyIntent: action == 31 && score < 100);
    }

    // 565750 -> 56FBB0/570DA0 -> 457610: action 102, initiator marker 1,
    // response 0 selects 460CF0's dedicated private-door refusal (not generic No).
    internal CampusConversationLine[] SpecialDoorRefusal(int partner)
    {
        return Read(partner, 0x1be, null);
    }

    private CampusConversationLine[] Select(
        int action,
        string role,
        int speaker,
        int listener,
        int? subject,
        bool studyIntent = false)
    {
        foreach (var row in _conditions)
        {
            if (row.Length >= 4 && int.TryParse(row[0], out int id) && id == action && row[1] == role &&
                int.TryParse(row[3], out int index) && row[2].Split(',').All(
                    condition =>
                    Matches(
                        action,
                        condition,
                        speaker,
                        listener,
                        subject,
                        studyIntent)))
            {
                return Read(speaker, index, subject);
            }
        }

        return [];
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
                !(period == CampusPeriod.BeforeClass && details.Weekday == DayOfWeek.Saturday && details.CycleDay % 14 == 0),
            "Y返答済み" => social.HadAcceptedAction(listener, speaker, action),
            // 45B360 records the listener's intent before the accepted Study at Home reply.
            "勉強のつもり" when action == 31 => studyIntent,
            "Hのつもり" when action == 31 => !studyIntent,
            _ => null,
        };

        return value.HasValue ? value.Value != negated :
            CampusLowTalk.Matches(
                token,
                speaker,
                listener,
                subject,
                details,
                social) == true;
    }

    private CampusConversationLine[] Read(int seat, int index, int? subject)
    {
        int personality = details.Roster[seat].Personality;
        if (!_personalities.TryGetValue(personality, out var rows))
        {
            _personalities.Add(personality, rows = Rows(FormattableString.Invariant($"jg2_02_00_{personality:D3}.lst"), "jg2p05_"));
        }

        if ((uint)index >= rows.Length)
        {
            return [];
        }

        var fields = rows[index];
        var lines = new List<CampusConversationLine>(3);
        for (int start = 0; start + 3 < fields.Length; start += LineColumns)
        {
            string file = fields[start];
            if (file is "0" or "")
            {
                break; // 452EC0: voice records end here, independently of captions.
            }

            string caption = fields[start + 1];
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
            CharacterFaceExpression? face = start + 17 < fields.Length
                ? new(
                    Number(6),
                    Math.Clamp(Decimal(7, 9), 0, 9),
                    Number(9),
                    Math.Clamp(Decimal(10, 9), 0, 9),
                    Number(16) is 1 or 3)
                {
                    Gaze = Number(4),
                    Brow = Number(5),
                    NarrowEyes = Number(8) != 0,
                    MouthMinimum = Math.Clamp(Decimal(11), 0, 9),
                    MouthWidthMaximum = Decimal(12, 1.2f),
                    MouthWidthMinimum = Decimal(13, 0.8f),
                    BlushLines = Number(14) * 0.1f,
                    Blush = Number(15) * 0.1f,
                    TearMode = Number(16),
                    EyeHighlights = Number(17) != 0,
                }
                : null;
            lines.Add(new(
                caption,
                file,
                ResolveClip(Number(3, -1)),
                face)
            {
                CameraMode = Number(2)
            });

            int Number(int column, int fallback = 0)
            {
                return int.TryParse(fields[start + column], out int value) ? value : fallback;
            }

            float Decimal(int column, float fallback = 0)
            {
                return float.TryParse(
                    fields[start + column],
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out float value) && float.IsFinite(value) ? value : fallback;
            }
        }

        return lines.ToArray();
    }

    private int ResolveClip(int clip)
    {
        // 455490 chooses height variants for the ten three-clip groups at the start of the list.
        if (clip is >= 1 and <= 28 && (clip - 1) % 3 == 0 &&
            details.Roster[details.PlayerSeat].NativeCard is { } card)
        {
            return clip + Math.Min(2, (int)card[RosterCard.PreviewLength(card) + 0x42a]);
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

        using var reader = new StringReader(ShiftJis.GetString(data));
        var rows = new List<string[]>();
        while (reader.ReadLine() is { } row)
        {
            rows.Add(row.TrimEnd('\0').Split('\t'));
        }

        return rows.ToArray();
    }
}
