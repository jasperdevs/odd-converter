using System.Globalization;

namespace OddConverter.Engine;

/// <summary>The order in which people count: page 2 comes before page 10, as in Explorer and Finder.</summary>
internal sealed class NaturalOrder : IComparer<string?>
{
    public static NaturalOrder Default { get; } = new();

    public int Compare(string? x, string? y)
    {
        ReadOnlySpan<char> left = x, right = y;
        var letters = CultureInfo.CurrentCulture.CompareInfo;
        while (left.Length > 0 && right.Length > 0)
        {
            bool isNumber = char.IsAsciiDigit(left[0]) && char.IsAsciiDigit(right[0]);
            var one = Next(ref left, isNumber);
            var other = Next(ref right, isNumber);
            int order;
            if (isNumber)
            {
                one = one.TrimStart('0');
                other = other.TrimStart('0');
                order = one.Length != other.Length ? one.Length.CompareTo(other.Length) : one.SequenceCompareTo(other);
            }
            else
            {
                order = letters.Compare(one, other, CompareOptions.IgnoreCase);
            }

            if (order != 0)
                return order;
        }

        return left.Length != right.Length ? left.Length.CompareTo(right.Length) : string.CompareOrdinal(x, y);
    }

    /// <summary>Up to where a number begins, or ends. What is in a folder stays together.</summary>
    private static ReadOnlySpan<char> Next(ref ReadOnlySpan<char> text, bool isNumber)
    {
        int end = 1;
        if (text[0] != Path.DirectorySeparatorChar)
            while (end < text.Length && char.IsAsciiDigit(text[end]) == isNumber && text[end] != Path.DirectorySeparatorChar)
                end++;
        var part = text[..end];
        text = text[end..];
        return part;
    }
}
