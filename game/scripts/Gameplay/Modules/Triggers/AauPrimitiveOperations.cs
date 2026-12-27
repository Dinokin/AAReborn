using System.Globalization;
using System.Text.RegularExpressions;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Modules.Triggers;

internal static partial class AauPrimitiveOperations
{
    // DEVIATION: original concatenation can grow without limit; now stop the attachment at the import size limit. Reason: a short loop must not exhaust process memory.
    private const int MaximumStringCharacters = 8 * 1024 * 1024;

    internal static Func<AauValue[], AauValue>? Find(AauOperationKey operation)
    {
        return (operation.Type, operation.Id) switch
        {
            (AauValueKind.Integer, (int)AauIntegerOpcode.AddIntegers) => static p => new AauValue(p[0].Integer + p[1].Integer),
            (AauValueKind.Integer, (int)AauIntegerOpcode.SubtractIntegers) => static p => new AauValue(p[0].Integer - p[1].Integer),
            (AauValueKind.Integer, (int)AauIntegerOpcode.DivideIntegers) => DivideIntegers,
            (AauValueKind.Integer, (int)AauIntegerOpcode.MultiplyIntegers) => static p => new AauValue(p[0].Integer * p[1].Integer),
            (AauValueKind.Integer, (int)AauIntegerOpcode.Float2Int) => static p => new AauValue((int)p[0].Float),
            (AauValueKind.Integer, (int)AauIntegerOpcode.StrLength) => static p => new AauValue(p[0].String.Length),
            (AauValueKind.Integer, (int)AauIntegerOpcode.FirstIndexOf) => FirstIndexOf,
            (AauValueKind.Integer, (int)AauIntegerOpcode.String2Int) => ParseInteger,
            (AauValueKind.Integer, (int)AauIntegerOpcode.FirstIndexOfFrom) => FirstIndexOf,
            (AauValueKind.Boolean, (int)AauBooleanOpcode.GreaterThanIntegers) => static p => new AauValue(p[0].Integer > p[1].Integer),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.GreaterEqualsIntegers) => static p => new AauValue(p[0].Integer >= p[1].Integer),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.EqualsIntegers) => static p => new AauValue(p[0].Integer == p[1].Integer),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.LessEqualsIntegers) => static p => new AauValue(p[0].Integer <= p[1].Integer),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.LessThanIntegers) => static p => new AauValue(p[0].Integer < p[1].Integer),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.BoolNot) => static p => new AauValue(!p[0].Boolean),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.EqualsStrings) => static p => new AauValue(p[0].String == p[1].String),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.NotEqualsIntegers) => static p => new AauValue(p[0].Integer != p[1].Integer),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.GreaterThanFloats) => static p => new AauValue(p[0].Float > p[1].Float),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.GreaterEqualsFloats) => static p => new AauValue(p[0].Float >= p[1].Float),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.EqualsFloats) => static p => new AauValue(p[0].Float == p[1].Float),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.LessEqualsFloats) => static p => new AauValue(p[0].Float <= p[1].Float),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.LessThanFloats) => static p => new AauValue(p[0].Float < p[1].Float),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.NotEqualsFloats) => static p => new AauValue(p[0].Float != p[1].Float),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.IsPrivateRoom) => IsPrivateRoom,
            (AauValueKind.Boolean, (int)AauBooleanOpcode.IsInterruptAction) => static p => new AauValue((CampusAction)p[0].Integer is CampusAction.ContestConversation or CampusAction.FightIntervention or CampusAction.ConversationIntervention or CampusAction.ContestEncounter or CampusAction.EncounterObserved or CampusAction.EndInterruptedConversation or CampusAction.EndInterruptedEncounter),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.IsMinnaAction) => static p => new AauValue((CampusAction)p[0].Integer is CampusAction.GroupBefriend or CampusAction.GroupDoClubActivity or CampusAction.GatherAround or CampusAction.GroupGoEat or CampusAction.GroupEncounter or CampusAction.GroupGoToKaraoke or CampusAction.GroupHaveLunch or CampusAction.GroupTakeRest or CampusAction.GroupDoSports or CampusAction.GroupStudyTogether),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.IsForceAction) => static p => new AauValue((CampusAction)p[0].Integer is CampusAction.Fight or CampusAction.ForceEncounter or CampusAction.AskToIgnore or CampusAction.AskToWear or CampusAction.AskToShow or CampusAction.Insult or CampusAction.PublicSlap),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.IsSexAction) => static p => new AauValue((CampusAction)p[0].Integer is CampusAction.SpecialDoorEncounter or CampusAction.ForceEncounter or CampusAction.GroupEncounter or CampusAction.InviteToEncounter or CampusAction.UnpromptedEncounter or CampusAction.SkipClassWithEncounter or CampusAction.SkipClassSurpriseEncounter or CampusAction.StudyAtHomeWithEncounter or CampusAction.LewdReward),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.IsNoPromptAction) => static p =>
                new AauValue((CampusAction)p[0].Integer is CampusAction.AskToKeepSecret
                    or CampusAction.ForcedBreakUp
                    or CampusAction.GoodbyeKiss
                    or CampusAction.GoodMorningKiss
                    or CampusAction.ReportSeeingSex
                    or CampusAction.AnnounceCheating
                    or CampusAction.Murder
                    or CampusAction.MurderNotice
                    or CampusAction.NeverMind
                    or CampusAction.UnpromptedEncounter
                    or CampusAction.UnpromptedKiss
                    or CampusAction.RevealPregnancy
                    or CampusAction.ReactToLoversQuarrel
                    or CampusAction.PublicSlap
                    or CampusAction.ReportConfession
                    or CampusAction.ReportSomeoneLikesYou
                    or CampusAction.StopFollowing
                    or CampusAction.TogetherForever),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.IsGameOverAction) => static p => new AauValue((CampusAction)p[0].Integer is CampusAction.Murder or CampusAction.RevealPregnancy or CampusAction.TogetherForever),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.IsNoTargetAction) => static p => new AauValue((CampusAction)p[0].Integer is CampusAction.ChangeClothes or CampusAction.TrainClubAbility or CampusAction.TrainStrength or CampusAction.TrainIntelligence),
            (AauValueKind.Boolean, (int)AauBooleanOpcode.IsSkipAction) => static p => new AauValue((CampusAction)p[0].Integer is CampusAction.SkipClass or CampusAction.SkipClassWithEncounter or CampusAction.SkipClassSurpriseEncounter or CampusAction.GoHome or CampusAction.GoToKaraoke or CampusAction.HaveFun or CampusAction.GoEat),
            (AauValueKind.Float, (int)AauFloatOpcode.AddFloats) => static p => new AauValue(p[0].Float + p[1].Float),
            (AauValueKind.Float, (int)AauFloatOpcode.SubtractFloats) => static p => new AauValue(p[0].Float - p[1].Float),
            (AauValueKind.Float, (int)AauFloatOpcode.DivideFloats) => static p => new AauValue(p[0].Float / p[1].Float),
            (AauValueKind.Float, (int)AauFloatOpcode.MultiplyFloats) => static p => new AauValue(p[0].Float * p[1].Float),
            (AauValueKind.Float, (int)AauFloatOpcode.Int2Float) => static p => new AauValue((float)p[0].Integer),
            (AauValueKind.Float, (int)AauFloatOpcode.String2Float) => ParseFloat,
            (AauValueKind.String, (int)AauStringOpcode.SubString) => Substring,
            (AauValueKind.String, (int)AauStringOpcode.StringConcat) => Concat,
            (AauValueKind.String, (int)AauStringOpcode.IntToString) => static p => new AauValue(p[0].Integer.ToString(CultureInfo.InvariantCulture)),
            (AauValueKind.String, (int)AauStringOpcode.FloatToString) => FormatFloat,
            (AauValueKind.String, (int)AauStringOpcode.BoolToString) => static p => new AauValue(p[0].Boolean ? "1" : "0"),
            (AauValueKind.String, (int)AauStringOpcode.AddLuaProcParam) => JoinLines,
            (AauValueKind.String, (int)AauStringOpcode.GetCSVByIndex) => CsvField,
            _ => null
        };
    }

    internal static AauValue IsPrivateRoom(AauValue[] operands) => new(operands[0].Integer is >= (int)CampusRoom.MaleHome and <= (int)CampusRoom.AthleticFieldPrivateRoom);

    private static AauValue DivideIntegers(AauValue[] operands)
    {
        // DEVIATION: original faults on zero or signed overflow; now skip the failed expression. Reason: a card must not terminate the game.
        if (operands[1].Integer == 0 || (operands[0].Integer == int.MinValue && operands[1].Integer == -1))
            return default;

        return new AauValue(operands[0].Integer / operands[1].Integer);
    }

    private static AauValue FirstIndexOf(AauValue[] operands)
    {
        int start = operands.Length == 3 ? operands[2].Integer : 0;

        if ((uint)start > operands[0].String.Length)
            return new AauValue(-1);

        string needle = operands[1].String;
        int terminator = needle.IndexOf('\0');

        if (terminator >= 0)
            needle = needle[..terminator];

        return new AauValue(operands[0].String.IndexOf(needle, start, StringComparison.Ordinal));
    }

    private static AauValue ParseInteger(AauValue[] operands)
    {
        Match prefix = IntegerPrefix().Match(operands[0].String);

        if (!prefix.Success)
            return new AauValue(0);

        if (int.TryParse(prefix.ValueSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out int integer))
            return new AauValue(integer);

        return new AauValue(prefix.ValueSpan.TrimStart().StartsWith("-") ? int.MinValue : int.MaxValue);
    }

    private static AauValue ParseFloat(AauValue[] operands)
    {
        Match prefix = FloatPrefix().Match(operands[0].String);

        if (!prefix.Success)
            return new AauValue(0f);

        ReadOnlySpan<char> number = prefix.ValueSpan.TrimStart();
        bool negative = number[0] == '-';

        if (number[0] is '+' or '-')
            number = number[1..];

        if (number.StartsWith("inf", StringComparison.OrdinalIgnoreCase))
            return new AauValue(negative ? float.NegativeInfinity : float.PositiveInfinity);

        if (number.StartsWith("nan", StringComparison.OrdinalIgnoreCase))
            return new AauValue(float.NaN);

        if (number.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            double magnitude = ParseHexFloat(number[2..]);

            return new AauValue((float)(negative ? -magnitude : magnitude));
        }

        return new AauValue((float)double.Parse(prefix.ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture));
    }

    private static double ParseHexFloat(ReadOnlySpan<char> number)
    {
        int exponentAt = number.IndexOfAny('p', 'P');
        double exponent = exponentAt < 0 ? 0 : double.Parse(number[(exponentAt + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture);
        ReadOnlySpan<char> digits = exponentAt < 0 ? number : number[..exponentAt];
        double mantissa = 0;
        var fractional = false;

        foreach (char digit in digits)
        {
            if (digit == '.')
            {
                fractional = true;

                continue;
            }

            int nibble = digit <= '9' ? digit - '0' : char.ToUpperInvariant(digit) - 'A' + 10;
            mantissa = mantissa * 16 + nibble;

            if (fractional)
                exponent -= 4;
        }

        return mantissa * Math.Pow(2, exponent);
    }

    private static AauValue FormatFloat(AauValue[] operands)
    {
        return new AauValue(operands[0].Float switch
        {
            float.PositiveInfinity => "inf",
            float.NegativeInfinity => "-inf",
            _ when float.IsNaN(operands[0].Float) => float.IsNegative(operands[0].Float) ? "-nan(ind)" : "nan",
            _ => operands[0].Float.ToString("F6", CultureInfo.InvariantCulture)
        });
    }

    private static AauValue Substring(AauValue[] operands)
    {
        string source = operands[0].String;
        int start = operands[1].Integer;

        // DEVIATION: original negative starts become size minus a negative index and throw; now skip an out-of-range expression. Reason: isolate malformed card programs.
        if ((uint)start > source.Length)
            return default;

        return new AauValue(source.Substring(start, Math.Clamp(operands[2].Integer, 0, source.Length - start)));
    }

    private static AauValue Concat(AauValue[] operands)
    {
        if ((long)operands[0].String.Length + operands[1].String.Length > MaximumStringCharacters)
            throw new AauExecutionLimitException();

        return new AauValue(operands[0].String + operands[1].String);
    }

    private static AauValue JoinLines(AauValue[] operands)
    {
        if ((long)operands[0].String.Length + operands[1].String.Length + 1 > MaximumStringCharacters)
            throw new AauExecutionLimitException();

        return new AauValue(operands[0].String + "\n" + operands[1].String);
    }

    private static AauValue CsvField(AauValue[] operands)
    {
        // Native SplitW never advances past an empty delimiter.
        if (operands[2].String.Length == 0)
            throw new AauExecutionLimitException();

        string source = operands[0].String;
        string separator = operands[2].String;
        var count = 1;

        for (var cursor = 0; Advance(ref cursor);)
            count++;

        uint field = (uint)operands[1].Integer % (uint)count;
        var start = 0;

        for (uint index = 0; index < field; index++)
            Advance(ref start);

        int end = source.IndexOf(separator, start, StringComparison.Ordinal);

        return new AauValue(end < 0 ? source[start..] : source[start..end]);

        bool Advance(ref int cursor)
        {
            int delimiter = source.IndexOf(separator, cursor, StringComparison.Ordinal);

            if (delimiter < 0)
                return false;

            cursor = delimiter + separator.Length;

            return true;
        }
    }

    [GeneratedRegex(@"\A[ \t\r\n\f\v]*[+-]?[0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex IntegerPrefix();

    [GeneratedRegex(@"\A[ \t\r\n\f\v]*[+-]?(?:infinity|inf|nan|0x(?:[0-9a-f]+(?:\.[0-9a-f]*)?|\.[0-9a-f]+)(?:p[+-]?[0-9]+)?|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:e[+-]?[0-9]+)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FloatPrefix();
}