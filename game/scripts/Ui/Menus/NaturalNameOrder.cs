using Godot;
using Array = Godot.Collections.Array;

namespace AAReborn.Ui.Menus;

internal sealed class NaturalNameOrder : IDisposable
{
    private Expression? _comparison;
    private Array? _inputs;

    public void Dispose()
    {
        _comparison?.Dispose();
        _inputs?.Dispose();
    }

    internal int Compare(string left, string right)
    {
        if (left == right && !left.StartsWith('.'))
            return 0;

        if (!left.StartsWith('.') && !right.StartsWith('.'))
        {
            ReadOnlySpan<char> leftRemaining = left;
            ReadOnlySpan<char> rightRemaining = right;

            while (!leftRemaining.IsEmpty && !rightRemaining.IsEmpty)
            {
                char first = leftRemaining[0];
                char second = rightRemaining[0];

                if (!char.IsAscii(first) || !char.IsAscii(second) || first == 0 || second == 0)
                    break;

                if (char.IsAsciiDigit(first))
                {
                    if (!char.IsAsciiDigit(second))
                        return -1;

                    int firstLength = DigitCount(leftRemaining);
                    int secondLength = DigitCount(rightRemaining);
                    ReadOnlySpan<char> firstDigits = leftRemaining[..firstLength].TrimStart('0');
                    ReadOnlySpan<char> secondDigits = rightRemaining[..secondLength].TrimStart('0');

                    if (firstDigits.Length != secondDigits.Length)
                        return firstDigits.Length.CompareTo(secondDigits.Length);

                    int digits = firstDigits.SequenceCompareTo(secondDigits);

                    if (digits != 0)
                        return digits;

                    leftRemaining = leftRemaining[firstLength..];
                    rightRemaining = rightRemaining[secondLength..];

                    continue;
                }

                if (char.IsAsciiDigit(second))
                    return 1;

                int order = char.ToUpperInvariant(first).CompareTo(char.ToUpperInvariant(second));

                if (order != 0)
                    return order;

                leftRemaining = leftRemaining[1..];
                rightRemaining = rightRemaining[1..];
            }

            if (leftRemaining.IsEmpty && (rightRemaining.IsEmpty || rightRemaining[0] != 0))
                return rightRemaining.IsEmpty ? 0 : -1;

            if (rightRemaining.IsEmpty && !leftRemaining.IsEmpty && leftRemaining[0] != 0)
                return 1;
        }

        if (_comparison is null)
        {
            _comparison = new Expression();

            _comparison.Parse("left.naturalnocasecmp_to(right)", [
                "left",
                "right"
            ]);

            _inputs =
            [
                "",
                ""
            ];
        }

        _inputs![0] = left;
        _inputs[1] = right;

        return _comparison.Execute(_inputs).AsInt32();

        static int DigitCount(ReadOnlySpan<char> text)
        {
            var length = 1;

            while (length < text.Length && char.IsAsciiDigit(text[length]))
                length++;

            return length;
        }
    }
}