using System.Globalization;
using System.Text;

internal sealed class EncounterVoiceTable
{
    // UTF-16 native type array 7274B0; parsed by 499110, selected by 49AE40.
    private static readonly string[] Kinds = ["呼吸", "自後", "相後", "挿入", "行為", "相前", "自前", "両前", "相絶", "自絶", "両絶", "精浴", "嗜好", "好間"];
    internal sealed record Entry(
        int Id,
        string Stem,
        int Kind,
        bool Loop,
        int PartMask,
        int Priority,
        bool EqualPriorityInterrupt,
        int Kiss,
        int PublicSpace,
        int Preference,
        int Expression,
        int Unwilling,
        int Speed,
        bool Once,
        string[] Conditions)
    {
        internal int Tier
        {
            get
            {
                return Conditions.Length != 0 ? 2 : Once ? 3 : 1;
            }
        }
    }

    internal sealed record Context(
        int PartMask,
        int Speed,
        bool Kiss,
        bool? PublicSpace,
        bool? Preference,
        bool Expression,
        bool? Unwilling,
        IReadOnlyDictionary<string, bool> Conditions);

    internal IReadOnlyList<Entry> Entries
    {
        get;
    }

    internal EncounterVoiceTable(byte[] bytes)
    {
        var entries = new List<Entry>();
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
        using var reader = new StringReader(encoding.GetString(bytes));
        _ = reader.ReadLine();
        while (reader.ReadLine() is { } line)
        {
            var row = line.Split('\t', StringSplitOptions.TrimEntries);
            if (row.Length < 15 || !int.TryParse(row[1], out int id) || row[2] is "" or "-")
            {
                continue;
            }

            var kinds = Enumerable.Range(0, Kinds.Length)
                .Where(
                    index => row[0].Contains(Kinds[index], StringComparison.Ordinal))
                .ToArray();
            if (kinds.Length == 0)
            {
                continue;
            }

            int variants = int.TryParse(
                row[3],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int count) ? count : 0;
            if (variants is < 0 or > 1000)
            {
                throw new InvalidDataException("Original voice variant count is invalid.");
            }

            foreach (int kind in kinds)
            {
                for (int index = 0; index < Math.Max(1, variants); index++)
                {
                    entries.Add(new(
                        id,
                        variants == 0 ? row[2] : FormattableString.Invariant($"{row[2]}_{index:00}"),
                        kind,
                        row[4] == "1",
                        row[5] == "-" ? -1 : Parts(row[5]),
                        row[6].Length == 0 ? 0 : Math.Max(0, "FEDCBA".IndexOf(row[6][0])),
                        row[6].Contains('+'),
                        Flag(row[7]),
                        Flag(row[8]),
                        Flag(row[9]),
                        Flag(row[10]),
                        Flag(row[11]),
                        row[12] switch
                        {
                            "遅" => 0,
                            "中" => 1,
                            "速" => 2,
                            _ => -1
                        },
                        row[13] == "1",
                        row[14] == "-" ? [] : row[14].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)));
                }
            }
        }
        Entries = entries;
    }

    internal Entry? Select(
        int kind,
        Context context,
        ISet<string> played,
        string? previous,
        Func<int> draw)
    {
        var matches = Entries.Where(
            entry => entry.Kind == kind && Matches(entry, context, played)).ToArray();
        if (matches.Length == 0)
        {
            return null;
        }

        int tier = matches.Max(
            entry => entry.Tier);
        matches = matches.Where(
            entry => entry.Tier == tier).ToArray();
        // 49AE40 avoids the current expanded record if another candidate is available.
        if (matches.Length > 1)
        {
            matches = matches.Where(
                entry => !entry.Stem.Equals(previous, StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        return matches[(int)((uint)draw() % (uint)matches.Length)];
    }

    private static bool Matches(Entry entry, Context state, ISet<string> played)
    {
        return (entry.PartMask == -1 || (entry.PartMask & state.PartMask) != 0) &&
        Match(entry.Kiss, state.Kiss) && Match(entry.PublicSpace, state.PublicSpace) &&
        Match(entry.Preference, state.Preference) && Match(entry.Expression, state.Expression) &&
        Match(entry.Unwilling, state.Unwilling) && (entry.Speed == -1 || entry.Speed == state.Speed) &&
        (!entry.Once || !played.Contains(entry.Stem)) &&
        entry.Conditions.All(
            condition => state.Conditions.TryGetValue(condition, out bool value) && value);
    }

    internal static int Parts(string text)
    {
        const string order = "膣尻舐咥撫相喘チ";
        int flags = 0;
        for (int bit = 0; bit < order.Length; bit++)
        {
            if (text.Contains(order[bit]))
            {
                flags |= 1 << bit;
            }
        }

        return flags;
    }

    // 49B590 uses <1, 1..2.5 and >2.5 (float at 73656C).
    internal static int SpeedClass(float speed)
    {
        return speed < 1 ? 0 : speed <= 2.5f ? 1 : 2;
    }

    private static int Flag(string text)
    {
        return int.TryParse(text, out int flag) ? flag : -1;
    }

    private static bool Match(int expected, bool? value)
    {
        return expected == -1 || value.HasValue && (expected != 0) == value.Value;
    }
}
