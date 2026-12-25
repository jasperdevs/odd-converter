using System.Globalization;
using System.Text.RegularExpressions;

namespace OddConverter.Engine;

/// <summary>Sizes of files as people write them. A megabyte is a million bytes, so that what fits here fits everywhere.</summary>
public static partial class ByteSize
{
    /// <summary>Reads "10 MB", "500kb", "1,5 GB", "1,500 KB" or "8". A number alone is megabytes.</summary>
    public static long? Parse(string text)
    {
        var match = Written().Match(text.Trim());
        string written = match.Groups[1].Success ? match.Groups[1].Value.Replace(",", "", StringComparison.Ordinal) : match.Groups[2].Value.Replace(',', '.');
        if (!match.Success || !double.TryParse(written, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number))
            return null;
        double bytes = number * match.Groups[3].Value.ToUpperInvariant() switch { "K" => 1e3, "G" => 1e9, _ => 1e6 };
        return bytes is >= 1000 and < 1e15 ? (long)bytes : null;
    }

    public static string Show(long bytes) => bytes switch
    {
        < 1000 => $"{bytes} B",
        < 999_500 => $"{bytes / 1e3:0} KB",
        < 999_500_000 => $"{(bytes / 1e6).ToString(bytes < 99_950_000 ? "0.#" : "0", CultureInfo.CurrentCulture)} MB",
        _ => $"{(bytes / 1e9).ToString("0.##", CultureInfo.CurrentCulture)} GB",
    };

    [GeneratedRegex(@"^(?:([1-9]\d{0,2}(?:,\d{3})+)|(\d+(?:[.,]\d+)?))\s*([kmg]?)(?:i?b)?$", RegexOptions.IgnoreCase)] private static partial Regex Written();
}
